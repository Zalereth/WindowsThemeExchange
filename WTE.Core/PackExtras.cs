using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WTE.Core;

/// <summary>The desktop icons Windows lets a user change (Settings › Themes › Desktop icon settings).</summary>
public enum DesktopIcon { ThisPC, UserFiles, Network, RecycleBinEmpty, RecycleBinFull, ControlPanel, Drives }

/// <summary>Desktop icons from an icon pack, set the way Windows' Desktop icon settings sets them (per user).</summary>
public static class DesktopIcons
{
    const string Clsid = @"Software\Microsoft\Windows\CurrentVersion\Explorer\CLSID\";
    static readonly Dictionary<DesktopIcon, (string Clsid, string Value)> Where = new()
    {
        [DesktopIcon.ThisPC] = ("{20D04FE0-3AEA-1069-A2D8-08002B30309D}", ""),
        [DesktopIcon.UserFiles] = ("{59031a47-3f72-44a7-89c5-5595fe6b30ee}", ""),
        [DesktopIcon.Network] = ("{F02C1A0D-BE21-4350-88B0-7367FC96EF3C}", ""),
        [DesktopIcon.RecycleBinEmpty] = ("{645FF040-5081-101B-9F08-00AA002F954E}", "empty"),
        [DesktopIcon.RecycleBinFull] = ("{645FF040-5081-101B-9F08-00AA002F954E}", "full"),
        [DesktopIcon.ControlPanel] = ("{5399E694-6CE5-4D6C-8FCE-1D8870FDCBA0}", ""),
    };

    public static string Label(DesktopIcon i) => i switch
    {
        DesktopIcon.ThisPC => "This PC", DesktopIcon.UserFiles => "your user folder", DesktopIcon.Network => "Network",
        DesktopIcon.RecycleBinEmpty => "Recycle Bin (empty)", DesktopIcon.RecycleBinFull => "Recycle Bin (full)", DesktopIcon.Drives => "drives", _ => "Control Panel",
    };

    /// <summary>Which icon files are pictures of desktop icons, by their names ("computer.ico", "user-trash-full.ico"…).</summary>
    public static Dictionary<DesktopIcon, string> Match(IReadOnlyList<string> files)
    {
        var found = new Dictionary<DesktopIcon, string>();
        foreach (var f in files.OrderBy(f => Path.GetFileName(f).Length))
        {
            var n = Regex.Replace(Path.GetFileNameWithoutExtension(f).ToLowerInvariant(), "[^a-z0-9]", "");
            DesktopIcon? role =
                n.Contains("trash") || n.Contains("recycle") ? n.Contains("full") ? DesktopIcon.RecycleBinFull : DesktopIcon.RecycleBinEmpty
                : n is "computer" or "mycomputer" or "thispc" or "pc" or "usercomputer" or "computerlaptop" ? DesktopIcon.ThisPC
                : n is "user" or "userhome" or "home" or "userfolder" or "userfiles" or "folderhome" or "homefolder" or "userhomefolder" ? DesktopIcon.UserFiles
                : n is "network" or "networkworkgroup" or "network1" or "networkplaces" or "mynetworkplaces" ? DesktopIcon.Network
                : n.Contains("controlpanel") ? DesktopIcon.ControlPanel
                : n.Contains("harddisk") || n.Contains("harddrive") || n is "drive" or "drives" or "hdd" or "ssd" or "disk" or "localdisk" or "drivewindows" or "windowsdrive" or "systemdrive" or "drivesystem" or "driveharddisk" ? DesktopIcon.Drives
                : null;
            if (role is { } r) found.TryAdd(r, f);
        }
        // A full bin with no empty one, or the other way round: one picture for both.
        if (found.TryGetValue(DesktopIcon.RecycleBinEmpty, out var empty)) found.TryAdd(DesktopIcon.RecycleBinFull, empty);
        return found;
    }

    /// <summary>Sets the desktop icons (old values noted in the record) and tells Explorer.</summary>
    public static void Apply(Dictionary<DesktopIcon, string> icons, InstallRecord record)
    {
        foreach (var (icon, file) in icons)
        {
            if (icon == DesktopIcon.Drives) { SetDrives(file, record); continue; }
            var (clsid, value) = Where[icon];
            var key = Clsid + clsid + @"\DefaultIcon";
            using var k = Registry.CurrentUser.CreateSubKey(key);
            record.AddRegValue(@"HKCU\" + key, value, k.GetValue(value, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
            k.SetValue(value, file + ",0", RegistryValueKind.ExpandString);
            if (icon == DesktopIcon.RecycleBinEmpty)
            {
                record.AddRegValue(@"HKCU\" + key, "", k.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
                k.SetValue("", file + ",0", RegistryValueKind.ExpandString);
            }
        }
        Refresh();
    }

    /// <summary>Every fixed drive (C:, D:…) gets the picture, for this user only.</summary>
    static void SetDrives(string file, InstallRecord record)
    {
        foreach (var d in DriveInfo.GetDrives().Where(d => d.DriveType == DriveType.Fixed))
        {
            var key = $@"Software\Classes\Applications\Explorer.exe\Drives\{d.Name[0]}\DefaultIcon";
            using var k = Registry.CurrentUser.CreateSubKey(key);
            record.AddRegValue(@"HKCU\" + key, "", k.GetValue("", null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
            k.SetValue("", file + ",0", RegistryValueKind.ExpandString);
        }
    }

    public static void Refresh() => SHChangeNotify(0x08000000, 0, 0, 0); // SHCNE_ASSOCCHANGED

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int e, int f, nint a, nint b);
}

/// <summary>Mouse pointer schemes from cursor packs, set like Settings › Mouse pointer does (per user).</summary>
public static class CursorSchemes
{
    /// <summary>Windows' pointer names, in the order cursor install files list them.</summary>
    public static readonly string[] Roles =
        ["Arrow", "Help", "AppStarting", "Wait", "Crosshair", "IBeam", "NWPen", "No", "SizeNS", "SizeWE", "SizeNWSE", "SizeNESW", "SizeAll", "UpArrow", "Hand", "Pin", "Person"];

    /// <summary>Which pointer each file is: from the pack's install.inf when it has one, else from the file names.</summary>
    public static Dictionary<string, string> Map(IReadOnlyList<string> files, string? inf)
    {
        var map = new Dictionary<string, string>();
        if (inf is not null)
        {
            // [Strings] pointer = "Normal.ani" …, and the scheme line lists them in Windows' order.
            var strings = Regex.Matches(inf, @"^\s*(\w+)\s*=\s*""?([^""\r\n]+?)""?\s*$", RegexOptions.Multiline)
                .ToDictionary(m => m.Groups[1].Value.ToLowerInvariant(), m => m.Groups[2].Value.Trim(), StringComparer.OrdinalIgnoreCase);
            var scheme = Regex.Match(inf, @"Schemes"".*$", RegexOptions.Multiline);
            if (scheme.Success)
            {
                var slots = scheme.Value.Split(',').Select(s => Regex.Matches(s, @"%(\w+)%").Select(m => m.Groups[1].Value).LastOrDefault()).Skip(3).ToList();
                // The line starts HKCU,"Control Panel\Cursors\Schemes","%SCHEME_NAME%",, then the pointers.
                for (int i = 0; i < slots.Count && i < Roles.Length; i++)
                    if (slots[i] is { } s && strings.TryGetValue(s, out var file) && files.FirstOrDefault(f => Path.GetFileName(f).Equals(file, StringComparison.OrdinalIgnoreCase)) is { } path)
                        map[Roles[i]] = path;
            }
            if (map.Count >= 3) return map;
            map.Clear();
        }
        foreach (var f in files)
        {
            var words = Regex.Split(Path.GetFileNameWithoutExtension(f).ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length > 0 && w != "aero").ToHashSet();
            bool Has(params string[] w) => w.Any(words.Contains);
            var role =
                Has("working", "appstarting", "background", "work", "progress") ? "AppStarting"
                : Has("busy", "wait", "loading") ? "Wait"
                : Has("help", "helpsel") ? "Help"
                : Has("cross", "precision", "crosshair") ? "Crosshair"
                : Has("text", "ibeam", "beam") ? "IBeam"
                : Has("pen", "handwriting") ? "NWPen"
                : Has("unavail", "unavailable", "no", "forbidden") ? "No"
                : Has("nwse", "dgn1", "diagonal1") ? "SizeNWSE"
                : Has("nesw", "dgn2", "diagonal2") ? "SizeNESW"
                : Has("ns", "vert", "vertical") ? "SizeNS"
                : Has("ew", "horz", "horizontal") ? "SizeWE"
                : Has("move", "sizeall") ? "SizeAll"
                : Has("up", "alternate", "alt") ? "UpArrow"
                : Has("link", "hand") ? "Hand"
                : Has("pin", "location") ? "Pin"
                : Has("person") ? "Person"
                : Has("arrow", "normal", "pointer", "default", "select") ? "Arrow"
                : null;
            if (role is not null) map.TryAdd(role, f);
        }
        return map;
    }

    /// <summary>Copies a set into Theme Exchange's cursor folder and makes it the user's pointers (old ones noted).</summary>
    public static void Apply(string name, string fromFolder, Dictionary<string, string> pointers, InstallRecord record)
    {
        var dest = Path.Combine(Settings.Folder, "Cursors", Regex.Replace(name, @"[^\w\-. ]", "_"));
        Directory.CreateDirectory(dest);
        record.AddFolder(dest);
        const string key = @"Control Panel\Cursors";
        using var k = Registry.CurrentUser.CreateSubKey(key);
        record.AddRegValue(@"HKCU\" + key, "", k.GetValue("") as string);
        foreach (var role in Roles)
        {
            record.AddRegValue(@"HKCU\" + key, role, k.GetValue(role, null, RegistryValueOptions.DoNotExpandEnvironmentNames) as string);
            if (!pointers.TryGetValue(role, out var rel)) continue;
            var target = Path.Combine(dest, Path.GetFileName(rel));
            File.Copy(Path.Combine(fromFolder, rel), target, overwrite: true);
            k.SetValue(role, target, RegistryValueKind.ExpandString);
        }
        k.SetValue("", name);
        Refresh();
    }

    public static void Refresh() => SystemParametersInfoW(0x0057, 0, 0, 0x01 | 0x02); // SPI_SETCURSORS, update and broadcast

    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action, uint param, nint pv, uint winIni);
}

/// <summary>Wallpapers from a pack: kept, and one set as the desktop background (per user).</summary>
public static class Wallpapers
{
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.MyPictures), "Theme Exchange");

    /// <summary>Copies the pictures into Pictures\Theme Exchange\{pack}. Returns the copies.</summary>
    public static List<string> Keep(string pack, string fromFolder, IEnumerable<string> rels, InstallRecord record)
    {
        var dest = Path.Combine(Folder, Regex.Replace(pack, @"[^\w\-. ]", "_"));
        Directory.CreateDirectory(dest);
        record.AddFolder(dest);
        var copies = new List<string>();
        foreach (var rel in rels)
        {
            var target = Path.Combine(dest, Path.GetFileName(rel));
            File.Copy(Path.Combine(fromFolder, rel), target, overwrite: true);
            copies.Add(target);
        }
        return copies;
    }

    public static void Set(string file, InstallRecord record)
    {
        using var k = Registry.CurrentUser.CreateSubKey(@"Control Panel\Desktop");
        record.AddRegValue(@"HKCU\Control Panel\Desktop", "Wallpaper", k.GetValue("Wallpaper") as string);
        Apply(file);
    }

    public static void Apply(string file)
    {
        var buffer = Marshal.StringToHGlobalUni(file);
        try { SystemParametersInfoW(0x0014, 0, buffer, 0x01 | 0x02); } // SPI_SETDESKWALLPAPER
        finally { Marshal.FreeHGlobal(buffer); }
    }

    [DllImport("user32.dll")] static extern bool SystemParametersInfoW(uint action, uint param, nint pv, uint winIni);
}

/// <summary>Icon packs kept in Pictures\Theme Exchange\Icons, to use anywhere (folders, shortcuts, desktop).</summary>
public static class IconLibrary
{
    public static string Folder => Path.Combine(Wallpapers.Folder, "Icons");

    /// <summary>Copies a set's icons (keeping its sub-folders). Returns the folder.</summary>
    public static string Keep(IconSet set, string fromFolder, InstallRecord record)
    {
        var src = Path.Combine(fromFolder, set.Folder);
        var dest = Path.Combine(Folder, Regex.Replace(set.Name, @"[^\w\-. !]", "_"));
        foreach (var f in Directory.EnumerateFiles(src, "*.ico", SearchOption.AllDirectories))
        {
            var target = Path.Combine(dest, Path.GetRelativePath(src, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target, overwrite: true);
        }
        record.AddFolder(dest);
        return dest;
    }
}
