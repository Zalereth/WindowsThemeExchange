using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace WTE.Core;

/// <summary>One theme in Windows' themes folder that is not Windows' own: its folder and the .theme files that use it.</summary>
/// <param name="InUse">The theme Windows has applied now is one of these files.</param>
public sealed record CleanupItem(string Name, IReadOnlyList<string> Files, IReadOnlyList<string> Folders, long Bytes, bool InUse)
{
    public int Themes => Files.Count(f => f.EndsWith(".theme", StringComparison.OrdinalIgnoreCase));
}

/// <summary>
/// Cleaning out Windows' themes folder (C:\Windows\Resources\Themes): everything added to it, grouped by theme, while
/// Windows' own themes are always left in place. Only what sits directly in the folder is listed or deleted.
/// </summary>
public static class ThemeCleanup
{
    /// <summary>Windows 11's own themes: Windows (light) and (dark), Spotlight, Aero Lite, Glow, Captured Motion, Sunrise, Flow.</summary>
    static readonly HashSet<string> WindowsThemes = new(StringComparer.OrdinalIgnoreCase)
        { "aero", "aerolite", "dark", "spotlight", "themeA", "themeB", "themeC", "themeD" };

    /// <summary>Windows' own folders in the themes folder.</summary>
    static readonly HashSet<string> WindowsFolders = new(StringComparer.OrdinalIgnoreCase) { "aero" };

    /// <summary>
    /// Part of Windows: one of its themes or folders by name, or a file Windows' component store keeps (it has a second
    /// link there), so a Windows theme under a name this app does not know is kept too.
    /// </summary>
    public static bool IsWindowsOwn(string path)
    {
        var name = Path.GetFileName(path.TrimEnd('\\'));
        if (Directory.Exists(path))
        {
            if (WindowsFolders.Contains(name)) return true;
            try { return Directory.EnumerateFiles(path, "*.msstyles").Any(f => LinkCount(f) > 1); } catch (Exception) { return true; }
        }
        if (Path.GetExtension(path).Equals(".theme", StringComparison.OrdinalIgnoreCase) && WindowsThemes.Contains(Path.GetFileNameWithoutExtension(path)))
            return true;
        return LinkCount(path) > 1;
    }

    /// <summary>Everything in <paramref name="root"/> that is not Windows' own, one item per theme folder.</summary>
    public static List<CleanupItem> Find(string root, string? currentTheme)
    {
        if (!Directory.Exists(root)) return [];
        var folders = Directory.EnumerateDirectories(root).Where(d => !IsWindowsOwn(d)).ToList();
        var files = Directory.EnumerateFiles(root).Where(f => !IsWindowsOwn(f)).ToList();

        // Each .theme goes with the folder its style or wallpaper is in.
        var byFolder = folders.ToDictionary(f => f, _ => new List<string>(), StringComparer.OrdinalIgnoreCase);
        var loose = new List<string>();
        foreach (var f in files)
        {
            string? home = null;
            if (f.EndsWith(".theme", StringComparison.OrdinalIgnoreCase))
                try
                {
                    var t = ThemeFile.Load(f);
                    home = new[] { t.VisualStyle, t.Wallpaper }.Where(p => p is not null && ThemeRemover.IsUnder(p, root))
                        .Select(p => Path.Combine(root, Path.GetRelativePath(root, p!).Split('\\')[0]))
                        .FirstOrDefault(byFolder.ContainsKey);
                }
                catch (Exception) { }
            if (home is not null) byFolder[home].Add(f); else loose.Add(f);
        }

        bool Current(string f) => currentTheme is not null && string.Equals(Path.GetFullPath(f), Path.GetFullPath(Environment.ExpandEnvironmentVariables(currentTheme)), StringComparison.OrdinalIgnoreCase);
        var items = byFolder.Select(kv => new CleanupItem(Path.GetFileName(kv.Key), kv.Value.OrderBy(x => x).ToList(), [kv.Key],
            Size(kv.Key) + kv.Value.Sum(FileSize), kv.Value.Any(Current))).ToList();
        // Theme files whose folder is gone or elsewhere: grouped by their name ("rioo Dark NA" → "rioo").
        foreach (var g in loose.GroupBy(f => System.Text.RegularExpressions.Regex.Split(Path.GetFileNameWithoutExtension(f), @"\s+-\s+|\s+(dark|light|night|day|na)\b",
                     System.Text.RegularExpressions.RegexOptions.IgnoreCase)[0].Trim(), StringComparer.OrdinalIgnoreCase))
            items.Add(new CleanupItem(g.Key, g.OrderBy(x => x).ToList(), [], g.Sum(FileSize), g.Any(Current)));
        return items.OrderBy(i => i.Name, StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>
    /// Deletes what the plan lists (in the elevated copy). Only items directly in <paramref name="root"/>, and never one of
    /// Windows' own. Returns how many were deleted.
    /// </summary>
    public static int Execute(RemovalPlan plan, string root)
    {
        var top = Path.GetFullPath(root).TrimEnd('\\');
        bool Allowed(string p) =>
            string.Equals(Path.GetDirectoryName(Path.GetFullPath(p).TrimEnd('\\')), top, StringComparison.OrdinalIgnoreCase) && !IsWindowsOwn(p);
        int n = 0;
        foreach (var f in plan.Files.Where(f => File.Exists(f) && Allowed(f)))
        {
            File.Delete(f);
            n++;
        }
        foreach (var d in plan.Folders.Where(d => Directory.Exists(d) && Allowed(d)))
        {
            Directory.Delete(d, recursive: true);
            n++;
        }
        return n;
    }

    static long FileSize(string f) { try { return new FileInfo(f).Length; } catch (Exception) { return 0; } }

    static long Size(string dir)
    {
        try { return Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories).Sum(FileSize); }
        catch (Exception) { return 0; }
    }

    /// <summary>How many names the file has on disk (Windows' component store keeps a second one for its own files).</summary>
    static int LinkCount(string file)
    {
        try
        {
            using SafeFileHandle h = File.OpenHandle(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
            return GetFileInformationByHandle(h, out var info) ? (int)info.NumberOfLinks : 1;
        }
        catch (Exception) { return 1; }
    }

    [StructLayout(LayoutKind.Sequential)]
    struct FileInfoByHandle
    {
        public uint Attributes;
        public uint CreatedLow, CreatedHigh, AccessedLow, AccessedHigh, WrittenLow, WrittenHigh;
        public uint VolumeSerial, SizeHigh, SizeLow, NumberOfLinks, IndexHigh, IndexLow;
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    static extern bool GetFileInformationByHandle(SafeFileHandle file, out FileInfoByHandle info);
}
