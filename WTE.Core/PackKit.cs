using System.Diagnostics;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using Microsoft.Win32;
using YamlDotNet.RepresentationModel;

namespace WTE.Core;

/// <summary>A Windhawk mod's settings file in a pack: "Windows 11 Taskbar Styler (Blue).txt" is that mod, Blue variant.</summary>
/// <param name="HasSettings">False for notes like "No settings required": the mod is installed with its own defaults.</param>
public sealed record PackMod(string Name, string? Variant, string File, bool HasSettings);

/// <summary>
/// The parts of a theme pack meant for the tools it pairs with, beside the Windows theme itself: StartAllBack taskbar
/// styles and Start orbs, Windhawk mod settings, a Resource Redirect icon theme, xoblite's menu style, Rainmeter skins and
/// fonts. Found by folder and file names the way theme authors lay packs out ("StartAllBack\Styles", "Windhawk Mods", ...).
/// </summary>
public sealed class PackKit
{
    public required string Root { get; init; }
    public List<string> SabStyles { get; } = [];
    public List<string> SabOrbs { get; } = [];
    public List<PackMod> Mods { get; } = [];
    /// <summary>A Resource Redirect theme folder (it has a theme.ini with [redirections]).</summary>
    public string? IconTheme => IconThemes.FirstOrDefault();
    /// <summary>Every Resource Redirect theme in the pack ("Windows-12-Dark-Mode", "Windows-12-Light-Mode").</summary>
    public List<string> IconThemes { get; } = [];

    /// <summary>The icon theme for a light or dark look: the one named for it, else one named for neither, else the first.</summary>
    public string? IconThemeFor(bool light)
    {
        bool Is(string d, string want) => Regex.IsMatch(Path.GetFileName(d), want, RegexOptions.IgnoreCase);
        const string dark = @"dark|black|night", lite = @"light|white|day";
        return IconThemes.FirstOrDefault(d => Is(d, light ? lite : dark))
            ?? IconThemes.FirstOrDefault(d => !Is(d, dark) && !Is(d, lite)) ?? IconTheme;
    }
    /// <summary>xoblite's settings folder (xoblite.rc, styles\).</summary>
    public string? Xoblite { get; set; }
    public List<string> Skins { get; } = [];
    public List<string> Fonts { get; } = [];
    /// <summary>Custom Windhawk mods (.wh.cpp / .cpp) that are not in Windhawk's catalog: listed, not installed.</summary>
    public List<string> CustomMods { get; } = [];
    /// <summary>The folder of Start button pictures the pack's taskbar style points at (the author's "C:\Windhawk\StartOrbs").</summary>
    public string? StartOrbs { get; set; }
    /// <summary>Tacky Borders configs: whole config.yaml files, or notes with a few of its settings.</summary>
    public List<string> BorderConfigs { get; } = [];
    /// <summary>DWMBlurGlass configs ("DWMBlurGlass Config (Dark Mode).ini", "DWMBlurGlass\config.ini").</summary>
    public List<string> BlurConfigs { get; } = [];
    /// <summary>ExplorerBlurMica configs ("ExplorerBlurMica Config (optional)\config.ini").</summary>
    public List<string> ExplorerBlurConfigs { get; } = [];

    public bool IsEmpty => SabStyles.Count == 0 && SabOrbs.Count == 0 && Mods.Count == 0 && IconTheme is null && Xoblite is null
                           && Skins.Count == 0 && Fonts.Count == 0 && BorderConfigs.Count == 0 && BlurConfigs.Count == 0 && ExplorerBlurConfigs.Count == 0;

    /// <summary>Colour variants the author made ("Blue"), besides the standard one. Empty when there is only one.</summary>
    public List<string> Variants =>
        Mods.Select(m => m.Variant).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase).ToList();

    /// <summary>The tools this kit has parts for (Companion ids).</summary>
    public IEnumerable<string> ToolIds()
    {
        if (SabStyles.Count + SabOrbs.Count > 0) yield return "startallback";
        if (Mods.Count > 0 || IconTheme is not null) yield return "windhawk";
        if (Xoblite is not null) yield return "xoblite";
        if (Skins.Count > 0) yield return "rainmeter";
        if (BorderConfigs.Count > 0) yield return "tackyborders";
        if (BlurConfigs.Count > 0) yield return SystemTools.DwmBlurGlass;
        if (ExplorerBlurConfigs.Count > 0) yield return SystemTools.ExplorerBlurMica;
    }

    /// <summary>One file per mod: the variant's, else the standard one.</summary>
    public List<PackMod> ModsFor(string? variant)
    {
        PackMod Pick(IGrouping<string, PackMod> g)
        {
            if (g.FirstOrDefault(m => variant is not null && string.Equals(m.Variant, variant, StringComparison.OrdinalIgnoreCase)) is { } exact) return exact;
            // "Dark Mode" picked for the taskbar, "Dark" for the Start menu: the one sharing a word.
            var near = g.Where(m => m.Variant is not null).MaxBy(m => SharedWords(m.Variant!, variant));
            if (near is not null && SharedWords(near.Variant!, variant) > 0) return near;
            return g.FirstOrDefault(m => m.Variant is null) ?? g.First();
        }
        return Mods.GroupBy(m => m.Name, StringComparer.OrdinalIgnoreCase).Select(Pick).ToList();
    }

    static int SharedWords(string a, string? b)
    {
        if (b is null) return 0;
        static HashSet<string> Words(string s) => Regex.Matches(s.ToLowerInvariant(), @"[a-z]{3,}").Select(m => m.Value)
            .Where(w => w is not ("mode" or "style" or "windows" or "with" or "the" or "and")).ToHashSet();
        return Words(a).Intersect(Words(b)).Count();
    }

    /// <summary>The variant that suits a light or dark theme ("Dark Mode", "DARK"), or null for the standard one.</summary>
    public string? VariantFor(bool light)
    {
        var want = light ? @"\b(light|white|day)\b" : @"\b(dark|black|night)\b";
        var matching = Variants.Where(v => Regex.IsMatch(v, want, RegexOptions.IgnoreCase)).ToList();
        // The plain one ("Dark Mode", not "Dark Mode (dock style)" or "imrik Dark"), the one most mods have, then the longer name.
        // Nothing names this look: null, the standard one.
        bool Plain(string v) => Regex.Replace(v, want + @"|\bmode\b|\btheme\b", "", RegexOptions.IgnoreCase).Trim().Length == 0;
        return matching.OrderByDescending(Plain)
            .ThenByDescending(v => Mods.Count(m => string.Equals(m.Variant, v, StringComparison.OrdinalIgnoreCase)))
            .ThenByDescending(v => v.Length).FirstOrDefault();
    }

    /// <summary>The Rainmeter skin for a variant: the one named for it, else the one named for no variant.</summary>
    public string? SkinFor(string? variant)
    {
        bool Named(string skin, string v) => Regex.IsMatch(Path.GetFileNameWithoutExtension(skin), $@"(?<![A-Za-z]){Regex.Escape(v)}(?![A-Za-z])", RegexOptions.IgnoreCase);
        if (variant is not null && Skins.FirstOrDefault(s => Named(s, variant)) is { } match) return match;
        return Skins.FirstOrDefault(s => !Variants.Any(v => Named(s, v))) ?? Skins.FirstOrDefault();
    }

    /// <summary>The StartAllBack style for a light or dark theme ("POP SAB White" / "POP SAB Black").</summary>
    /// <summary>The Start button picture: one named for the light or dark look, else a medium one, else the first.</summary>
    public string? SabOrbFor(bool light)
    {
        var want = light ? @"white|light|day" : @"black|dark|night";
        return SabOrbs.FirstOrDefault(o => Regex.IsMatch(Path.GetFileNameWithoutExtension(o), want, RegexOptions.IgnoreCase))
            ?? SabOrbs.FirstOrDefault(o => Regex.IsMatch(Path.GetFileNameWithoutExtension(o), @"medium", RegexOptions.IgnoreCase))
            ?? SabOrbs.FirstOrDefault();
    }

    public string? SabStyleFor(bool light)
    {
        var want = light ? @"white|light|day" : @"black|dark|night";
        return SabStyles.FirstOrDefault(s => Regex.IsMatch(Path.GetFileNameWithoutExtension(s), want, RegexOptions.IgnoreCase)) ?? SabStyles.FirstOrDefault();
    }

    public static PackKit Scan(string root)
    {
        var kit = new PackKit { Root = root };
        if (!Directory.Exists(root)) return kit;
        foreach (var file in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
            kit.Add(Path.GetRelativePath(root, file), file, () => SafeRead(file));
        return kit;
    }

    /// <summary>Sorts one file of a pack into the kit. <paramref name="path"/> is its full path, or its path in an archive.</summary>
    public void Add(string rel, string path, Func<string> read)
    {
        var parts = rel.Split('\\', '/');
        var ext = Path.GetExtension(rel).ToLowerInvariant();
        bool Under(string pattern) => parts.Take(parts.Length - 1).Any(p => Regex.IsMatch(p, pattern, RegexOptions.IgnoreCase));

        var picture = ext is ".svg" or ".png" or ".bmp" or ".orb";
        var name = Path.GetFileNameWithoutExtension(rel);
        if (Under(Sab) && ext == ".msstyles") SabStyles.Add(path);
        // "StartAllBack\Orbs", "SAB Orbs", "StartAllBack_Orbs", "StartAllBack Orb".
        else if (picture && (Under(Sab) && Under(@"^orbs?$") || Under(@"^(sab|start\s*all\s*back)[\s_\-]*orbs?$"))) SabOrbs.Add(path);
        else if (Path.GetFileName(rel).Equals("theme.ini", StringComparison.OrdinalIgnoreCase) && Under(WindhawkName + "|redirect")
                 && read().Contains("[redirections]", StringComparison.OrdinalIgnoreCase))
            IconThemes.Add(Path.GetDirectoryName(path)!);
        // The Start button pictures a taskbar style points at ("C:\Windhawk\StartOrbs\Dream OS.png").
        else if (picture && Under(WindhawkName) && parts.Length >= 2 && Regex.IsMatch(parts[^2], @"^start\s*orbs?$", RegexOptions.IgnoreCase))
            StartOrbs ??= Path.GetDirectoryName(path);
        else if (Under(WindhawkName) && ext is ".cpp") CustomMods.Add(path);
        // Mod settings: in "Windhawk Mods", "Windhwak mods", "Windhawk Taskbar", "Windhawk Windows 11 Taskbar Styler Mods", ...
        else if (ext is ".txt" or ".yaml" or ".yml" or ".json" && (Under(WindhawkName) || Under(@"styler\s*mods?$"))
                 && !Under(@"redirect|experimental") && !IsNotes(name))
        {
            var text = read();
            var hasSettings = Regex.IsMatch(text, @"^\s*(""[^""]+""|[\w$]+)\s*:", RegexOptions.Multiline);
            var folder = parts.Length >= 2 ? parts[^2] : "";
            var (mod, variant) = ParseMod(name, folder);
            // A set of mods in its own folder inside the Windhawk one ("Windhawk taskbars\Work Taskbar v2"): that set is a variant.
            if (variant is null && folder.Length > 0 && !Regex.IsMatch(folder, $@"{WindhawkName}|styler\s*mods?$|^mods?$", RegexOptions.IgnoreCase)) variant = folder;
            Mods.Add(new PackMod(mod, variant, path, hasSettings));
        }
        // Tacky Borders: "Tacky-borders configs\config - midnight.yaml", "Settings\tacky-borders\config.yaml",
        // "settings\Tacky-Borders (dark config).txt".
        else if (ext is ".yaml" or ".yml" or ".txt" && (Under(@"tacky") || Regex.IsMatch(name, @"tacky", RegexOptions.IgnoreCase)) && !IsNotes(name))
            BorderConfigs.Add(path);
        // Maplespe's tools: their config.ini, under the tool's name (folder or file), with its [config] section.
        else if (ext == ".ini" && (Under("dwm\\s*blur\\s*glass") || Regex.IsMatch(name, "dwm\\s*blur\\s*glass", RegexOptions.IgnoreCase))
                 && read().Contains("[config]", StringComparison.OrdinalIgnoreCase))
            BlurConfigs.Add(path);
        else if (ext == ".ini" && (Under("explorer\\s*blur\\s*mica") || Regex.IsMatch(name, "explorer\\s*blur\\s*mica", RegexOptions.IgnoreCase))
                 && read().Contains("[config]", StringComparison.OrdinalIgnoreCase))
            ExplorerBlurConfigs.Add(path);
        else if (Path.GetFileName(rel).Equals("xoblite.rc", StringComparison.OrdinalIgnoreCase)) Xoblite = Path.GetDirectoryName(path);
        else if (ext == ".rmskin") Skins.Add(path);
        else if (ext is ".ttf" or ".otf") Fonts.Add(path);
    }
    static string SafeRead(string file) { try { return File.ReadAllText(file); } catch (Exception) { return ""; } }

    /// <summary>
    /// The Windhawk mod a settings file is for, and the author's variant, from how authors name them:
    /// "Windows 11 Taskbar Styler (Blue)", "Nano Dark - Windows 11 Taskbar Styler", "Windows 11 Taskbar Styler - Dark Mode (dock style)",
    /// and "Windows 12 Dark Start Menu by niivu" in a "Windows 11 Start Menu Styler Mods" folder.
    /// </summary>
    public static (string Mod, string? Variant) ParseMod(string name, string folder)
    {
        const RegexOptions I = RegexOptions.IgnoreCase;
        name = Regex.Replace(name, @"\s*-\s*copy(\s*\(\d+\))?$|\s+copy$", "", I);
        name = Regex.Replace(name, @"\s+by\s+[\w.\-]+$", "", I).Trim();
        static string? Clean(string s) => Regex.Replace(s.Trim(' ', '-', '_', '–'), @"^\((.*)\)$", "$1").Trim() is { Length: > 0 } v ? v : null;
        static string Styler(string part) => "Windows 11 " + (Regex.IsMatch(part, "start", I) ? "Start Menu" : "Taskbar") + " Styler";

        var styler = Regex.Match(name, @"windows\s*1\d\s+(taskbar|start\s*menu)\s+styler", I);
        if (styler.Success)
            return (Styler(styler.Groups[1].Value), Clean(Regex.Replace(name.Remove(styler.Index, styler.Length), @"\s*-\s*$|^\s*-\s*", " ")));
        var forFolder = Regex.Match(folder, @"(taskbar|start\s*menu)\s+styler\s*mods?$", I);
        if (forFolder.Success && Regex.IsMatch(name, forFolder.Groups[1].Value.Replace(" ", @"\s*"), I)
            && !Regex.IsMatch(name, @"height|size|clock|label", I))
            return (Styler(forFolder.Groups[1].Value), Clean(Regex.Replace(name, @"windows\s*1\d|start\s*menu|taskbar", " ", I).Replace("  ", " ")));
        var m = Regex.Match(name, @"^(.*?)\s*\(([^)]+)\)\s*$");
        return m.Success ? (m.Groups[1].Value.Trim(), m.Groups[2].Value.Trim()) : (name, null);
    }

    const string Sab =@"^start[\s_\-]*all[\s_\-]*back$|^startisback|^sab$";
    /// <summary>Windhawk, as authors spell it in folder names (niivu's packs have "Windhwak mods" too).</summary>
    const string WindhawkName = @"wind?h(awk|wak)";
    static bool IsNotes(string name) => Regex.IsMatch(name, @"read\s*_?-?me|credits?|license|how\s*to", RegexOptions.IgnoreCase);

    /// <summary>The Tacky Borders config for a light or dark theme ("config - sunrise" / "config - midnight", "(dark config)").</summary>
    public string? BorderConfigFor(bool light) => ForLook(BorderConfigs, light);
    /// <summary>The DWMBlurGlass config for a light or dark theme ("DWMBlurGlass Config (Dark Mode).ini").</summary>
    public string? BlurConfigFor(bool light) => ForLook(BlurConfigs, light);
    public string? ExplorerBlurConfigFor(bool light) => ForLook(ExplorerBlurConfigs, light);

    /// <summary>The file named (or in a folder named) for the look, else one named for neither, else the first.</summary>
    static string? ForLook(List<string> files, bool light)
    {
        string Words(string f) => $"{Path.GetFileNameWithoutExtension(f)} {Path.GetFileName(Path.GetDirectoryName(f))}";
        bool Is(string f, string want) => Regex.IsMatch(Words(f), want, RegexOptions.IgnoreCase);
        const string dark = @"dark|black|night|midnight", lite = @"light|white|day|sunrise";
        return files.FirstOrDefault(f => Is(f, light ? lite : dark))
            // "DWMBlurGlass-spectrum" before its "spectrum 2".
            ?? files.Where(f => !Is(f, dark) && !Is(f, lite)).OrderBy(f => Path.GetFileName(f).Length).FirstOrDefault()
            ?? files.FirstOrDefault();
    }

    /// <summary>Whether a pack file belongs to a kit (copied aside when the pack is imported).</summary>
    public static bool IsKitPath(string rel)
    {
        var parts = rel.Split('\\', '/');
        var ext = Path.GetExtension(rel).ToLowerInvariant();
        if (ext is ".rmskin" or ".ttf" or ".otf") return true;
        if (ext is ".exe" or ".bat" or ".cmd" or ".ps1" or ".vbs" or ".js" or ".msi" or ".scr" or ".com") return false;
        var folders = parts.Take(parts.Length - 1).ToList();
        if (folders.Any(p => Regex.IsMatch(p, $@"{Sab}|{WindhawkName}|^xoblite$|^(sab|start\s*all\s*back)[\s_\-]*orbs?$|styler\s*mods?$", RegexOptions.IgnoreCase))) return true;
        if (ext == ".ini" && Regex.IsMatch(rel, @"dwm\s*blur\s*glass|explorer\s*blur\s*mica", RegexOptions.IgnoreCase)) return true;
        return ext is ".yaml" or ".yml" or ".txt" && (folders.Any(p => p.Contains("tacky", StringComparison.OrdinalIgnoreCase))
                                                      || rel.Contains("tacky", StringComparison.OrdinalIgnoreCase));
    }
}

/// <summary>
/// Kit files kept per theme in %LocalAppData%\WTE\Kits, so a theme's tool settings can be applied whenever it is applied,
/// long after the download is gone.
/// </summary>
public static class KitStore
{
    public static string Folder => Path.Combine(Settings.Folder, "Kits");
    static string IndexFile => Path.Combine(Folder, "index.json");

    static Dictionary<string, string> Index()
    {
        try { return JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(IndexFile)) ?? []; }
        catch (Exception) { return []; }
    }

    static string Safe(string key) => Regex.Replace(key, @"[^A-Za-z0-9_\-. ]", "_");

    /// <summary>Keeps the kit files under <paramref name="source"/> (a pack folder) for these theme keys. Returns the kit, or null when it has none.</summary>
    public static PackKit? Save(IReadOnlyList<string> keys, string source)
    {
        if (keys.Count == 0 || !Directory.Exists(source)) return null;
        var files = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
            .Where(f => PackKit.IsKitPath(Path.GetRelativePath(source, f))).ToList();
        if (files.Count == 0) return null;
        var dest = Path.Combine(Folder, Safe(keys[0]));
        if (Directory.Exists(dest)) Directory.Delete(dest, true);
        foreach (var f in files)
        {
            var target = Path.Combine(dest, Path.GetRelativePath(source, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target, overwrite: true);
        }
        // Where it came from, so the kit can be brought up to date from the pack later (while the pack is still there).
        File.WriteAllText(Path.Combine(dest, SourceFile), Path.GetFullPath(source));
        var index = Index();
        foreach (var k in keys) index[k] = Path.GetFileName(dest);
        Directory.CreateDirectory(Folder);
        File.WriteAllText(IndexFile, JsonSerializer.Serialize(index));
        return PackKit.Scan(dest);
    }

    const string SourceFile = ".wte-source";

    /// <summary>
    /// Kits kept before Theme Exchange knew every part of a pack (a "Windhwak mods" folder, Tacky Borders or DWMBlurGlass
    /// configs): saved again from their pack when it is still on this PC and has parts the kit lacks. Returns the theme keys
    /// whose kit changed. Only reads local files.
    /// </summary>
    /// <param name="styleFolders">Theme key → its style folder name, to find a pack that was not noted.</param>
    public static List<string> Refresh(IReadOnlyDictionary<string, string> styleFolders, IEnumerable<string> roots)
    {
        var changed = new List<string>();
        foreach (var group in Index().GroupBy(kv => kv.Value, StringComparer.OrdinalIgnoreCase))
        {
            var dest = Path.Combine(Folder, group.Key);
            var noted = Path.Combine(dest, SourceFile);
            var source = File.Exists(noted) ? File.ReadAllText(noted).Trim() : null;
            var have = Directory.Exists(dest)
                ? Directory.EnumerateFiles(dest, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(dest, f))
                    .Where(r => r != SourceFile).ToHashSet(StringComparer.OrdinalIgnoreCase)
                : [];
            // Not noted: of the packs holding its style (a beta and the release, say), the one the kit was saved from,
            // which holds the most of the kit's files at the same places.
            if ((source is null || !Directory.Exists(source)) && have.Count > 0)
                source = group.Select(kv => styleFolders.GetValueOrDefault(kv.Key)).OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase)
                    .SelectMany(f => FindPacksFor(f, roots))
                    // The kit may have been saved from the folder above (its paths then start with the pack's folder).
                    .SelectMany(p => new[] { p, Path.GetDirectoryName(p), Path.GetDirectoryName(Path.GetDirectoryName(p) ?? "") })
                    .OfType<string>().Where(p => roots.Any(r => p.Length > Path.GetFullPath(r).TrimEnd('\\').Length && p.StartsWith(Path.GetFullPath(r), StringComparison.OrdinalIgnoreCase)))
                    .Distinct(StringComparer.OrdinalIgnoreCase)
                    .Select(p => (Pack: p, Same: have.Count(r => File.Exists(Path.Combine(p, r)))))
                    .Where(c => c.Same * 2 >= have.Count).OrderByDescending(c => c.Same).Select(c => c.Pack).FirstOrDefault();
            if (source is null || !Directory.Exists(source)) continue;
            try
            {
                var lacking = Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories)
                    .Select(f => Path.GetRelativePath(source, f)).Where(PackKit.IsKitPath).Any(r => !have.Contains(r));
                if (!lacking) { if (!File.Exists(noted) && Directory.Exists(dest)) File.WriteAllText(noted, source); continue; }
                // Saved under the same folder name: the key it was named for goes first.
                var keys = group.Select(kv => kv.Key).OrderBy(k => Safe(k).Equals(group.Key, StringComparison.OrdinalIgnoreCase) ? 0 : 1).ToList();
                Save(keys, source);
                changed.AddRange(keys);
            }
            catch (Exception) { } // a pack being moved or deleted right now: next time
        }
        return changed;
    }

    /// <summary>The pack folder a theme's kit was saved from, when it was noted and is still there.</summary>
    public static string? SourceOf(string key) =>
        Index().TryGetValue(key, out var name) && File.Exists(Path.Combine(Folder, name, SourceFile))
        && File.ReadAllText(Path.Combine(Folder, name, SourceFile)).Trim() is { } s && Directory.Exists(s) ? s : null;

    public static PackKit? For(string key)
    {
        var index = Index();
        if (!index.TryGetValue(key, out var name)) return null;
        var kit = PackKit.Scan(Path.Combine(Folder, name));
        return kit.IsEmpty ? null : kit;
    }

    public static bool Has(string key) => Index().ContainsKey(key);

    public static void Forget(string key)
    {
        var index = Index();
        if (!index.Remove(key, out var name)) return;
        File.WriteAllText(IndexFile, JsonSerializer.Serialize(index));
        if (!index.ContainsValue(name)) try { Directory.Delete(Path.Combine(Folder, name), true); } catch (Exception) { }
    }

    /// <summary>
    /// For a style installed before kits were kept: the extracted pack in Downloads that holds its style folder (the
    /// folder with its README, or the top folder of the download). Only reads local files.
    /// </summary>
    public static string? FindPackFor(string styleFolder, IEnumerable<string> roots, int depth = 5) =>
        FindPacksFor(styleFolder, roots, depth).FirstOrDefault();

    /// <summary>Every extracted pack under the roots that holds this style folder (a beta and its release, say), as <see cref="FindPackFor"/> picks each.</summary>
    public static IEnumerable<string> FindPacksFor(string styleFolder, IEnumerable<string> roots, int depth = 5)
    {
        foreach (var root in roots.Where(Directory.Exists))
            foreach (var match in ReadmeStore.FindFolders(root, depth).Where(d =>
                         Path.GetFileName(d).Equals(styleFolder, StringComparison.OrdinalIgnoreCase) && SafeAny(d)))
            {
                string? best = null, found = null;
                for (var dir = Path.GetDirectoryName(match); dir is not null && dir.Length > root.Length; dir = Path.GetDirectoryName(dir))
                {
                    best = dir;
                    if (Directory.EnumerateFiles(dir).Any(f => Regex.IsMatch(Path.GetFileName(f), @"read\s*_?-?me", RegexOptions.IgnoreCase))) { found = dir; break; }
                }
                if ((found ?? best) is { } pack) yield return pack;
            }
        static bool SafeAny(string d) { try { return Directory.EnumerateFiles(d, "*.msstyles").Any(); } catch (Exception) { return false; } }
    }
}

/// <summary>A mod in Windhawk's online catalog (mods.windhawk.net).</summary>
public sealed record WindhawkMod(string Id, string Name, string Version, string[] Include, string[] Exclude, string[] Architecture);

/// <summary>One registry setting of a Windhawk mod: a string, or a number (DWORD).</summary>
public sealed record ModSetting(string Value, bool Number);

/// <summary>
/// Windhawk, as far as Theme Exchange uses it: its catalog, installed mods and their settings. Mods are installed the way
/// Windhawk's own app does since 1.7: the maker-compiled mod from mods.windhawk.net, its source kept beside it, its entry and
/// settings in Windhawk's registry key, then Windhawk restarted to load it.
/// </summary>
public static class Windhawk
{
    public const string CatalogUrl = "https://mods.windhawk.net/catalog.json";
    public static string ModFile(string id, string version, string suffix) => $"https://mods.windhawk.net/mods/{id}/{version}{suffix}";

    public static string? Folder
    {
        get
        {
            foreach (var dir in new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86) })
            {
                var d = Path.Combine(dir, "Windhawk");
                if (File.Exists(Path.Combine(d, "windhawk.exe"))) return d;
            }
            return null;
        }
    }

    /// <summary>Windhawk's data folder and registry key, from its windhawk.ini.</summary>
    public static (string AppData, string RegistryKey) Storage()
    {
        string appData = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "Windhawk"), reg = @"SOFTWARE\Windhawk";
        if (Folder is { } f && File.Exists(Path.Combine(f, "windhawk.ini")))
            foreach (var line in File.ReadLines(Path.Combine(f, "windhawk.ini")))
            {
                var m = Regex.Match(line, @"^\s*(AppDataPath|RegistryKey)\s*=\s*(.+?)\s*$");
                if (!m.Success) continue;
                if (m.Groups[1].Value == "AppDataPath") appData = Environment.ExpandEnvironmentVariables(m.Groups[2].Value);
                else reg = Regex.Replace(m.Groups[2].Value, @"^HKLM\\|^HKEY_LOCAL_MACHINE\\", "", RegexOptions.IgnoreCase);
            }
        return (appData, reg);
    }

    /// <summary>Portable Windhawk keeps mods in .ini files, not the registry; Theme Exchange leaves those to Windhawk.</summary>
    public static bool IsPortable =>
        Folder is { } f && File.Exists(Path.Combine(f, "windhawk.ini"))
        && File.ReadLines(Path.Combine(f, "windhawk.ini")).Any(l => Regex.IsMatch(l, @"^\s*Portable\s*=\s*1\s*$"));

    static string ModsKey => Storage().RegistryKey + @"\Engine\Mods";

    /// <summary>The installed version of a mod, or null.</summary>
    public static string? InstalledVersion(string id)
    {
        using var k = Registry.LocalMachine.OpenSubKey($@"{ModsKey}\{id}");
        return k?.GetValue("Version") as string;
    }

    /// <summary>The installed mods and their versions, from Windhawk's registry key.</summary>
    public static Dictionary<string, string> InstalledVersions()
    {
        var map = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        try
        {
            using var mods = Registry.LocalMachine.OpenSubKey(ModsKey);
            if (mods is null) return map;
            foreach (var id in mods.GetSubKeyNames())
            {
                using var k = mods.OpenSubKey(id);
                if (k?.GetValue("Version") is string v && v.Length > 0) map[id] = v;
            }
        }
        catch (Exception) { }
        return map;
    }

    /// <summary>
    /// Mods with a newer version in the catalog. Local mods (the user's own builds, "local@…") and mods the catalog does
    /// not list are left alone.
    /// </summary>
    public static List<(WindhawkMod Mod, string Installed)> Outdated(IReadOnlyDictionary<string, string> installed, IReadOnlyDictionary<string, WindhawkMod> catalog) =>
        installed.Where(i => !i.Key.Contains('@') && catalog.TryGetValue(i.Key, out var m) && m.Id.Equals(i.Key, StringComparison.OrdinalIgnoreCase)
                             && m.Version.Length > 0 && Toolkit.IsNewer(m.Version, i.Value))
            .Select(i => (catalog[i.Key], i.Value)).ToList();

    public static bool IsEnabled(string id)
    {
        using var k = Registry.LocalMachine.OpenSubKey($@"{ModsKey}\{id}");
        return k is not null && k.GetValue("Disabled") is not 1;
    }

    /// <summary>Windhawk's catalog, by mod name (as packs name their files) and by id.</summary>
    public static async Task<Dictionary<string, WindhawkMod>> CatalogAsync(HttpClient http, CancellationToken ct = default)
    {
        using var doc = JsonDocument.Parse(await http.GetStringAsync(CatalogUrl, ct));
        var map = new Dictionary<string, WindhawkMod>(StringComparer.OrdinalIgnoreCase);
        foreach (var mod in doc.RootElement.GetProperty("mods").EnumerateObject())
        {
            if (!mod.Value.TryGetProperty("metadata", out var md)) continue;
            string[] List(string name) => md.TryGetProperty(name, out var a) && a.ValueKind == JsonValueKind.Array
                ? a.EnumerateArray().Select(x => x.GetString() ?? "").Where(s => s.Length > 0).ToArray() : [];
            var m = new WindhawkMod(mod.Name, md.TryGetProperty("name", out var n) ? n.GetString() ?? mod.Name : mod.Name,
                md.TryGetProperty("version", out var v) ? v.GetString() ?? "" : "", List("include"), List("exclude"), List("architecture"));
            map[m.Id] = m;
            map.TryAdd(m.Name, m);
        }
        return map;
    }

    /// <summary>
    /// Flattens settings YAML (what Windhawk's Settings › Advanced shows, and what theme packs ship) into Windhawk's registry
    /// names: "theme", "controlStyles[0].target", "controlStyles[0].styles[1]".
    /// </summary>
    public static Dictionary<string, string> Flatten(string yaml)
    {
        var result = new Dictionary<string, string>(StringComparer.Ordinal);
        var stream = new YamlStream();
        // Packs also ship what Windhawk's Advanced box shows, JSON with flat keys ("controlStyles[0].target": "…"), often under
        // a "; Copyright …" or "// …" line; JSON is YAML, the comment lines are not.
        yaml = Regex.Replace(yaml, @"^﻿?\s*(;|//).*$", "", RegexOptions.Multiline);
        stream.Load(new StringReader(yaml));
        if (stream.Documents.Count == 0) return result;
        void Walk(YamlNode node, string path)
        {
            switch (node)
            {
                case YamlMappingNode map:
                    foreach (var (k, v) in map.Children)
                    {
                        var key = ((YamlScalarNode)k).Value ?? "";
                        if (key.StartsWith('$')) continue; // $name, $description: labels, not settings
                        Walk(v, path.Length == 0 ? key : $"{path}.{key}");
                    }
                    break;
                case YamlSequenceNode seq:
                    for (int i = 0; i < seq.Children.Count; i++) Walk(seq.Children[i], $"{path}[{i}]");
                    break;
                case YamlScalarNode s:
                    result[path] = s.Value ?? "";
                    break;
            }
        }
        Walk(stream.Documents[0].RootNode, "");
        return result;
    }

    /// <summary>A mod's default settings, from the settings block of its source, flattened; numbers marked.</summary>
    public static Dictionary<string, ModSetting> Defaults(string source)
    {
        var block = Regex.Match(source, @"//\s*==WindhawkModSettings==\s*/\*(.*?)\*/", RegexOptions.Singleline);
        var result = new Dictionary<string, ModSetting>(StringComparer.Ordinal);
        if (!block.Success) return result;
        var stream = new YamlStream();
        try { stream.Load(new StringReader(block.Groups[1].Value)); } catch (Exception) { return result; }
        if (stream.Documents.Count == 0) return result;
        if (stream.Documents[0].RootNode is not YamlSequenceNode root) return result;

        // Windhawk's own reading (windhawk-core settings/transform.rs and flatten.rs): the block is a list of items, each a
        // one-key map plus $annotations. A value that is a list is, by its first element: numbers or strings → "key[i]";
        // lists → a list of objects, "key[i].field"; one-key maps → ONE object, "key.field" (no index).
        void Items(YamlSequenceNode items, string prefix)
        {
            foreach (var item in items.Children.OfType<YamlMappingNode>())
            {
                var entries = item.Children.Select(kv => (Key: (kv.Key as YamlScalarNode)?.Value ?? "", kv.Value)).ToList();
                var setting = entries.FirstOrDefault(e => !e.Key.StartsWith('$') && e.Key.Length > 0);
                if (setting.Key is null) continue;
                // $float: true keeps the number as text (Wh_GetStringSetting).
                var isFloat = entries.Any(e => e.Key == "$float" && e.Value is YamlScalarNode { Value: var f } && IsTrue(f));
                Value(setting.Value, prefix.Length == 0 ? setting.Key : $"{prefix}.{setting.Key}", isFloat);
            }
        }
        void Value(YamlNode node, string key, bool isFloat)
        {
            switch (node)
            {
                case YamlScalarNode s:
                    result[key] = Scalar(s, isFloat);
                    break;
                case YamlSequenceNode seq when seq.Children.Count == 0:
                    break;
                case YamlSequenceNode seq when seq.Children[0] is YamlScalarNode:
                    for (int i = 0; i < seq.Children.Count; i++)
                        if (seq.Children[i] is YamlScalarNode s) result[$"{key}[{i}]"] = Scalar(s, isFloat);
                    break;
                case YamlSequenceNode seq when seq.Children[0] is YamlSequenceNode:
                    for (int i = 0; i < seq.Children.Count; i++)
                        if (seq.Children[i] is YamlSequenceNode obj) Items(obj, $"{key}[{i}]");
                    break;
                case YamlSequenceNode seq:
                    Items(seq, key); // an object: its fields under "key."
                    break;
            }
        }
        Items(root, "");
        return result;
    }

    static ModSetting Scalar(YamlScalarNode s, bool isFloat)
    {
        var value = s.Value ?? "";
        var plain = s.Style is YamlDotNet.Core.ScalarStyle.Plain;
        if (isFloat) return new(value, false);
        if (plain && IsBool(value)) return new(IsTrue(value) ? "1" : "0", true);
        if (plain && ParseInt(value) is { } n) return new(n.ToString(System.Globalization.CultureInfo.InvariantCulture), true);
        return new(value, false);
    }

    /// <summary>YAML 1.2 booleans, as Windhawk reads them: true/True/TRUE, false/False/FALSE.</summary>
    static bool IsBool(string v) => v is "true" or "True" or "TRUE" or "false" or "False" or "FALSE";
    static bool IsTrue(string? v) => v is "true" or "True" or "TRUE";

    /// <summary>A YAML integer Windhawk stores as a DWORD: decimal, 0x hex or 0o octal, within 32 bits. Else null.</summary>
    public static int? ParseInt(string v)
    {
        v = v.Trim();
        long n;
        try
        {
            if (Regex.IsMatch(v, @"^[-+]?\d+$")) { if (!long.TryParse(v, System.Globalization.NumberStyles.AllowLeadingSign, System.Globalization.CultureInfo.InvariantCulture, out n)) return null; }
            else if (Regex.IsMatch(v, @"^0x[0-9a-fA-F]+$")) n = Convert.ToInt64(v[2..], 16);
            else if (Regex.IsMatch(v, @"^0o[0-7]+$")) n = Convert.ToInt64(v[2..], 8);
            else return null;
        }
        catch (OverflowException) { return null; }
        return n is >= int.MinValue and <= int.MaxValue ? (int)n : null;
    }

    static string Shape(string path) => Regex.Replace(path, @"\[\d+\]", "[0]");

    /// <summary>
    /// The settings to write for a mod: its defaults, with every top-level setting the pack gives replaced by the pack's
    /// (lists replaced whole). Types follow the defaults: a number stays a number.
    /// </summary>
    public static Dictionary<string, ModSetting> Merge(Dictionary<string, ModSetting> defaults, Dictionary<string, string> pack)
    {
        static string Top(string path) => Regex.Match(path, @"^[^.\[]+").Value;
        // A list is replaced whole ("controlStyles[…]"); an object field by field ("perCorner.topLeft" keeps "perCorner.topRight").
        static string Root(string path) => path.IndexOf('[') is var i and >= 0 ? path[..i] : path;
        // A setting the mod does not have is left out: Windhawk's own editor refuses it, and the mod would never read it.
        var known = defaults.Keys.Select(Top).ToHashSet(StringComparer.Ordinal);
        if (known.Count > 0) pack = pack.Where(p => known.Contains(Top(p.Key))).ToDictionary(p => p.Key, p => p.Value, StringComparer.Ordinal);
        var roots = pack.Keys.Select(Root).ToHashSet(StringComparer.Ordinal);
        var result = defaults.Where(d => !roots.Contains(Root(d.Key))).ToDictionary(d => d.Key, d => d.Value, StringComparer.Ordinal);
        var numeric = defaults.Where(d => d.Value.Number).Select(d => Shape(d.Key)).ToHashSet(StringComparer.Ordinal);
        foreach (var (k, v) in pack)
        {
            // Types follow the mod's: a number or a yes/no is a DWORD (yes/no as 1/0), anything else text.
            if (numeric.Contains(Shape(k)) && (IsBool(v) ? (IsTrue(v) ? 1 : 0) : ParseInt(v)) is { } n)
                result[k] = new(n.ToString(System.Globalization.CultureInfo.InvariantCulture), true);
            else result[k] = new(v, false);
        }
        return result;
    }
}

// ---- The administrator step: one prompt for everything that lives in Program Files, ProgramData or HKLM ----

/// <summary>A Windhawk mod to install (or update) and set.</summary>
public sealed class ModStep
{
    public required string Id { get; set; }
    public required string Version { get; set; }
    /// <summary>Downloaded files to install: "64" / "32" / "arm64" → the .dll, and the source.</summary>
    public Dictionary<string, string> Dlls { get; set; } = [];
    public string? Source { get; set; }
    public string Include { get; set; } = "";
    public string Exclude { get; set; } = "";
    public string Architecture { get; set; } = "";
    /// <summary>Null: keep the mod's settings as they are.</summary>
    public Dictionary<string, ModSetting>? Settings { get; set; }
    /// <summary>An update to a newer version: the mod stays on or off as it is.</summary>
    public bool KeepState { get; set; }
}

/// <summary>What a mod was before the step, for "Restore Windows default".</summary>
public sealed class ModBefore
{
    public required string Id { get; set; }
    public bool WasInstalled { get; set; }
    public bool WasDisabled { get; set; }
    public Dictionary<string, ModSetting>? Settings { get; set; }
    /// <summary>The user's own configuration of the mod (Windhawk's per-user scope), when there was one.</summary>
    public bool? UserWasDisabled { get; set; }
    public Dictionary<string, ModSetting>? UserSettings { get; set; }
}

/// <summary>The work for the elevated copy of the app ("--apply-kit plan.json"), and what it found before changing anything.</summary>
public sealed class KitPlan
{
    public List<ModStep> Mods { get; set; } = [];
    /// <summary>Files or folders to copy: source → destination (inside Program Files only).</summary>
    public Dictionary<string, string> Copies { get; set; } = [];
    public bool RestartWindhawk { get; set; }
    /// <summary>DWMBlurGlass' config.ini was replaced: its effects read it again.</summary>
    public bool RefreshBlur { get; set; }
    /// <summary>Mods the previous theme's pack turned on that this one does not use: turned off in the same step.</summary>
    public List<string> TurnOff { get; set; } = [];
    /// <summary>The signed-in user's SID, for Windhawk's per-user mod configurations (the elevated copy may run as another account).</summary>
    public string? UserSid { get; set; } = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;

    // Filled in by the elevated step.
    public List<ModBefore> Before { get; set; } = [];
    public List<string> Copied { get; set; } = [];
    public List<string> Problems { get; set; } = [];

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    public static KitPlan Load(string path) => JsonSerializer.Deserialize<KitPlan>(File.ReadAllText(path), Json)!;
}

/// <summary>The undo of earlier kit steps, for the elevated copy ("--restore-kit plan.json").</summary>
public sealed class KitUndo
{
    public List<ModBefore> Mods { get; set; } = [];
    public string? UserSid { get; set; } = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
    public List<string> Delete { get; set; } = [];
    public List<string> Problems { get; set; } = [];
    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    public static KitUndo Load(string path) => JsonSerializer.Deserialize<KitUndo>(File.ReadAllText(path), Json)!;
}

public static class KitSteps
{
    static readonly string[] Allowed =
    [
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles),
        Environment.GetFolderPath(Environment.SpecialFolder.ProgramFilesX86),
    ];

    const string Backup = ".before-theme-exchange";

    static bool InProgramFiles(string path) =>
        Allowed.Any(a => a.Length > 0 && Path.GetFullPath(path).StartsWith(a + "\\", StringComparison.OrdinalIgnoreCase));

    /// <summary>Runs in the elevated copy. Records what was there before, then installs, copies and sets.</summary>
    public static void Apply(KitPlan plan)
    {
        var (appData, regKey) = Windhawk.Storage();
        var modsKey = regKey + @"\Engine\Mods";
        var installed = new List<(string Id, string Version)>();
        var off = plan.TurnOff.Where(id => !plan.Mods.Any(m => m.Id == id)).ToDictionary(id => id, _ => false);
        if (off.Count > 0) plan.Problems.AddRange(Switch(off, plan.UserSid, appData, regKey));
        foreach (var step in plan.Mods)
        {
            try
            {
                var modKey = $@"{modsKey}\{step.Id}";
                // Windhawk's per-user configuration (Users\<SID>, marked by its Disabled value) is what Windhawk uses for
                // this user when it is there, so it is set too, or the theme's settings would not show.
                var userKey = plan.UserSid is { } sid ? $@"{modKey}\Users\{sid}" : null;
                using var user = userKey is null ? null : Registry.LocalMachine.OpenSubKey(userKey);
                var hasUser = user?.GetValue("Disabled") is not null;
                using var existing = Registry.LocalMachine.OpenSubKey(modKey);
                plan.Before.Add(new ModBefore
                {
                    Id = step.Id, WasInstalled = existing is not null, WasDisabled = existing?.GetValue("Disabled") is 1,
                    Settings = existing is null ? null : ReadSettings($@"{modKey}\Settings"),
                    UserWasDisabled = hasUser ? user!.GetValue("Disabled") is 1 : null,
                    UserSettings = hasUser ? ReadSettings($@"{userKey}\Settings") : null,
                });
                using var key = Registry.LocalMachine.CreateSubKey(modKey);
                if (step.Dlls.Count > 0)
                {
                    // Named like Windhawk names them: <id>_<version>_<6 random digits>.dll, one name in every architecture folder.
                    var name = $"{step.Id}_{step.Version}_{Random.Shared.Next(100000, 999999)}.dll";
                    foreach (var (arch, dll) in step.Dlls)
                    {
                        var dir = Path.Combine(appData, "Engine", "Mods", arch);
                        Directory.CreateDirectory(dir);
                        File.Copy(dll, Path.Combine(dir, name), overwrite: true);
                    }
                    if (step.Source is { } src)
                    {
                        Directory.CreateDirectory(Path.Combine(appData, "ModsSource"));
                        File.Copy(src, Path.Combine(appData, "ModsSource", step.Id + ".wh.cpp"), overwrite: true);
                    }
                    key.SetValue("LibraryFileName", name);
                    key.SetValue("Version", step.Version);
                    key.SetValue("Include", step.Include);
                    key.SetValue("Exclude", step.Exclude);
                    key.SetValue("Architecture", step.Architecture);
                    installed.Add((step.Id, step.Version));
                    SweepOldDlls(appData, step.Id, name);
                }
                if (step.Settings is { } settings)
                {
                    WriteSettings($@"{modKey}\Settings", settings);
                    if (hasUser) WriteSettings($@"{userKey}\Settings", settings);
                }
                if (step.KeepState) continue;
                key.SetValue("Disabled", 0, RegistryValueKind.DWord);
                key.SetValue("SettingsChangeTime", (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), RegistryValueKind.DWord);
                if (hasUser)
                {
                    using var u = Registry.LocalMachine.CreateSubKey(userKey!);
                    u.SetValue("Disabled", 0, RegistryValueKind.DWord);
                    u.SetValue("SettingsChangeTime", (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), RegistryValueKind.DWord);
                }
            }
            catch (Exception ex) { plan.Problems.Add($"{step.Id}: {ex.Message}"); }
        }
        // Windhawk's user profile mirrors each mod's version and on/off state; it is kept in step, as Windhawk does.
        UpdateProfile(appData, plan.Mods.Where(s => !s.KeepState && !plan.Problems.Any(p => p.StartsWith(s.Id + ":"))).Select(s => s.Id), installed);
        foreach (var (from, to) in plan.Copies)
        {
            try
            {
                if (!InProgramFiles(to)) { plan.Problems.Add($"Skipped {to}: only Program Files is written to."); continue; }
                if (Directory.Exists(from)) CopyFolder(from, to, plan.Copied);
                else
                {
                    Directory.CreateDirectory(Path.GetDirectoryName(to)!);
                    if (!File.Exists(to)) plan.Copied.Add(to);
                    // A tool's own settings file (config.ini): the one there before is kept beside it, once, and comes back on undo.
                    else if (Path.GetExtension(to).Equals(".ini", StringComparison.OrdinalIgnoreCase))
                    {
                        if (!File.Exists(to + Backup)) File.Copy(to, to + Backup);
                        if (!plan.Copied.Contains(to, StringComparer.OrdinalIgnoreCase)) plan.Copied.Add(to);
                    }
                    File.Copy(from, to, overwrite: true);
                }
            }
            catch (Exception ex) { plan.Problems.Add($"{Path.GetFileName(to)}: {ex.Message}"); }
        }
        if (plan.RefreshBlur) try { SystemTools.RefreshDwmBlurGlass(); } catch (Exception ex) { plan.Problems.Add($"DWMBlurGlass: {ex.Message}"); }
        if (plan.RestartWindhawk || off.Count > 0) RestartWindhawk();
    }

    /// <summary>Runs in the elevated copy: mods back as they were (or removed, if Theme Exchange installed them), files deleted.</summary>
    public static void Undo(KitUndo undo)
    {
        var (appData, regKey) = Windhawk.Storage();
        var modsKey = regKey + @"\Engine\Mods";
        foreach (var m in undo.Mods)
        {
            try
            {
                if (!m.WasInstalled)
                {
                    Registry.LocalMachine.DeleteSubKeyTree($@"{modsKey}\{m.Id}", throwOnMissingSubKey: false);
                    SweepOldDlls(appData, m.Id, keep: null);
                    try { File.Delete(Path.Combine(appData, "ModsSource", m.Id + ".wh.cpp")); } catch (Exception) { }
                    continue;
                }
                using var key = Registry.LocalMachine.CreateSubKey($@"{modsKey}\{m.Id}");
                if (m.Settings is { } s) WriteSettings($@"{modsKey}\{m.Id}\Settings", s);
                key.SetValue("Disabled", m.WasDisabled ? 1 : 0, RegistryValueKind.DWord);
                key.SetValue("SettingsChangeTime", (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), RegistryValueKind.DWord);
                if (m.UserWasDisabled is { } userDisabled && undo.UserSid is { } sid)
                {
                    var userKey = $@"{modsKey}\{m.Id}\Users\{sid}";
                    using var u = Registry.LocalMachine.CreateSubKey(userKey);
                    if (m.UserSettings is { } us) WriteSettings($@"{userKey}\Settings", us);
                    u.SetValue("Disabled", userDisabled ? 1 : 0, RegistryValueKind.DWord);
                    u.SetValue("SettingsChangeTime", (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds(), RegistryValueKind.DWord);
                }
            }
            catch (Exception ex) { undo.Problems.Add($"{m.Id}: {ex.Message}"); }
        }
        UndoProfile(appData, undo.Mods);
        foreach (var path in undo.Delete.Where(InProgramFiles))
            try
            {
                // A settings file that was there before: put back. Else the copy is deleted.
                if (File.Exists(path + Backup)) File.Move(path + Backup, path, overwrite: true);
                else if (File.Exists(path)) File.Delete(path);
            }
            catch (Exception ex) { undo.Problems.Add($"{Path.GetFileName(path)}: {ex.Message}"); }
        if (undo.Delete.Any(p => p.Contains("DWMBlurGlass", StringComparison.OrdinalIgnoreCase))) try { SystemTools.RefreshDwmBlurGlass(); } catch (Exception) { }
        // Folders the copies made, now empty.
        foreach (var dir in undo.Delete.Select(Path.GetDirectoryName).OfType<string>().Distinct().OrderByDescending(d => d.Length))
            try { if (InProgramFiles(dir) && Directory.Exists(dir) && !Directory.EnumerateFileSystemEntries(dir).Any()) Directory.Delete(dir); } catch (Exception) { }
        if (undo.Mods.Count > 0) RestartWindhawk();
    }

    /// <summary>Removes a mod's other builds from Windhawk's engine folders, as Windhawk does after an install. A build still loaded stays.</summary>
    static void SweepOldDlls(string appData, string id, string? keep)
    {
        var mods = Path.Combine(appData, "Engine", "Mods");
        if (!Directory.Exists(mods)) return;
        var pattern = new Regex($@"^{Regex.Escape(id)}_[^_]+_\d+\.dll$", RegexOptions.IgnoreCase);
        foreach (var dir in Directory.EnumerateDirectories(mods))
            foreach (var f in Directory.EnumerateFiles(dir, id + "_*.dll"))
                if (pattern.IsMatch(Path.GetFileName(f)) && !Path.GetFileName(f).Equals(keep, StringComparison.OrdinalIgnoreCase))
                    try { File.Delete(f); } catch (Exception) { }
    }

    /// <summary>
    /// Runs in the elevated copy: turns Windhawk mods on or off, as Windhawk's own switch does (Disabled in the mod's key and
    /// in this user's configuration when there is one, the change time, and "disabled" in its profile), then restarts it.
    /// </summary>
    public static List<string> SetModsEnabled(Dictionary<string, bool> switches, string? userSid)
    {
        var (appData, regKey) = Windhawk.Storage();
        var problems = Switch(switches, userSid, appData, regKey);
        RestartWindhawk();
        return problems;
    }

    static List<string> Switch(Dictionary<string, bool> switches, string? userSid, string appData, string regKey)
    {
        var problems = new List<string>();
        var now = (int)DateTimeOffset.UtcNow.ToUnixTimeSeconds();
        foreach (var (id, on) in switches)
        {
            try
            {
                if (id.IndexOfAny(['\\', '/']) >= 0) continue;
                var modKey = $@"{regKey}\Engine\Mods\{id}";
                using var key = Registry.LocalMachine.OpenSubKey(modKey, writable: true);
                if (key is null) { problems.Add($"{id}: not installed."); continue; }
                key.SetValue("Disabled", on ? 0 : 1, RegistryValueKind.DWord);
                key.SetValue("SettingsChangeTime", now, RegistryValueKind.DWord);
                using var user = userSid is null ? null : Registry.LocalMachine.OpenSubKey($@"{modKey}\Users\{userSid}", writable: true);
                if (user?.GetValue("Disabled") is not null)
                {
                    user.SetValue("Disabled", on ? 0 : 1, RegistryValueKind.DWord);
                    user.SetValue("SettingsChangeTime", now, RegistryValueKind.DWord);
                }
            }
            catch (Exception ex) { problems.Add($"{id}: {ex.Message}"); }
        }
        EditProfile(appData, mods =>
        {
            foreach (var (id, on) in switches)
                if (on) { if (mods[id] is JsonObject e) e.Remove("disabled"); }
                else Entry(mods, id)["disabled"] = true;
        });
        return problems;
    }

    static string ProfilePath(string appData) => Path.Combine(appData, "userprofile.json");

    /// <summary>
    /// Windhawk's userprofile.json, the way its core edits it (services/profile.rs): an installed build sets "version" and drops
    /// "latestVersion"; a mod turned on loses "disabled". Everything else in the file is kept as it was, in its order.
    /// </summary>
    static void UpdateProfile(string appData, IEnumerable<string> enabled, List<(string Id, string Version)> installed) =>
        EditProfile(appData, mods =>
        {
            foreach (var (id, version) in installed)
            {
                var entry = Entry(mods, id);
                entry["version"] = version;
                entry.Remove("latestVersion");
            }
            foreach (var id in enabled) if (mods[id] is JsonObject e) e.Remove("disabled");
        });

    static void UndoProfile(string appData, List<ModBefore> before) =>
        EditProfile(appData, mods =>
        {
            foreach (var m in before)
                if (!m.WasInstalled) mods.Remove(m.Id);
                else if (m.WasDisabled) Entry(mods, m.Id)["disabled"] = true;
        });

    static JsonObject Entry(JsonObject mods, string id)
    {
        if (mods[id] is JsonObject e) return e;
        var fresh = new JsonObject();
        mods[id] = fresh;
        return fresh;
    }

    static void EditProfile(string appData, Action<JsonObject> edit)
    {
        var path = ProfilePath(appData);
        try
        {
            var root = File.Exists(path) ? JsonNode.Parse(File.ReadAllText(path)) as JsonObject ?? new JsonObject() : new JsonObject();
            if (root["mods"] is not JsonObject mods) root["mods"] = mods = new JsonObject();
            edit(mods);
            // JSON.stringify(profile, null, 2), which is how Windhawk writes it; replaced in one step.
            using var ms = new MemoryStream();
            using (var w = new Utf8JsonWriter(ms, new JsonWriterOptions { Indented = true, NewLine = "\n", Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }))
                root.WriteTo(w);
            var temp = path + ".wte-tmp";
            File.WriteAllBytes(temp, ms.ToArray());
            File.Move(temp, path, overwrite: true);
        }
        catch (Exception) { } // Windhawk brings its profile in line with the registry by itself when it lists mods
    }

    static void CopyFolder(string from, string to, List<string> copied)
    {
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, f));
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            if (!File.Exists(target)) copied.Add(target);
            File.Copy(f, target, overwrite: true);
        }
    }

    static Dictionary<string, ModSetting> ReadSettings(string key)
    {
        var result = new Dictionary<string, ModSetting>(StringComparer.Ordinal);
        using var k = Registry.LocalMachine.OpenSubKey(key);
        if (k is null) return result;
        foreach (var name in k.GetValueNames())
            result[name] = k.GetValueKind(name) == RegistryValueKind.DWord
                ? new(Convert.ToString(k.GetValue(name)) ?? "0", true)
                : new(k.GetValue(name) as string ?? "", false);
        return result;
    }

    static void WriteSettings(string key, Dictionary<string, ModSetting> settings)
    {
        Registry.LocalMachine.DeleteSubKeyTree(key, throwOnMissingSubKey: false);
        using var k = Registry.LocalMachine.CreateSubKey(key);
        foreach (var (name, s) in settings)
            if (s.Number && int.TryParse(s.Value, out var n)) k.SetValue(name, n, RegistryValueKind.DWord);
            else k.SetValue(name, s.Value, RegistryValueKind.String);
    }

    /// <summary>Restarts Windhawk in its tray, so it loads new mods and settings. No window.</summary>
    public static void RestartWindhawk()
    {
        if (Windhawk.Folder is not { } folder) return;
        try
        {
            using var p = Process.Start(new ProcessStartInfo(Path.Combine(folder, "windhawk.exe"), "-restart -tray-only") { UseShellExecute = false, CreateNoWindow = true });
            p?.WaitForExit(20000);
        }
        catch (Exception) { }
    }
}

/// <summary>StartAllBack's style settings (HKCU\Software\StartIsBack).</summary>
public static class StartAllBack
{
    public const string Key = @"Software\StartIsBack";

    public static string? Folder =>
        new[] { Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData) + @"\Programs" }
            .Select(d => Path.Combine(d, "StartAllBack")).FirstOrDefault(d => File.Exists(Path.Combine(d, "StartAllBackCfg.exe")));

    /// <summary>Sets a value, noting the old one in the record first (so it can be put back).</summary>
    public static void Set(string name, string value, InstallRecord? record)
    {
        using var k = Registry.CurrentUser.CreateSubKey(Key);
        record?.AddRegValue(@"HKCU\" + Key, name, k.GetValue(name) as string);
        k.SetValue(name, value, RegistryValueKind.String);
        if (name == "OrbBitmap") ForgetOrbSize();
    }

    /// <summary>
    /// StartAllBack keeps the Start button's size per screen scale (Cache\OrbWidth.96, OrbHeight.96…) and reuses it: a new
    /// button picture is drawn at the old one's size unless these are cleared, as its own settings do when the picture changes.
    /// </summary>
    public static void ForgetOrbSize()
    {
        try
        {
            using var cache = Registry.CurrentUser.OpenSubKey(Key + @"\Cache", writable: true);
            if (cache is null) return;
            foreach (var n in cache.GetValueNames())
                if (n.StartsWith("OrbWidth.", StringComparison.OrdinalIgnoreCase) || n.StartsWith("OrbHeight.", StringComparison.OrdinalIgnoreCase))
                    cache.DeleteValue(n, false);
        }
        catch (Exception) { }
    }

    /// <summary>
    /// After a theme without a StartAllBack style is applied: if the taskbar and Start menu still use a style (or Start button)
    /// that came with another theme's pack, StartAllBack goes back to its own look, which follows Windows' light or dark
    /// mode, so the taskbar no longer belongs to the old theme. Styles the user picked from elsewhere are left alone.
    /// True when something changed (Explorer must restart for it to show).
    /// </summary>
    public static bool ClearPackStyle(string kitsFolder, InstallRecord? record)
    {
        if (!Directory.Exists(kitsFolder)) return false;
        var fromPacks = Directory.EnumerateFiles(kitsFolder, "*", SearchOption.AllDirectories)
            .Where(f => Regex.IsMatch(f, @"\\(start[\s_\-]*all[\s_\-]*back|sab)[^\\]*\\", RegexOptions.IgnoreCase))
            .Select(Path.GetFileName).ToHashSet(StringComparer.OrdinalIgnoreCase);
        using var k = Registry.CurrentUser.OpenSubKey(Key, writable: true);
        if (k is null) return false;
        var changed = false;
        foreach (var name in new[] { "TaskbarStyle", "AlterStyle", "OrbBitmap" })
            if (k.GetValue(name) is string v && v.Length > 0 && fromPacks.Contains(Path.GetFileName(v)))
            {
                record?.AddRegValue(@"HKCU\" + Key, name, v);
                k.DeleteValue(name, false);
                changed = true;
            }
        if (changed) ForgetOrbSize();
        return changed;
    }
}

/// <summary>Restarts Explorer (taskbar and desktop), so StartAllBack picks up a new style. No window opens.</summary>
public static class Shell
{
    public static async Task RestartExplorerAsync()
    {
        foreach (var p in Process.GetProcessesByName("explorer"))
            try { p.Kill(); } catch (Exception) { }
        await Task.Delay(2500);
        // Windows starts it again by itself; if it did not, start the shell.
        if (Process.GetProcessesByName("explorer").Length == 0)
            try { Process.Start(new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "explorer.exe")) { UseShellExecute = true }); }
            catch (Exception) { }
    }
}
