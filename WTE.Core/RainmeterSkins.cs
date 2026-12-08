using System.Diagnostics;
using System.IO.Compression;
using System.Text.RegularExpressions;

namespace WTE.Core;

/// <summary>
/// Rainmeter skins (.rmskin) that come with themes: unpacked into Rainmeter's skins folder and loaded, the way Rainmeter's
/// own skin installer does, without its window.
/// </summary>
public static class RainmeterSkins
{
    public static string SkinsFolder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Rainmeter", "Skins");

    /// <summary>Unpacks a .rmskin. Returns the skin folders it added and the skin it says to load ("Folder\Sub", "Skin.ini").</summary>
    public static (List<string> Folders, (string Config, string File)? Load) Unpack(string rmskin, string? skinsFolder = null)
    {
        skinsFolder ??= SkinsFolder;
        var root = Path.GetFullPath(skinsFolder) + Path.DirectorySeparatorChar;
        var added = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        (string, string)? load = null;
        using var zip = ZipFile.OpenRead(rmskin);
        foreach (var e in zip.Entries)
        {
            var name = e.FullName.Replace('\\', '/');
            if (name.Equals("RMSKIN.ini", StringComparison.OrdinalIgnoreCase))
            {
                using var r = new StreamReader(e.Open());
                var ini = r.ReadToEnd();
                var type = Regex.Match(ini, @"^\s*LoadType\s*=\s*(\w+)", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                var target = Regex.Match(ini, @"^\s*Load\s*=\s*(.+?)\s*$", RegexOptions.Multiline | RegexOptions.IgnoreCase);
                if (target.Success && (!type.Success || type.Groups[1].Value.Equals("Skin", StringComparison.OrdinalIgnoreCase)))
                {
                    var path = target.Groups[1].Value.Replace('/', '\\');
                    var cut = path.LastIndexOf('\\');
                    if (cut > 0) load = (path[..cut], path[(cut + 1)..]);
                }
                continue;
            }
            if (!name.StartsWith("Skins/", StringComparison.OrdinalIgnoreCase) || e.Name.Length == 0) continue;
            var rel = name["Skins/".Length..];
            var dest = Path.GetFullPath(Path.Combine(skinsFolder, rel));
            if (!dest.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            e.ExtractToFile(dest, overwrite: true);
            added.Add(Path.Combine(skinsFolder, rel.Split('/')[0]));
        }
        return (added.ToList(), load);
    }

    /// <summary>Tells a running Rainmeter to pick up new skins and load one (bangs, as its skin installer does).</summary>
    public static void Load(string rainmeterExe, (string Config, string File)? skin)
    {
        try
        {
            Process.Start(new ProcessStartInfo(rainmeterExe, "!RefreshApp") { UseShellExecute = false, CreateNoWindow = true })?.WaitForExit(5000);
            if (skin is { } s)
                Process.Start(new ProcessStartInfo(rainmeterExe, $"!ActivateConfig \"{s.Config}\" \"{s.File}\"") { UseShellExecute = false, CreateNoWindow = true });
        }
        catch (Exception) { }
    }
}
