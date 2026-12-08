using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WTE.Core;

/// <summary>How a tool runs, which decides what can be controlled from the Toolkit.</summary>
public enum ToolKind
{
    /// <summary>A program that runs in the background (tray, dock, desktop): it can be started, stopped and started with Windows.</summary>
    Background,
    /// <summary>Lives inside Explorer (StartAllBack, ExplorerPatcher): on while installed.</summary>
    InExplorer,
    /// <summary>Windhawk: a service that loads mods; each mod is turned on or off.</summary>
    Mods,
    /// <summary>Changes settings and closes (Winaero Tweaker): nothing to keep running.</summary>
    Settings,
    /// <summary>Starts with Windows by its own task and works inside the window manager (DWMBlurGlass): on while installed.</summary>
    InWindows,
}

/// <summary>Whether a tool starts with Windows, and whether this app can change it.</summary>
/// <param name="CanChange">False when the setting belongs to all users (only the tool or an administrator changes it).</param>
public sealed record StartupState(bool On, bool CanChange);

/// <summary>One Windhawk mod on this PC.</summary>
public sealed record InstalledMod(string Id, string Name, string? Version, bool Enabled);

/// <summary>One Rainmeter skin (a folder of .ini files under Skins) and whether it is on the desktop.</summary>
public sealed record RainmeterSkin(string Config, bool Active);

/// <summary>
/// Switching themes cleanly: the parts an earlier theme's pack turned on (Windhawk mods, Rainmeter skins, xoblite) are
/// turned off when another theme is applied, so nothing of the old look stays behind. Only what a pack turned on: a mod the
/// user had on before Theme Exchange first touched it, or a skin of their own, is never turned off.
/// </summary>
public static class ThemeSwitch
{
    /// <summary>Mods a pack turned on: Theme Exchange installed them, or they were off before it first changed them.</summary>
    public static List<string> PackMods(InstallRecord r) => r.Mods.Where(m => !m.WasInstalled || m.WasDisabled).Select(m => m.Id).ToList();

    /// <summary>The pack mods that are on now (to turn off when the new theme does not use them).</summary>
    public static List<string> ModsOn(InstallRecord r) => Windhawk.IsPortable ? [] : PackMods(r).Where(Windhawk.IsEnabled).ToList();

    /// <summary>Rainmeter skins shown now that came from packs (configs under the skin folders packs unpacked).</summary>
    public static List<string> PackSkinsShown(InstallRecord r, string? skinsFolder = null, string? ini = null)
    {
        skinsFolder ??= RainmeterSkins.SkinsFolder;
        var suites = r.Skins.Select(Path.GetFileName).Where(n => n is { Length: > 0 }).ToHashSet(StringComparer.OrdinalIgnoreCase);
        return ToolControl.RainmeterSkins(skinsFolder, ini).Where(s => s.Active && suites.Contains(s.Config.Split(Path.DirectorySeparatorChar)[0])).Select(s => s.Config).ToList();
    }

    /// <summary>Hides the packs' skins. Returns how many.</summary>
    public static async Task<int> HidePackSkinsAsync(InstallRecord r)
    {
        if (Companions.ById("rainmeter") is not { } rm || !ToolControl.IsRunning(rm)) return 0;
        var shown = PackSkinsShown(r);
        foreach (var config in shown) await ToolControl.SetSkinAsync(config, false);
        return shown.Count;
    }

    /// <summary>xoblite, which only a pack sets up: stopped and no longer started with Windows. True when it was running.</summary>
    public static async Task<bool> StopXobliteAsync()
    {
        if (Companions.ById("xoblite") is not { } xo || !ToolControl.IsRunning(xo)) return false;
        await ToolControl.StopAsync(xo);
        ToolControl.SetStartup(xo, false);
        return true;
    }
}

/// <summary>
/// Controls each companion tool on its own, from the app: start and stop it, start it with Windows (the same switch as
/// Windows' Startup apps), and the parts each tool has (Windhawk's mods, StartAllBack's style and Start button, Rainmeter's
/// skins). Nothing here opens the tool's own window.
/// </summary>
public static class ToolControl
{
    public static ToolKind KindOf(Companion c) => c.Id switch
    {
        "startallback" or "explorerpatcher" => ToolKind.InExplorer,
        "windhawk" => ToolKind.Mods,
        "winaerotweaker" => ToolKind.Settings,
        "nilesoftshell" or SystemTools.ExplorerBlurMica => ToolKind.InExplorer,
        SystemTools.DwmBlurGlass => ToolKind.InWindows,
        _ => ToolKind.Background,
    };

    static string? ProcessName(Companion c) => Toolkit.ProgramOf(c) is { } exe ? Path.GetFileNameWithoutExtension(exe) : null;

    public static bool IsRunning(Companion c)
    {
        if (ProcessName(c) is not { } name) return false;
        var found = Process.GetProcessesByName(name);
        foreach (var p in found) p.Dispose();
        return found.Length > 0;
    }

    /// <summary>Starts the tool in the background (its own tray or dock; no settings window). Null when it started.</summary>
    public static string? Start(Companion c)
    {
        if (c.Msix is { } msix) return MsixApps.Start(msix) is { } err ? $"Could not start {c.Name}: {err}" : null;
        if (Toolkit.ProgramOf(c) is not { } exe) return $"{c.Name} is not installed.";
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) })?.Dispose();
            return null;
        }
        catch (Exception ex) { return $"Could not start {c.Name}: {ex.Message}"; }
    }

    /// <summary>Stops the tool: Rainmeter is asked to quit (it saves its layout), the others are closed. Null when it stopped.</summary>
    public static async Task<string?> StopAsync(Companion c)
    {
        if (Toolkit.ProgramOf(c) is not { } exe || ProcessName(c) is not { } name) return null;
        try
        {
            if (c.Id == "rainmeter")
            {
                Process.Start(new ProcessStartInfo(exe, "!Quit") { UseShellExecute = false, CreateNoWindow = true })?.Dispose();
                for (int i = 0; i < 20 && IsRunning(c); i++) await Task.Delay(250);
            }
            foreach (var p in Process.GetProcessesByName(name))
                using (p)
                {
                    try { if (!p.CloseMainWindow() || !p.WaitForExit(2000)) p.Kill(); } catch (Exception) { }
                }
            for (int i = 0; i < 12 && IsRunning(c); i++) await Task.Delay(250);
            return IsRunning(c) ? $"{c.Name} did not stop. It may run as administrator: close it from its tray icon." : null;
        }
        catch (Exception ex) { return $"Could not stop {c.Name}: {ex.Message}"; }
    }

    // ---- Start with Windows: the entries Windows' Startup apps lists, and its on/off marks (StartupApproved). ----

    const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Approved = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\";

    static bool Matches(Companion c, string name, string? command, string? exeName) =>
        c.Aliases.Any(a => Companions.Key(name).Contains(a))
        || (exeName is not null && command is not null && command.Contains(exeName, StringComparison.OrdinalIgnoreCase));

    /// <summary>Where the tool starts with Windows from: a Run value or a Startup folder shortcut, for this user or for all.</summary>
    static (RegistryKey Hive, string Group, string Name)? Entry(Companion c)
    {
        var exeName = Toolkit.ProgramOf(c) is { } exe ? Path.GetFileName(exe) : null;
        foreach (var hive in new[] { Registry.CurrentUser, Registry.LocalMachine })
        {
            using var run = hive.OpenSubKey(RunKey);
            foreach (var n in run?.GetValueNames() ?? [])
                if (Matches(c, n, run!.GetValue(n) as string, exeName)) return (hive, "Run", n);
            var folder = Environment.GetFolderPath(hive == Registry.CurrentUser ? Environment.SpecialFolder.Startup : Environment.SpecialFolder.CommonStartup);
            if (Directory.Exists(folder))
                foreach (var lnk in Directory.EnumerateFiles(folder, "*.lnk"))
                    if (Matches(c, Path.GetFileNameWithoutExtension(lnk), null, null)) return (hive, "StartupFolder", Path.GetFileName(lnk));
        }
        return null;
    }

    static bool IsApproved(RegistryKey hive, string group, string name)
    {
        using var k = hive.OpenSubKey(Approved + group);
        // Windows marks an entry turned off with an odd first byte (3), on with 2; no mark means on.
        return k?.GetValue(name) is not byte[] { Length: > 0 } b || (b[0] & 1) == 0;
    }

    /// <summary>Null for tools that do not run by themselves (Windhawk runs as a service; the Explorer tools are always on).</summary>
    public static StartupState? Startup(Companion c)
    {
        if (KindOf(c) != ToolKind.Background) return null;
        if (c.Msix is not null) return null; // a packaged app starts with Windows by its own switch
        if (Entry(c) is not { } e) return new(false, true);
        return new(IsApproved(e.Hive, e.Group, e.Name), e.Hive == Registry.CurrentUser);
    }

    /// <summary>Turns starting with Windows on or off, the way Windows' Startup apps does; adds an entry for this user if there is none.</summary>
    public static string? SetStartup(Companion c, bool on)
    {
        try
        {
            if (Entry(c) is { } e)
            {
                if (e.Hive != Registry.CurrentUser) return $"{c.Name} starts with Windows for every user; change it in {c.Name} itself.";
                using var k = Registry.CurrentUser.CreateSubKey(Approved + e.Group);
                var mark = new byte[12];
                mark[0] = (byte)(on ? 2 : 3);
                if (!on) BitConverter.GetBytes(DateTime.UtcNow.ToFileTimeUtc()).CopyTo(mark, 4);
                k.SetValue(e.Name, mark, RegistryValueKind.Binary);
                return null;
            }
            if (!on) return null;
            if (Toolkit.ProgramOf(c) is not { } exe) return $"{c.Name} is not installed.";
            using (var run = Registry.CurrentUser.CreateSubKey(RunKey)) run.SetValue(c.Name, $"\"{exe}\"");
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // ---- Windhawk: its mods, each on or off. ----

    /// <summary>The mods in Windhawk's registry, with the names their source files give them.</summary>
    public static List<InstalledMod> WindhawkMods()
    {
        var result = new List<InstalledMod>();
        var (appData, reg) = Windhawk.Storage();
        try
        {
            using var mods = Registry.LocalMachine.OpenSubKey(reg + @"\Engine\Mods");
            foreach (var id in mods?.GetSubKeyNames() ?? [])
            {
                using var k = mods!.OpenSubKey(id);
                if (k is null) continue;
                var name = id;
                var source = Path.Combine(appData, "ModsSource", id + ".wh.cpp");
                if (File.Exists(source))
                    foreach (var line in File.ReadLines(source).Take(60))
                        if (Regex.Match(line, @"^//\s*@name\s+(.+?)\s*$") is { Success: true } m) { name = m.Groups[1].Value; break; }
                result.Add(new(id, name, k.GetValue("Version") as string, k.GetValue("Disabled") is not 1));
            }
        }
        catch (Exception) { }
        return result.OrderBy(m => m.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>Writes the mods to turn on or off for the elevated copy ("--windhawk-mods &lt;file&gt;").</summary>
    public static void SaveModSwitches(string file, Dictionary<string, bool> switches) => File.WriteAllText(file, JsonSerializer.Serialize(switches));

    public static Dictionary<string, bool> LoadModSwitches(string file) =>
        JsonSerializer.Deserialize<Dictionary<string, bool>>(File.ReadAllText(file)) ?? [];

    // ---- StartAllBack: which of its styles and Start buttons is used. ----

    public static IReadOnlyList<string> SabStyles() => Files(StartAllBack.Folder, "Styles", "*.msstyles");
    public static IReadOnlyList<string> SabOrbs() => Files(StartAllBack.Folder, "Orbs", "*.*").Where(f => Path.GetExtension(f).ToLowerInvariant() is ".svg" or ".png" or ".bmp").ToList();

    static IReadOnlyList<string> Files(string? root, string folder, string pattern)
    {
        var dir = root is null ? null : Path.Combine(root, folder);
        return dir is not null && Directory.Exists(dir) ? Directory.EnumerateFiles(dir, pattern).Order(StringComparer.OrdinalIgnoreCase).ToList() : [];
    }

    /// <summary>
    /// The bar at the top of File Explorer windows, StartAllBack's "FrameStyle": 0 Windows 11's command bar (follows the dark
    /// theme), 1 Windows 10's ribbon, 2 Windows 7's command bar (white unless the theme styles it).
    /// </summary>
    public static readonly IReadOnlyList<string> ExplorerBars = ["Windows 11 command bar", "Windows 10 ribbon", "Windows 7 command bar"];

    public static int SabExplorerBar()
    {
        using var k = Registry.CurrentUser.OpenSubKey(StartAllBack.Key);
        return k?.GetValue("FrameStyle") is int v && v >= 0 && v < ExplorerBars.Count ? v : 0;
    }

    public static void SetSabExplorerBar(int bar)
    {
        using var k = Registry.CurrentUser.CreateSubKey(StartAllBack.Key);
        k.SetValue("FrameStyle", bar, RegistryValueKind.DWord);
    }

    public static string? SabValue(string name)
    {
        using var k = Registry.CurrentUser.OpenSubKey(StartAllBack.Key);
        return k?.GetValue(name) as string;
    }

    /// <summary>Sets StartAllBack's taskbar and Start menu style (a file name in its Styles folder; null: its own look) and Start button (null: its own).</summary>
    public static void SetSab(string? style, string? orb)
    {
        using var k = Registry.CurrentUser.CreateSubKey(StartAllBack.Key);
        foreach (var name in new[] { "TaskbarStyle", "AlterStyle" })
            if (style is null) k.DeleteValue(name, false);
            else k.SetValue(name, Path.GetFileName(style), RegistryValueKind.String);
        if (!string.Equals(k.GetValue("OrbBitmap") as string, orb, StringComparison.OrdinalIgnoreCase)) StartAllBack.ForgetOrbSize();
        if (orb is null) k.DeleteValue("OrbBitmap", false);
        else k.SetValue("OrbBitmap", orb, RegistryValueKind.String);
    }

    // ---- Rainmeter: its skins, each on the desktop or not. ----

    static string RainmeterIni => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Rainmeter", "Rainmeter.ini");

    /// <summary>Every skin under Rainmeter's Skins folder (a folder holding .ini files), and whether Rainmeter shows it.</summary>
    public static List<RainmeterSkin> RainmeterSkins(string? skinsFolder = null, string? ini = null)
    {
        skinsFolder ??= WTE.Core.RainmeterSkins.SkinsFolder;
        var active = ActiveConfigs(ini ?? RainmeterIni);
        var result = new List<RainmeterSkin>();
        if (!Directory.Exists(skinsFolder)) return result;
        foreach (var dir in Directory.EnumerateDirectories(skinsFolder, "*", SearchOption.AllDirectories))
        {
            var rel = Path.GetRelativePath(skinsFolder, dir);
            if (rel.Split(Path.DirectorySeparatorChar).Any(p => p.StartsWith('@'))) continue; // @Resources: not a skin
            if (!Directory.EnumerateFiles(dir, "*.ini").Any()) continue;
            result.Add(new(rel, active.Contains(rel)));
        }
        return result.OrderBy(s => s.Config, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>The skins Rainmeter.ini marks as loaded ("[Config]" with "Active=" a number above 0).</summary>
    public static HashSet<string> ActiveConfigs(string ini)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (!File.Exists(ini)) return result;
        string? section = null;
        foreach (var raw in File.ReadLines(ini))
        {
            var line = raw.Trim();
            if (line.StartsWith('[') && line.EndsWith(']')) { section = line[1..^1]; continue; }
            var m = Regex.Match(line, @"^Active\s*=\s*(\d+)", RegexOptions.IgnoreCase);
            if (section is not null && m.Success && int.Parse(m.Groups[1].Value) > 0) result.Add(section);
        }
        return result;
    }

    /// <summary>Shows or hides a skin on the desktop (Rainmeter's own bangs; Rainmeter is started first if it is not running).</summary>
    public static async Task<string?> SetSkinAsync(string config, bool on)
    {
        if (Companions.ById("rainmeter") is not { } rm || Toolkit.ProgramOf(rm) is not { } exe) return "Rainmeter is not installed.";
        try
        {
            if (!IsRunning(rm))
            {
                if (!on) return null;
                Start(rm);
                for (int i = 0; i < 20 && !IsRunning(rm); i++) await Task.Delay(250);
                await Task.Delay(1000);
            }
            var bang = on ? "!ActivateConfig" : "!DeactivateConfig";
            using var p = Process.Start(new ProcessStartInfo(exe, $"{bang} \"{config}\"") { UseShellExecute = false, CreateNoWindow = true });
            p?.WaitForExit(5000);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
