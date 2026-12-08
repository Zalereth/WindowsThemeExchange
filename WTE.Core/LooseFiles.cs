using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace WTE.Core;

public static partial class PackInspector
{
    /// <summary>Where loose files found by a scan are gathered, one folder per kind, so the review can read them like a pack.</summary>
    public static string ScanFolder => Path.Combine(Settings.Folder, "Scan");

    /// <summary>
    /// The loose files at the top of a folder, by kind: wallpapers, icons, pointers and Windows themes. Each kind that is
    /// there is gathered (linked, not moved: the originals stay where they are) into its own folder and read as a pack.
    /// </summary>
    static List<PackContents> LooseGroups(string folder, IEnumerable<string> items, WindowsRelease? running, CancellationToken ct)
    {
        var files = items.Where(File.Exists).ToList();
        var where = Path.GetFileName(folder.TrimEnd('\\')) is { Length: > 0 } n ? n : "this folder";
        var groups = new (string Title, string Sub, List<string> Files)[]
        {
            ($"Wallpapers in {where}", "Wallpapers", files.Where(IsWallpaper).ToList()),
            ($"Icons in {where}", "Icons", files.Where(f => Path.GetExtension(f).Equals(".ico", StringComparison.OrdinalIgnoreCase)).ToList()),
            ($"Pointers in {where}", "Pointers", files.Where(f => Path.GetExtension(f).ToLowerInvariant() is ".cur" or ".ani" or ".inf").ToList()),
            ($"Themes in {where}", "", files.Where(f => Path.GetExtension(f).Equals(".theme", StringComparison.OrdinalIgnoreCase)).ToList()),
        };
        var found = new List<PackContents>();
        foreach (var (title, sub, list) in groups)
        {
            ct.ThrowIfCancellationRequested();
            // A pointer set needs its pointers, not only an install file.
            if (list.Count == 0 || (sub == "Pointers" && list.All(f => f.EndsWith(".inf", StringComparison.OrdinalIgnoreCase)))) continue;
            var stage = Path.Combine(ScanFolder, Regex.Replace(title, @"[^\w\-. ]", "_"));
            Gather(stage, sub, list);
            var c = Inspect(stage, running);
            c.Title = title;
            c.Author = null;
            if (!c.IsEmpty) found.Add(c);
        }
        return found;
    }

    /// <summary>Links (or, across drives, copies) the files into a fresh folder.</summary>
    static void Gather(string stage, string sub, List<string> files)
    {
        if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true);
        var dir = sub.Length == 0 ? stage : Path.Combine(stage, sub);
        Directory.CreateDirectory(dir);
        foreach (var f in files)
        {
            var to = Path.Combine(dir, Path.GetFileName(f));
            if (!CreateHardLinkW(to, f, 0)) File.Copy(f, to, overwrite: true);
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool CreateHardLinkW(string newFile, string existing, nint security);

    /// <summary>
    /// A loose picture that looks like a wallpaper: wide and at least 1280×720 (or, when its size cannot be read, a big
    /// file), and not a screenshot, preview or logo.
    /// </summary>
    public static bool IsWallpaper(string file)
    {
        if (Path.GetExtension(file).ToLowerInvariant() is not (".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp")) return false;
        if (Regex.IsMatch(Path.GetFileNameWithoutExtension(file), "preview|palette|screenshot|screen ?shot|snip|capture|thumb|banner|logo|avatar|icon", RegexOptions.IgnoreCase))
            return false;
        if (ImageSize(file) is { } s) return s.Width >= 1280 && s.Height >= 720 && s.Width >= s.Height;
        try { return new FileInfo(file).Length >= 400 * 1024; } catch (Exception) { return false; }
    }

    /// <summary>A picture's width and height from its header (PNG, JPEG, BMP), or null.</summary>
    public static (int Width, int Height)? ImageSize(string file)
    {
        try
        {
            using var s = File.OpenRead(file);
            var head = new byte[26];
            if (s.Read(head, 0, head.Length) < 24) return null;
            // PNG: the IHDR chunk, big-endian.
            if (head[0] == 0x89 && head[1] == 'P' && head[2] == 'N' && head[3] == 'G')
                return (BigEndian(head, 16), BigEndian(head, 20));
            // BMP: a 32-bit width and height (height negative for top-down pictures).
            if (head[0] == 'B' && head[1] == 'M')
                return (BitConverter.ToInt32(head, 18), Math.Abs(BitConverter.ToInt32(head, 22)));
            // JPEG: walk the segments to the frame header (SOF0–SOF15, not DHT, JPG or DAC).
            if (head[0] == 0xFF && head[1] == 0xD8)
            {
                s.Position = 2;
                var b = new byte[7];
                while (s.Position < s.Length)
                {
                    if (s.ReadByte() != 0xFF) return null;
                    int marker;
                    while ((marker = s.ReadByte()) == 0xFF) { }
                    if (marker < 0) return null;
                    if (marker is 0xD8 or 0x01 || marker is >= 0xD0 and <= 0xD7) continue;
                    if (s.Read(b, 0, 2) < 2) return null;
                    var length = (b[0] << 8) | b[1];
                    if (marker is >= 0xC0 and <= 0xCF and not (0xC4 or 0xC8 or 0xCC))
                    {
                        if (s.Read(b, 0, 5) < 5) return null;
                        return ((b[3] << 8) | b[4], (b[1] << 8) | b[2]);
                    }
                    s.Position += length - 2;
                }
            }
        }
        catch (Exception) { }
        return null;
    }

    static int BigEndian(byte[] b, int at) => (b[at] << 24) | (b[at + 1] << 16) | (b[at + 2] << 8) | b[at + 3];
}
