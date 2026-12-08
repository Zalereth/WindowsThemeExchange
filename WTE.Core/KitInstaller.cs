using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WTE.Core;

/// <summary>Which parts of a kit to set up, and for which look.</summary>
/// <param name="Variant">The author's colour variant ("Blue"), or null for the standard one.</param>
/// <param name="Light">The theme is light: StartAllBack gets its light style.</param>
public sealed record KitChoice(string? Variant, bool Light, bool StartAllBack = true, bool Mods = true, bool Icons = true, bool Xoblite = true, bool Skin = true,
    bool Blur = false, bool ExplorerBlur = false);

/// <summary>
/// Sets a theme's kit into the tools it pairs with, the way its author made it:
/// StartAllBack's taskbar style and Start orb, Windhawk's mods with the author's settings (installing or updating each mod
/// from Windhawk's catalog), the icon theme for Resource Redirect, xoblite's menu style, the Rainmeter skin.
/// Everything that needs administrator rights goes in one step (<see cref="KitPlan"/>), so Windows asks once.
/// Everything changed is noted in the install record, for "Restore Windows default".
/// </summary>
public sealed class KitInstaller(HttpClient http, InstallRecord record)
{
    static string Downloads => Path.Combine(CompanionInstaller.DownloadFolder, "windhawk");

    /// <summary>Downloads what the kit needs and builds the administrator step. Notes say what will happen, or what can't.</summary>
    public async Task<(KitPlan Plan, List<string> Notes)> PrepareAsync(PackKit kit, KitChoice choice, IProgress<string>? progress, CancellationToken ct = default)
    {
        var plan = new KitPlan();
        var notes = new List<string>();

        // StartAllBack: its styles and orbs live in its own folder.
        if (choice.StartAllBack && StartAllBack.Folder is { } sab && kit.SabStyles.Count + kit.SabOrbs.Count > 0)
        {
            foreach (var s in kit.SabStyles) plan.Copies[s] = Path.Combine(sab, "Styles", Path.GetFileName(s));
            foreach (var o in kit.SabOrbs) plan.Copies[o] = Path.Combine(sab, "Orbs", Path.GetFileName(o));
        }

        // DWMBlurGlass and ExplorerBlurMica: the author's config.ini over theirs (kept aside), in Program Files.
        if (choice.Blur && kit.BlurConfigFor(choice.Light) is { } blur && Companions.ById(SystemTools.DwmBlurGlass) is { } dbg && CompanionInstaller.IsInstalled(dbg))
        {
            plan.Copies[blur] = SystemTools.ConfigFile(dbg);
            plan.RefreshBlur = true;
        }
        if (choice.ExplorerBlur && kit.ExplorerBlurConfigFor(choice.Light) is { } ebm && Companions.ById(SystemTools.ExplorerBlurMica) is { } eb && CompanionInstaller.IsInstalled(eb))
            plan.Copies[ebm] = SystemTools.ConfigFile(eb);

        // Windhawk: each mod from its catalog, with the author's settings.
        var wantMods = choice.Mods && kit.Mods.Count > 0;
        var wantIcons = choice.Icons && kit.IconTheme is not null;
        if ((wantMods || wantIcons) && Windhawk.IsPortable)
            notes.Add("Windhawk is the portable version, which keeps mods in its own files: set the mods up in Windhawk itself");
        else if ((wantMods || wantIcons) && Windhawk.Folder is { } wh)
        {
            progress?.Report("Reading Windhawk's mod catalog…");
            var catalog = await Windhawk.CatalogAsync(http, ct);
            if (wantMods)
                foreach (var m in kit.ModsFor(choice.Variant))
                {
                    if (!catalog.TryGetValue(m.Name, out var mod)) { notes.Add($"{m.Name} is not in Windhawk's catalog"); continue; }
                    Dictionary<string, string> pack;
                    try { pack = m.HasSettings ? Windhawk.Flatten(await File.ReadAllTextAsync(m.File, ct)) : []; }
                    catch (Exception) { notes.Add($"{m.Name}: the pack's settings could not be read, so the mod keeps its own"); pack = []; }
                    plan.Mods.Add(await StepFor(http, mod, PointAtOrbs(pack, kit.StartOrbs), progress, ct));
                }
            if (wantIcons && catalog.TryGetValue("icon-resource-redirect", out var redirect))
            {
                var icons = kit.IconThemeFor(choice.Light)!;
                var dest = Path.Combine(wh, Path.GetFileName(icons));
                plan.Copies[icons] = dest;
                plan.Mods.Add(await StepFor(http, redirect, new()
                {
                    ["themePaths[0]"] = dest + "\\",
                    ["iconTheme"] = "",        // a theme picked from the mod's online list would win over this one
                    ["allResourceRedirect"] = "1",
                }, progress, ct));
            }
            plan.RestartWindhawk = plan.Mods.Count > 0;
        }
        return (plan, notes);
    }

    /// <summary>
    /// Authors tell you to copy their Start button pictures to "C:\Windhawk\StartOrbs" and point their taskbar style there.
    /// Instead the pictures stay with the theme's kept kit and the style points at them; nothing goes in the root of C:.
    /// </summary>
    public static Dictionary<string, string> PointAtOrbs(Dictionary<string, string> pack, string? orbs)
    {
        if (orbs is null) return pack;
        var at = new Regex(@"[A-Za-z]:\\(?:[^\\""<>|]*\\)*?Start\s*Orbs?\\([^\\""<>|]+?\.(?:png|svg|bmp|jpe?g|ico))", RegexOptions.IgnoreCase);
        return pack.ToDictionary(p => p.Key, p => at.Replace(p.Value, m =>
            File.Exists(Path.Combine(orbs, m.Groups[1].Value)) ? Path.Combine(orbs, m.Groups[1].Value) : m.Value), StringComparer.Ordinal);
    }

    /// <summary>
    /// The kit's Tacky Borders config for a light or dark theme, into tacky-borders' own config (it reloads by itself). A whole
    /// config replaces the user's, kept aside first; a note with a few settings changes just those. Returns what was done.
    /// </summary>
    public string? SetUpBorders(PackKit kit, bool light, string? path = null)
    {
        if (kit.BorderConfigFor(light) is not { } file) return null;
        path ??= ToolSettings.TackyConfig;
        var text = File.ReadAllText(file);
        if (Regex.IsMatch(text, @"^global\s*:", RegexOptions.Multiline))
        {
            new YamlDotNet.RepresentationModel.YamlStream().Load(new StringReader(text)); // a broken file is refused, not written
            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            if (File.Exists(path))
            {
                var original = path + ".before-theme-exchange";
                if (!File.Exists(original)) File.Copy(path, original);
                record.AddFile(path, original);
            }
            else record.AddFile(path, null);
            File.WriteAllText(path, text);
        }
        else if (ToolSettings.TackyFrom(text) is { Count: > 0 } s) ToolSettings.ApplyTacky(s, path, record);
        else return null;
        StartTacky();
        return Path.GetFileNameWithoutExtension(file);
    }

    /// <summary>tacky-borders only draws while it runs: started if it is installed and not running.</summary>
    static void StartTacky()
    {
        if (Companions.ById("tackyborders") is not { } t || Toolkit.ProgramOf(t) is not { } exe) return;
        if (Process.GetProcessesByName(Path.GetFileNameWithoutExtension(exe)).Length > 0) return; // it watches its config
        try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }); } catch (Exception) { }
    }

    /// <summary>
    /// The Windhawk mods with a newer version in its catalog (Resource Redirect, the icon changer, among them), downloaded and
    /// ready for the administrator step ("--apply-kit"). Each keeps its settings and stays on or off as it is.
    /// </summary>
    public static async Task<List<ModStep>> ModUpdatesAsync(HttpClient http, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (Windhawk.Folder is null || Windhawk.IsPortable) return [];
        var installed = Windhawk.InstalledVersions();
        if (installed.Count == 0) return [];
        var steps = new List<ModStep>();
        foreach (var (mod, _) in Windhawk.Outdated(installed, await Windhawk.CatalogAsync(http, ct)))
        {
            var step = await StepFor(http, mod, null, progress, ct);
            step.KeepState = true;
            steps.Add(step);
        }
        return steps;
    }

    /// <summary>The Windhawk mod that fixes Control Panel's white header and sidebar under themes by artists (by chip33).</summary>
    public const string ControlPanelFix = "control-panel-color-fix";

    /// <summary>
    /// One mod from Windhawk's catalog, installed (or updated) with its own settings and turned on, for the administrator
    /// step ("--apply-kit"). Null when Windhawk is missing or portable, or the catalog does not have it.
    /// </summary>
    public static async Task<KitPlan?> SingleModAsync(HttpClient http, string id, IProgress<string>? progress = null, CancellationToken ct = default)
    {
        if (Windhawk.Folder is null || Windhawk.IsPortable) return null;
        progress?.Report("Reading Windhawk's mod catalog…");
        if (!(await Windhawk.CatalogAsync(http, ct)).TryGetValue(id, out var mod)) return null;
        var plan = new KitPlan { RestartWindhawk = true };
        plan.Mods.Add(await StepFor(http, mod, null, progress, ct));
        return plan;
    }

    static async Task<ModStep> StepFor(HttpClient http, WindhawkMod mod, Dictionary<string, string>? pack, IProgress<string>? progress, CancellationToken ct)
    {
        var dir = Path.Combine(Downloads, mod.Id, mod.Version);
        Directory.CreateDirectory(dir);
        var source = Path.Combine(dir, mod.Id + ".wh.cpp");
        if (!File.Exists(source)) await File.WriteAllTextAsync(source, await http.GetStringAsync(Windhawk.ModFile(mod.Id, mod.Version, ".wh.cpp"), ct), ct);
        var step = new ModStep
        {
            Id = mod.Id, Version = mod.Version,
            Include = string.Join('|', mod.Include), Exclude = string.Join('|', mod.Exclude), Architecture = string.Join('|', mod.Architecture),
            Settings = pack is null ? null : Windhawk.Merge(Windhawk.Defaults(await File.ReadAllTextAsync(source, ct)), pack),
        };
        // Installed at this version already: only its settings change.
        if (Windhawk.InstalledVersion(mod.Id) == mod.Version) return step;
        progress?.Report($"Downloading the Windhawk mod {mod.Name} {mod.Version}…");
        foreach (var arch in Architectures(mod.Architecture))
        {
            var dll = Path.Combine(dir, $"{arch}.dll");
            if (!File.Exists(dll)) await File.WriteAllBytesAsync(dll, await http.GetByteArrayAsync(Windhawk.ModFile(mod.Id, mod.Version, $"_{arch}.dll"), ct), ct);
            step.Dlls[arch] = dll;
        }
        step.Source = source;
        return step;
    }

    /// <summary>Windhawk's folders for a mod's architectures ("x86-64" → 64). None listed: every one this PC runs.</summary>
    static IEnumerable<string> Architectures(string[] listed)
    {
        var arm = RuntimeInformation.OSArchitecture == Architecture.Arm64;
        if (listed.Length == 0) return arm ? ["32", "64", "arm64"] : ["32", "64"];
        return listed.Select(a => a switch { "x86" => "32", "x86-64" or "amd64" => "64", "arm64" => "arm64", _ => "" })
            .Where(a => a.Length > 0 && (a != "arm64" || arm)).Distinct();
    }

    /// <summary>After the administrator step: notes it, then StartAllBack's own settings (they are per user).</summary>
    public async Task<List<string>> FinishAsync(PackKit kit, KitChoice choice, KitPlan done)
    {
        record.AddKitStep(done);
        var said = new List<string>();
        if (done.Mods.Count > 0) said.Add($"{done.Mods.Count} Windhawk mod{(done.Mods.Count == 1 ? "" : "s")} set as the author made them");
        if (choice.StartAllBack && StartAllBack.Folder is { } sab && kit.SabStyleFor(choice.Light) is { } style)
        {
            // As StartAllBack's own settings save them: the style's file name (from its Styles folder) for the taskbar and
            // for the Start menu, and the Start button picture by its full path.
            StartAllBack.Set("TaskbarStyle", Path.GetFileName(style), record);
            StartAllBack.Set("AlterStyle", Path.GetFileName(style), record);
            if (kit.SabOrbFor(choice.Light) is { } orb) StartAllBack.Set("OrbBitmap", Path.Combine(sab, "Orbs", Path.GetFileName(orb)), record);
            said.Add($"StartAllBack styled with {Path.GetFileNameWithoutExtension(style)}");
            await Shell.RestartExplorerAsync(); // StartAllBack reads its style when the taskbar starts
            if (choice.ExplorerBlur) return said; // that restart loaded ExplorerBlurMica's new settings too
        }
        // Only Start button pictures (cakeOS, Lyra, 11XP): the one for this look, on StartAllBack's own style.
        else if (choice.StartAllBack && StartAllBack.Folder is { } sab2 && kit.SabOrbFor(choice.Light) is { } orbOnly)
        {
            StartAllBack.Set("OrbBitmap", Path.Combine(sab2, "Orbs", Path.GetFileName(orbOnly)), record);
            said.Add($"StartAllBack's Start button is {Path.GetFileNameWithoutExtension(orbOnly)}");
            await Shell.RestartExplorerAsync();
            if (choice.ExplorerBlur) return said;
        }
        // ExplorerBlurMica reads its settings when Explorer starts.
        if (choice.ExplorerBlur && done.Copied.Concat(done.Copies.Values).Any(f => f.Contains("ExplorerBlurMica", StringComparison.OrdinalIgnoreCase)))
            await Shell.RestartExplorerAsync();
        return said;
    }

    /// <summary>xoblite: the author's settings and styles into its folder, started now and with Windows. Null when it worked.</summary>
    public string? SetUpXoblite(PackKit kit)
    {
        if (kit.Xoblite is not { } from || Companions.ById("xoblite") is not { } xo || Toolkit.ProgramOf(xo) is not { } exe) return "xoblite is not installed.";
        var folder = Path.GetDirectoryName(exe)!;
        CompanionInstaller.StopRunning(folder);
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(folder, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (File.Exists(target))
            {
                var backup = target + ".before-theme-exchange";
                if (!File.Exists(backup)) File.Copy(target, backup);
                record.AddFile(target, backup);
            }
            else record.AddFile(target, null);
            File.Copy(f, target, overwrite: true);
        }
        using (var run = Registry.CurrentUser.CreateSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run"))
        {
            record.AddRegValue(@"HKCU\Software\Microsoft\Windows\CurrentVersion\Run", "xoblite", run.GetValue("xoblite") as string);
            run.SetValue("xoblite", $"\"{exe}\"");
        }
        try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = folder }); }
        catch (Exception ex) { return $"Set up, but it could not start: {ex.Message}"; }
        return null;
    }

    /// <summary>The kit's Rainmeter skin for the variant: unpacked, and shown if Rainmeter is installed. Returns its name.</summary>
    public string? SetUpSkin(PackKit kit, string? variant)
    {
        if (kit.SkinFor(variant) is not { } skin) return null;
        var (folders, load) = RainmeterSkins.Unpack(skin);
        foreach (var d in folders) record.AddSkin(d);
        if (Companions.ById("rainmeter") is { } rm && Toolkit.ProgramOf(rm) is { } exe) RainmeterSkins.Load(exe, load);
        return Path.GetFileNameWithoutExtension(skin);
    }
}
