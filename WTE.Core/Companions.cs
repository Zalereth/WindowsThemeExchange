using System.Text.RegularExpressions;

namespace WTE.Core;

/// <summary>How a companion tool is installed.</summary>
public enum InstallWay
{
    /// <summary>Windows' package manager, from the maker's own installer (checked against its published hash).</summary>
    Winget,
    /// <summary>The installer in the maker's latest GitHub release.</summary>
    GitHubRelease,
    /// <summary>A portable app in the maker's latest GitHub release (.zip): unpacked for this user, with a Start menu shortcut.</summary>
    GitHubPortable,
    /// <summary>Only from its page, by hand (it replaces parts of the shell, or has no installer).</summary>
    PageOnly,
    /// <summary>A portable app in .zip files on its maker's site (Asset: the links, applied in order); versions from its GitHub releases.</summary>
    WebPortable,
    /// <summary>
    /// A .zip in the maker's latest GitHub release that hooks into Windows itself: unpacked into Program Files and registered
    /// the way its own installer does (<see cref="SystemTools"/>), in one administrator step.
    /// </summary>
    GitHubSystem,
}

/// <summary>
/// A program theme makers pair their styles with, for the parts a visual style cannot reach on Windows 11 (taskbar,
/// Start, title bar backdrops, docks). Theme Exchange installs it when a theme's instructions ask for it and the user agrees.
/// </summary>
/// <param name="Aliases">Names it goes by in theme instructions, lower case letters and digits only.</param>
/// <param name="Package">The winget id, or the GitHub "owner/repo".</param>
/// <param name="Asset">For GitHub releases: which file is the installer for this PC.</param>
public sealed record Companion(
    string Id, string Name, string What, string Author, string Page, InstallWay Way, string? Package, string? Asset,
    bool Paid, IReadOnlyList<string> Aliases, string? Note = null, string? License = null)
{
    /// <summary>Unpacked into the user's programs folder (no installer).</summary>
    public bool IsPortable => Way is InstallWay.GitHubPortable or InstallWay.WebPortable;

    /// <summary>Unpacked from a .zip by the app (portable, or into Program Files): its folder, version file and program are the app's to find.</summary>
    public bool IsUnpacked => IsPortable || Way == InstallWay.GitHubSystem;

    /// <summary>
    /// Only installed when the user ticks it: never picked for them, never set up automatically, and a theme isn't
    /// "missing" anything without it. xoblite replaces the desktop's right-click menu and runs a second shell on top of Explorer; Nilesoft Shell replaces Explorer's.
    /// </summary>
    /// DWMBlurGlass and ExplorerBlurMica load their effects into Windows' window manager and File Explorer.
    public bool IsOptional => Id is "xoblite" or "nilesoftshell" or "dwmblurglass" or "explorerblurmica";

    /// <summary>For apps Windows installs as a package (MSIX): the start of its package name. It has no uninstall entry or exe of its own to start.</summary>
    public string? Msix { get; init; }

    public string HowText => Way switch
    {
        InstallWay.Winget => "Installs with Windows' package manager, from its maker's own installer",
        InstallWay.GitHubRelease => $"Installs from its latest release on GitHub ({Package})",
        InstallWay.GitHubPortable => $"Unpacked for you from its latest release on GitHub ({Package}), with a Start menu shortcut",
        InstallWay.WebPortable => "Unpacked for you from its maker's site, with a Start menu shortcut",
        InstallWay.GitHubSystem => $"Unpacked into Program Files from its latest release on GitHub ({Package}) and set up as its own installer does; Windows asks for permission",
        _ => "Install it from its page",
    };
}

/// <summary>A font a theme uses, and where it is published.</summary>
/// <param name="Source">A .ttf/.otf link, or a GitHub "owner/repo" whose latest release holds a .zip of the fonts.</param>
/// <param name="Files">Which files of a .zip are this font.</param>
public sealed record FontSource(string Name, string Author, string Page, string License, string Source, string? Files = null)
{
    public bool FromRelease => !Source.StartsWith("https://", StringComparison.OrdinalIgnoreCase);
    /// <summary>A direct link to a .zip of the fonts (Nerd Fonts' release files).</summary>
    public bool IsZip => !FromRelease && Source.EndsWith(".zip", StringComparison.OrdinalIgnoreCase);
}

public static class Companions
{
    public static readonly IReadOnlyList<Companion> All =
    [
        new("startallback", "StartAllBack", "Classic taskbar, Start menu and Explorer, styled to match the theme",
            "Tihiy (StartIsBack)", "https://www.startallback.com", InstallWay.Winget, "StartIsBack.StartAllBack", null,
            Paid: true, ["startallback"], "Paid, with a free trial", "Commercial"),
        new("explorerpatcher", "ExplorerPatcher", "Windows 10 style taskbar and Start menu, free",
            "valinet", "https://github.com/valinet/ExplorerPatcher", InstallWay.Winget, "valinet.ExplorerPatcher", null,
            Paid: false, ["explorerpatcher"], License: "GPL-2.0"),
        new("windhawk", "Windhawk", "Mods for the taskbar, Start menu and Explorer that styles cannot reach",
            "Michael Maltsev (m417z)", "https://windhawk.net", InstallWay.Winget, "RamenSoftware.Windhawk", null,
            Paid: false, ["windhawk"], License: "GPL-3.0"),
        new("micaforeveryone", "Mica For Everyone", "Mica and acrylic title bar backdrops for every app",
            "The MicaForEveryone contributors", "https://github.com/MicaForEveryone/MicaForEveryone", InstallWay.Winget,
            "MicaForEveryone.MicaForEveryone", null, Paid: false, ["micaforeveryone"], License: "MIT"),
        new("rainmeter", "Rainmeter", "Desktop widgets (skins) that many themes ship with",
            "Rainmeter team", "https://www.rainmeter.net", InstallWay.Winget, "Rainmeter.Rainmeter", null,
            Paid: false, ["rainmeter"], License: "GPL-2.0"),
        new("winmacdock", "WinMac Dock", "A native-looking dock for Windows 11",
            "Asteski", "https://github.com/Asteski/WinMac-Dock", InstallWay.GitHubRelease, "Asteski/WinMac-Dock", @"-x64-Setup\.exe$",
            Paid: false, ["winmacdock", "wiinmacdock", "winmac"], License: "GPL-3.0"),
        new("tackyborders", "Tacky Borders", "Colored, rounded or square window borders",
            "luke-you", "https://github.com/luke-you/tacky-borders", InstallWay.GitHubPortable, "luke-you/tacky-borders", @"\.zip$",
            Paid: false, ["tackyborders"], License: "MIT"),
        new("winaerotweaker", "Winaero Tweaker", "Tweaks Windows settings that have no switch, such as sidebar icons",
            "Sergey Tkachenko (Winaero)", "https://winaero.com/winaero-tweaker/", InstallWay.Winget, "winaero.tweaker", null,
            Paid: false, ["winaerotweaker"], License: "Freeware"),
        new("xoblite", "xoblite", "An extended shell on top of Explorer: the custom right-click menu some themes use",
            "Karl Henrik Henriksson (qwilk)", "https://xoblite.net/shell/", InstallWay.WebPortable, "xoblite/xoblite-shell",
            "https://xoblite.net/files/xoblite_bb5_rc4.zip https://xoblite.net/files/xoblite_update_20250422.zip",
            Paid: false, ["xoblite"], License: "GPL-2.0"),
        new("lively", "Lively Wallpaper", "Animated, video and web wallpapers that pause while you play or work",
            "rocksdanister", "https://github.com/rocksdanister/lively", InstallWay.Winget, "rocksdanister.LivelyWallpaper", null,
            Paid: false, ["livelywallpaper"], License: "GPL-3.0"),
        new("translucenttb", "TranslucentTB", "A clear, blurred or acrylic taskbar, without replacing it",
            "Charles Milette and contributors", "https://github.com/TranslucentTB/TranslucentTB", InstallWay.Winget, "CharlesMilette.TranslucentTB", null,
            Paid: false, ["translucenttb"], License: "GPL-3.0") { Msix = "CharlesMilette.TranslucentTB" },
        new("nilesoftshell", "Nilesoft Shell", "A cleaner, themeable right-click menu for Explorer",
            "Nilesoft (moudey)", "https://nilesoft.org", InstallWay.Winget, "Nilesoft.Shell", null,
            Paid: false, ["nilesoftshell", "nilesoft"], License: "MIT"),
        new("dwmblurglass", "DWMBlurGlass", "Blur, acrylic, Mica or Aero glass title bars on every window",
            "Maplespe", "https://github.com/Maplespe/DWMBlurGlass", InstallWay.GitHubSystem, "Maplespe/DWMBlurGlass", @"_x64\.zip$",
            Paid: false, ["dwmblurglass"], License: "LGPL-3.0"),
        new("explorerblurmica", "ExplorerBlurMica", "Blur, acrylic or Mica behind File Explorer's folders and sidebar",
            "Maplespe", "https://github.com/Maplespe/ExplorerBlurMica", InstallWay.GitHubSystem, "Maplespe/ExplorerBlurMica", @"^Release_x64\.zip$",
            Paid: false, ["explorerblurmica"], License: "LGPL-3.0"),
    ];

    /// <summary>SecureUxTheme itself, for removing it the same way as the tools (it is set up by the app, not listed as a tool).</summary>
    public static readonly Companion SecureUxTheme = new("secureuxtheme", "SecureUxTheme", "Lets Windows load themes by artists",
        "namazso", "https://github.com/namazso/SecureUxTheme", InstallWay.Winget, "namazso.SecureUXTheme", null,
        Paid: false, ["secureuxtheme"], License: "LGPL-2.1");

    /// <summary>Patchers theme instructions name. Theme Exchange sets up SecureUxTheme itself, which covers all of them.</summary>
    static readonly string[] Patchers = ["secureuxtheme", "ultrauxthemepatcher", "uxthemepatcher", "uxstyle"];

    public static readonly IReadOnlyList<FontSource> Fonts =
    [
        new("Geist Mono", "Vercel", "https://vercel.com/font", "SIL Open Font License", "vercel/geist-font", @"GeistMono.*\.ttf$"),
        new("Geist", "Vercel", "https://vercel.com/font", "SIL Open Font License", "vercel/geist-font", @"(^|[\\/])Geist(?!Mono)[^\\/]*\.ttf$"),
    ];

    /// <summary>
    /// A font by name: one this app knows, else the one in Google Fonts' repository on GitHub (most free fonts themes use
    /// are there; the link is checked before anything is installed).
    /// </summary>
    public static FontSource FontFor(string name)
    {
        var known = Fonts.FirstOrDefault(f => f.Name.Equals(name.Trim(), StringComparison.OrdinalIgnoreCase));
        if (known is not null) return known;
        // "JetBrainsMono Nerd Font": Nerd Fonts' patched family, from its release (JetBrainsMono.zip). The standard
        // spacing only ("…NerdFont-Regular"), not its Mono and Propo copies.
        var nerd = Regex.Match(name, @"^\s*(.+?)\s*nerd\s*fonts?\s*$", RegexOptions.IgnoreCase);
        if (nerd.Success)
        {
            var family = Regex.Replace(nerd.Groups[1].Value, @"\s+", "");
            return new($"{family} Nerd Font", "Nerd Fonts (Ryan L McIntyre)", "https://www.nerdfonts.com/font-downloads", "SIL Open Font License / MIT",
                $"https://github.com/ryanoasis/nerd-fonts/releases/latest/download/{family}.zip", @"NerdFont-[^/\\]*\.(ttf|otf)$");
        }
        var folder = Key(name);
        return new(name.Trim(), "Google Fonts", $"https://fonts.google.com/specimen/{Uri.EscapeDataString(name.Trim()).Replace("%20", "+")}",
            "SIL Open Font License", $"https://api.github.com/repos/google/fonts/contents/ofl/{folder}");
    }

    /// <summary>Lower case letters and digits only: how names are compared.</summary>
    public static string Key(string s) => Regex.Replace(s.ToLowerInvariant(), "[^a-z0-9]", "");

    public static Companion? ById(string id) => All.FirstOrDefault(c => c.Id == id);

    internal static IEnumerable<Companion> MentionedIn(string text)
    {
        var flat = Key(text);
        return All.Where(c => c.Aliases.Any(a => flat.Contains(a)));
    }

    internal static bool MentionsPatcher(string text)
    {
        var flat = Key(text);
        return Patchers.Any(flat.Contains);
    }
}

/// <summary>One credit line in a theme's instructions: what was used, who made it, and where it is.</summary>
public sealed record ReadmeCredit(string Role, string What, string? Author, string? Url);

/// <summary>
/// What a theme pack's instructions (its README) ask for and whom they credit, read from the text authors already write:
/// patcher, restore point, companion tools, fonts, and their credits section.
/// </summary>
/// <param name="Choices">Tools offered as alternatives ("StartAllBack or ExplorerPatcher"): one of each group is enough.</param>
/// <param name="ToolNotes">What the instructions say about a tool (its line), by tool id: settings to use, what it is for.</param>
public sealed record PackReadme(
    bool WantsPatcher, bool WantsRestorePoint, IReadOnlyList<Companion> Tools, IReadOnlyList<string> Fonts,
    IReadOnlyList<ReadmeCredit> Credits, string? Title)
{
    public IReadOnlyList<IReadOnlyList<string>> Choices { get; init; } = [];
    public IReadOnlyDictionary<string, string> ToolNotes { get; init; } = new Dictionary<string, string>();
    public bool HasSetup => Tools.Count > 0 || Fonts.Count > 0;
    public bool IsEmpty => !HasSetup && Credits.Count == 0 && !WantsPatcher && !WantsRestorePoint;

    static readonly Regex Url = new(@"https?://[^\s\)\]>""']+", RegexOptions.IgnoreCase);

    public static PackReadme Read(string text)
    {
        var lines = text.Replace("\r", "").Split('\n');
        var tools = Companions.MentionedIn(text).ToList();
        var fonts = new List<string>();
        var credits = new List<ReadmeCredit>();
        string? title = lines.Select(l => l.Trim()).FirstOrDefault(l => l.Length > 0 && !l.StartsWith('#'));

        // Fonts named in a sentence: "Font is JetBrains Mono.", "Install JetBrainsMono Nerd Font - https://…".
        foreach (Match m in Regex.Matches(text, @"(?:^|[.!*\-]\s+|\s{2,})(?:the\s+)?fonts?\s+(?:used\s+)?(?:is|are|used)\s*:?\s+((?-i:[A-Z])[\w\- ]{1,40}?)\s*(?=\.(?:\s|$)|,|\(|\s+-\s|\r?$)", RegexOptions.IgnoreCase | RegexOptions.Multiline))
            foreach (var f in Regex.Split(m.Groups[1].Value, @"\band\b|&").Select(f => f.Trim()).Where(f => f.Length > 1))
                if (!fonts.Contains(f, StringComparer.OrdinalIgnoreCase)) fonts.Add(f);
        foreach (Match m in Regex.Matches(text, @"\binstall\s+(?:the\s+)?([A-Za-z][\w\-]*(?:\s[A-Za-z][\w\-]*){0,2}?\s*nerd\s*fonts?)\b", RegexOptions.IgnoreCase))
            if (!fonts.Contains(m.Groups[1].Value.Trim(), StringComparer.OrdinalIgnoreCase)) fonts.Add(m.Groups[1].Value.Trim());

        var choices = new List<IReadOnlyList<string>>();
        var notes = new Dictionary<string, string>();
        foreach (var raw in lines)
        {
            var named = Companions.MentionedIn(raw).ToList();
            if (named.Count >= 2 && Regex.IsMatch(raw, @"\bor\b", RegexOptions.IgnoreCase))
                choices.Add(named.Select(c => c.Id).ToList());
            var note = Tidy(Regex.Replace(StripDecor(raw.Trim()), @"[\[\]]", ""));
            foreach (var c in named)
                if (!notes.ContainsKey(c.Id) && named.Count == 1 && note.Length > c.Name.Length + 8 && !Regex.IsMatch(note, @"thanks", RegexOptions.IgnoreCase))
                    notes[c.Id] = note;
        }

        string role = "";
        bool inCredits = false;
        foreach (var raw in lines)
        {
            var line = raw.Trim();
            if (line.Length == 0) { role = ""; continue; }
            if (Regex.IsMatch(line, @"^[#=\-_*~]{3,}")) continue;
            var plain = StripDecor(line);

            // Section headings: "🤝 Credits & Acknowledgments", "Theme Colors:", "⚠️ Disclaimer".
            var urls = Url.Matches(line).Select(m => m.Value.TrimEnd('.', ',', ';')).ToList();
            if (urls.Count == 0 && Regex.IsMatch(plain, @"^(credits?|thanks|special thanks|acknowledg|attribution)", RegexOptions.IgnoreCase))
            { inCredits = true; role = ""; continue; }
            if (urls.Count == 0 && Regex.IsMatch(plain, @"^(disclaimer|changelog|prerequisites|installation|how to install|instructions)", RegexOptions.IgnoreCase))
            { inCredits = false; role = ""; continue; }

            var fontLine = Regex.Match(plain, @"^fonts?\s*(used)?\s*:\s*(.+)$", RegexOptions.IgnoreCase);
            if (fontLine.Success && urls.Count == 0)
            {
                foreach (var f in Regex.Split(fontLine.Groups[2].Value, @",|&|\band\b|/").Select(f => f.Trim().Trim('.')).Where(f => f.Length > 1))
                    if (!fonts.Contains(f, StringComparer.OrdinalIgnoreCase)) fonts.Add(f);
                if (inCredits) credits.Add(new("Fonts", fontLine.Groups[2].Value.Trim(), null, null));
                continue;
            }

            if (urls.Count == 0)
            {
                // "Theme Colors:" alone: the role for the lines below. "Wallpapers included: UNSPLASH": a credit without a link.
                var head = Regex.Match(plain, @"^([^:]{2,40}):\s*(.*)$");
                if (!head.Success) continue;
                if (head.Groups[2].Value.Length == 0) { role = head.Groups[1].Value.Trim(); continue; }
                var name = head.Groups[1].Value.Trim();
                var value = Tidy(head.Groups[2].Value);
                if (value.StartsWith(name + ":", StringComparison.OrdinalIgnoreCase)) value = Tidy(value[(name.Length + 1)..]);
                if (inCredits) credits.Add(new(name, value, null, null));
                continue;
            }

            if (Regex.IsMatch(plain, @"^credits?\b", RegexOptions.IgnoreCase)) inCredits = true;
            if (!inCredits && !Regex.IsMatch(plain, @"\b(by|credits?|thanks)\b", RegexOptions.IgnoreCase)) continue;
            foreach (var url in urls)
            {
                var label = Tidy(Url.Replace(plain, " "));
                if (Regex.IsMatch(label, @"^credits?$", RegexOptions.IgnoreCase)) label = "";
                string lineRole = role;
                // "Cursors: Posy's improved cursors - https://…" names its own role; "Nimbus: (mangosango) - …" names a work.
                var inline = Regex.Match(label, @"^([^:]{2,40}):\s*(.*)$");
                string what = label;
                if (inline.Success)
                {
                    var left = inline.Groups[1].Value.Trim();
                    var right = Tidy(inline.Groups[2].Value);
                    if (right.StartsWith(left + ":", StringComparison.OrdinalIgnoreCase)) right = Tidy(right[(left.Length + 1)..]);
                    if (role.Length == 0 || IsRoleWord(left)) { lineRole = left; what = right; }
                    else { what = left; label = right; }
                }
                var author = AuthorFrom(label, what, url);
                what = Regex.Replace(what, @"\s*\(([^)]*)\)\s*", " ").Trim();
                what = Regex.Replace(what, @"(^|\s+)by\s+\S+$", "", RegexOptions.IgnoreCase).Trim();
                if (author is not null && what.Equals(author, StringComparison.OrdinalIgnoreCase)) what = "";
                if (Regex.IsMatch(what, @"^credits?$", RegexOptions.IgnoreCase)) what = "";
                if (what.Length == 0 && author is null && Uri.TryCreate(url, UriKind.Absolute, out var site)) what = site.Host.Replace("www.", "");
                credits.Add(new(lineRole.Length == 0 ? "Credit" : lineRole, what, author, url));
            }
        }

        return new PackReadme(Companions.MentionsPatcher(text), Regex.IsMatch(text, @"restore\s*point", RegexOptions.IgnoreCase),
            tools, fonts, credits.DistinctBy(c => (c.Role, c.What.ToLowerInvariant(), c.Author?.ToLowerInvariant())).ToList(), title)
        { Choices = choices, ToolNotes = notes };
    }

    static bool IsRoleWord(string s) =>
        Regex.IsMatch(s, @"\b(colou?rs?|icons?|cursors?|fonts?|wallpapers?|design|port|sounds?|art|preview|tools?|skins?|logo)\b", RegexOptions.IgnoreCase);

    /// <summary>The maker: "(name)" or "by name" in the line, else the DeviantArt user or GitHub owner in the link.</summary>
    static string? AuthorFrom(string label, string what, string url)
    {
        var paren = Regex.Match(label + " " + what, @"\(([A-Za-z0-9_\-. ]{2,40})\)");
        if (paren.Success) return paren.Groups[1].Value.Trim();
        if (Credit.FromPage(url, null) is { } c) return c.Author;
        if (Uri.TryCreate(url, UriKind.Absolute, out var u) && u.Host.EndsWith("deviantart.com", StringComparison.OrdinalIgnoreCase))
        {
            var first = u.AbsolutePath.Trim('/').Split('/')[0];
            if (first.Length > 0) return Uri.UnescapeDataString(first);
        }
        var by = Regex.Match(label, @"\bby\s+(?:(?:the|late|my|friend|artist)\s+)*([A-Za-z0-9_\-.]{2,40})", RegexOptions.IgnoreCase);
        if (by.Success) return by.Groups[1].Value;
        var named = Regex.Match(label, @"^\s*([A-Za-z0-9_\-.]{2,40})\s*$");
        if (named.Success) return named.Groups[1].Value;
        var possessive = Regex.Match(what, @"^([A-Z][A-Za-z0-9_\-.]+)'s\b");
        return possessive.Success ? possessive.Groups[1].Value : null;
    }

    static string StripDecor(string s) => Regex.Replace(s, @"^[^\p{L}\p{N}\(\[]+", "").Trim();
    static string Tidy(string s) => Regex.Replace(s, @"\s+", " ").Trim().Trim('-', '–', '—', ':', ' ', '(', ')', '[', ']').Trim();
}

/// <summary>
/// The instructions of installed packs, kept in %LocalAppData%\WTE\Readmes under the same keys as credits ("style:Delta"),
/// so the Library and About pages can show what each theme recommends and whom it credits.
/// </summary>
public static class ReadmeStore
{
    public static string Folder => Path.Combine(Settings.Folder, "Readmes");

    static string FileFor(string key) => Path.Combine(Folder, Regex.Replace(key, @"[^A-Za-z0-9_\-. ]", "_") + ".txt");

    public static void Save(string key, string text)
    {
        Directory.CreateDirectory(Folder);
        File.WriteAllText(FileFor(key), text);
    }

    public static string? Text(string key) => File.Exists(FileFor(key)) ? File.ReadAllText(FileFor(key)) : null;

    public static PackReadme? For(string key) => Text(key) is { } t ? PackReadme.Read(t) : null;

    /// <summary>
    /// The instructions of a style installed before they were kept: looks under <paramref name="roots"/> (the Downloads
    /// folder) for an extracted pack holding that style folder, and reads the README beside it. Only reads local files.
    /// </summary>
    public static string? FindFor(string styleFolder, IEnumerable<string> roots, int depth = 5)
    {
        foreach (var root in roots.Where(Directory.Exists))
        {
            var match = FindFolders(root, depth).FirstOrDefault(d =>
                Path.GetFileName(d).Equals(styleFolder, StringComparison.OrdinalIgnoreCase) && SafeAny(d, "*.msstyles"));
            for (var dir = match is null ? null : Path.GetDirectoryName(match); dir is not null && dir.Length > root.Length; dir = Path.GetDirectoryName(dir))
            {
                var readme = SafeFiles(dir).Where(f => Path.GetExtension(f).ToLowerInvariant() is ".txt" or ".md")
                    .FirstOrDefault(f => Regex.IsMatch(Path.GetFileName(f), @"read\s*_?-?me", RegexOptions.IgnoreCase));
                if (readme is not null) return File.ReadAllText(readme);
            }
        }
        return null;
    }

    public static IEnumerable<string> FindFolders(string root, int depth)
    {
        var level = new List<string> { root };
        for (int i = 0; i < depth && level.Count > 0; i++)
        {
            var next = new List<string>();
            foreach (var d in level)
                try { next.AddRange(Directory.EnumerateDirectories(d)); } catch (Exception) { }
            foreach (var d in next) yield return d;
            level = next;
        }
    }

    static bool SafeAny(string dir, string pattern) { try { return Directory.EnumerateFiles(dir, pattern).Any(); } catch (Exception) { return false; } }
    static IEnumerable<string> SafeFiles(string dir) { try { return Directory.EnumerateFiles(dir).ToList(); } catch (Exception) { return []; } }

    public static void Forget(string key)
    {
        try { File.Delete(FileFor(key)); } catch (Exception) { }
    }
}
