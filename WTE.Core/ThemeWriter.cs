using System.IO.Compression;
using System.Text;
using System.Text.RegularExpressions;

namespace WTE.Core;

/// <summary>A theme being made in the app.</summary>
public sealed record ThemeDraft
{
    public required string Name { get; init; }
    public string? Author { get; init; }
    /// <summary>Full path of the .msstyles to use; null for Windows' default.</summary>
    public string? VisualStyle { get; init; }
    /// <summary>The pictures: one is a wallpaper, several make a slideshow.</summary>
    public IReadOnlyList<string> Wallpapers { get; init; } = [];
    /// <summary>How often the slideshow changes picture.</summary>
    public int SlideshowMinutes { get; init; } = 30;
    public bool SlideshowShuffle { get; init; } = true;
    /// <summary>#RRGGBB.</summary>
    public string Accent { get; init; } = "#0078D4";
    public bool DarkApps { get; init; } = true;
    public bool DarkSystem { get; init; } = true;
    /// <summary>The text of a theme this one starts from: its cursors, icons and sounds are kept.</summary>
    public string? BaseText { get; init; }
    /// <summary>Themes to take the cursors, desktop icons or sounds from (their .theme text); null keeps what is there.</summary>
    public string? CursorsFrom { get; init; }
    public string? IconsFrom { get; init; }
    public string? SoundsFrom { get; init; }
    /// <summary>Where the theme is published (the author's page for it), written into the file so the credit travels with it.</summary>
    public string? SourceUrl { get; init; }
    /// <summary>Credits for the work it builds on ("Delta by niivu https://..."), one line each.</summary>
    public IReadOnlyList<string> Credits { get; init; } = [];

    public string? Wallpaper => Wallpapers.Count > 0 ? Wallpapers[0] : null;
}

/// <summary>Writes themes: saves them where Windows lists them, and exports them as packs other people can import.</summary>
public static class ThemeWriter
{
    const string Template = """
        [Theme]
        DisplayName=

        [Control Panel\Desktop]
        Wallpaper=
        TileWallpaper=0
        WallpaperStyle=10
        Pattern=

        [VisualStyles]
        Path=%ResourceDir%\Themes\Aero\Aero.msstyles
        ColorStyle=NormalColor
        Size=NormalSize
        AutoColorization=0
        ColorizationColor=0XC40078D4
        SystemMode=Dark
        AppMode=Dark

        [boot]
        SCRNSAVE.EXE=

        [MasterThemeSelector]
        MTSM=RJSPBS

        [Sounds]
        SchemeName=@%SystemRoot%\System32\mmres.dll,-800
        """;

    public static string DefaultStyle => Path.Combine(ThemeFile.ResourceDir, "Themes", "Aero", "Aero.msstyles");

    /// <summary>The sections that hold each extra.</summary>
    public static bool IsCursorSection(string name) => name.Equals(@"Control Panel\Cursors", StringComparison.OrdinalIgnoreCase);
    public static bool IsIconSection(string name) => name.EndsWith(@"\DefaultIcon", StringComparison.OrdinalIgnoreCase);
    public static bool IsSoundSection(string name) =>
        name.Equals("Sounds", StringComparison.OrdinalIgnoreCase) || name.StartsWith(@"AppEvents\", StringComparison.OrdinalIgnoreCase);

    /// <summary>A name that is safe as a file and folder name.</summary>
    public static string SafeName(string name)
    {
        var bad = Path.GetInvalidFileNameChars();
        var s = new string(name.Trim().Select(c => bad.Contains(c) ? '_' : c).ToArray()).Trim('.', ' ');
        return s.Length == 0 ? "My theme" : s;
    }

    /// <summary>"C:\Windows\Resources\Themes\X" as "%ResourceDir%\Themes\X", so the theme works on any PC.</summary>
    public static string Portable(string path) =>
        path.StartsWith(ThemeFile.ResourceDir + "\\", StringComparison.OrdinalIgnoreCase)
            ? "%ResourceDir%" + path[ThemeFile.ResourceDir.Length..]
            : path;

    /// <summary>
    /// The .theme text for a draft. <paramref name="pictures"/> are the wallpapers as the theme refers to them
    /// (one: a wallpaper; several: a slideshow of the folder <paramref name="slideshowFolder"/>).
    /// </summary>
    public static string ToText(ThemeDraft d, IReadOnlyList<string> pictures, WindowsRelease? madeFor, string? slideshowFolder = null)
    {
        var text = d.BaseText ?? Template;
        // Drop the old marker lines; they are written again below.
        text = Regex.Replace(text, @"^; (WTE |Made with Windows Theme Exchange).*\r?\n?", "", RegexOptions.Multiline);
        text = SetValue(text, "Theme", "DisplayName", d.Name.Trim());
        if (pictures.Count > 0)
        {
            text = SetValue(text, @"Control Panel\Desktop", "Wallpaper", pictures[0]);
            text = RemoveSection(text, "Slideshow");
            if (pictures.Count > 1)
            {
                text = SetValue(text, "Slideshow", "Interval", (Math.Max(1, d.SlideshowMinutes) * 60_000).ToString());
                text = SetValue(text, "Slideshow", "Shuffle", d.SlideshowShuffle ? "1" : "0");
                if (slideshowFolder is not null) text = SetValue(text, "Slideshow", "ImagesRootPath", slideshowFolder);
                for (int i = 0; i < pictures.Count; i++) text = SetValue(text, "Slideshow", $"Item{i}Path", pictures[i]);
            }
        }
        text = SetValue(text, "VisualStyles", "Path", Portable(d.VisualStyle ?? DefaultStyle));
        text = SetValue(text, "VisualStyles", "ColorizationColor", "0XC4" + d.Accent.TrimStart('#').ToUpperInvariant());
        text = SetValue(text, "VisualStyles", "AutoColorization", "0");
        text = SetValue(text, "VisualStyles", "AppMode", d.DarkApps ? "Dark" : "Light");
        text = SetValue(text, "VisualStyles", "SystemMode", d.DarkSystem ? "Dark" : "Light");
        text = SetValue(text, "MasterThemeSelector", "MTSM", "RJSPBS");
        if (d.CursorsFrom is not null) text = TakeSections(text, d.CursorsFrom, IsCursorSection);
        if (d.IconsFrom is not null) text = TakeSections(text, d.IconsFrom, IsIconSection);
        if (d.SoundsFrom is not null) text = TakeSections(text, d.SoundsFrom, IsSoundSection);

        var head = new StringBuilder();
        head.AppendLine($"; Made with Windows Theme Exchange{(string.IsNullOrWhiteSpace(d.Author) ? "" : " by " + d.Author.Trim())}");
        if (madeFor is not null) head.AppendLine(ThemeFile.MarkerPrefix + madeFor.Name);
        if (!string.IsNullOrWhiteSpace(d.Author)) head.AppendLine("; WTE author=" + OneLine(d.Author));
        if (Credit.IsWebLink(d.SourceUrl?.Trim())) head.AppendLine("; WTE source=" + d.SourceUrl!.Trim());
        foreach (var c in d.Credits) head.AppendLine("; WTE credit=" + OneLine(c));
        return head + text.TrimStart();
    }

    static string OneLine(string s) => s.ReplaceLineEndings(" ").Trim();

    /// <summary>Replaces the sections <paramref name="match"/> picks in <paramref name="text"/> with those of <paramref name="source"/>.</summary>
    public static string TakeSections(string text, string source, Func<string, bool> match)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var kept = Sections(text).Where(s => !match(s.Name)).SelectMany(s => s.Lines);
        var taken = Sections(source).Where(s => match(s.Name)).SelectMany(s => s.Lines.Append(""));
        return string.Join(nl, kept.Concat([""]).Concat(taken)).TrimEnd() + nl;
    }

    /// <summary>INI text split into sections (the part before the first header has the name "").</summary>
    static List<(string Name, List<string> Lines)> Sections(string text)
    {
        var list = new List<(string, List<string>)> { ("", []) };
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.TrimEnd('\r');
            var t = line.Trim();
            if (t.StartsWith('[') && t.EndsWith(']')) list.Add((t[1..^1].Trim(), [line]));
            else list[^1].Item2.Add(line);
        }
        return list;
    }

    /// <summary>Saves a draft into the user's themes folder (no admin rights needed), with copies of its pictures.</summary>
    /// <returns>The .theme file's path.</returns>
    public static string Save(ThemeDraft d, WindowsRelease? madeFor, string? themesDir = null)
    {
        themesDir ??= ThemeLibrary.UserThemes;
        var safe = SafeName(d.Name);
        var pictures = new List<string>();
        var assets = Path.Combine(themesDir, "WTE", safe);
        foreach (var pic in d.Wallpapers.Where(File.Exists))
        {
            Directory.CreateDirectory(assets);
            var copy = Path.Combine(assets, Path.GetFileName(pic));
            if (!string.Equals(Path.GetFullPath(pic), Path.GetFullPath(copy), StringComparison.OrdinalIgnoreCase))
                File.Copy(pic, copy, overwrite: true);
            pictures.Add(copy);
        }
        Directory.CreateDirectory(themesDir);
        var file = Path.Combine(themesDir, safe + ".theme");
        File.WriteAllText(file, ToText(d, pictures, madeFor, pictures.Count > 1 ? assets : null), Encoding.Unicode);
        return file;
    }

    /// <summary>
    /// Writes a pack (.zip) others can import: "Name.theme" plus "Name\pictures", laid out like Windows' themes folder.
    /// Aftermarket visual styles are not copied (they belong to their authors): the result lists what must be installed.
    /// </summary>
    public static IReadOnlyList<string> Export(ThemeDraft d, string zipPath, WindowsRelease? madeFor, Func<string, Credit?>? creditFor = null)
    {
        var safe = SafeName(d.Name);
        var pictures = new List<string>();
        if (File.Exists(zipPath)) File.Delete(zipPath);
        using var zip = ZipFile.Open(zipPath, ZipArchiveMode.Create);
        foreach (var pic in d.Wallpapers.Where(File.Exists).DistinctBy(Path.GetFileName))
        {
            var fileName = Path.GetFileName(pic);
            zip.CreateEntryFromFile(pic, $"{safe}/{fileName}");
            pictures.Add($@"%SystemRoot%\Resources\Themes\{safe}\{fileName}");
        }
        var folder = pictures.Count > 1 ? $@"%SystemRoot%\Resources\Themes\{safe}" : null;
        var text = ToText(d, pictures, madeFor, folder);
        var needs = Requires(text, safe);
        if (creditFor is not null)
        {
            // Name the people whose work it needs, with links, so whoever imports it can find and thank them.
            var credits = needs.Select(f => creditFor(f) is { } c ? $"{f} by {c.Author}{(c.Url is null ? "" : " " + c.Url)}" : null).OfType<string>().ToList();
            if (credits.Count > 0) text = ToText(d with { Credits = credits }, pictures, madeFor, folder);
        }
        var entry = zip.CreateEntry(safe + ".theme");
        using (var w = new StreamWriter(entry.Open(), Encoding.Unicode)) w.Write(text);

        return needs;
    }

    /// <summary>Other folders under Themes the theme uses (an aftermarket style, cursors, icons): the importer needs them.</summary>
    public static List<string> Requires(string text, string ownFolder)
    {
        var safe = ownFolder;
        return Regex.Matches(text, @"(?:%ResourceDir%|%SystemRoot%\\Resources)\\Themes\\([^\\\r\n]+)\\", RegexOptions.IgnoreCase)
            .Select(m => m.Groups[1].Value)
            .Where(f => !f.Equals("aero", StringComparison.OrdinalIgnoreCase) && !f.Equals(safe, StringComparison.OrdinalIgnoreCase))
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
    }

    /// <summary>Sets key=value in a [section] of INI text, adding the key or the section when missing. Keeps the rest.</summary>
    public static string SetValue(string text, string section, string key, string value)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        int start = lines.FindIndex(l => l.Trim().Equals($"[{section}]", StringComparison.OrdinalIgnoreCase));
        if (start < 0)
        {
            if (lines.Count > 0 && lines[^1].Trim().Length > 0) lines.Add("");
            lines.Add($"[{section}]");
            lines.Add($"{key}={value}");
            return string.Join(nl, lines);
        }
        int end = start + 1;
        while (end < lines.Count && !lines[end].TrimStart().StartsWith('[')) end++;
        for (int i = start + 1; i < end; i++)
        {
            var l = lines[i].TrimStart();
            var eq = l.IndexOf('=');
            if (!l.StartsWith(';') && eq > 0 && l[..eq].Trim().Equals(key, StringComparison.OrdinalIgnoreCase))
            {
                lines[i] = $"{key}={value}";
                return string.Join(nl, lines);
            }
        }
        // Insert after the section's last non-blank line.
        int at = end;
        while (at > start + 1 && lines[at - 1].Trim().Length == 0) at--;
        lines.Insert(at, $"{key}={value}");
        return string.Join(nl, lines);
    }

    public static string RemoveSection(string text, string section)
    {
        var nl = text.Contains("\r\n") ? "\r\n" : "\n";
        var lines = text.Split('\n').Select(l => l.TrimEnd('\r')).ToList();
        int start = lines.FindIndex(l => l.Trim().Equals($"[{section}]", StringComparison.OrdinalIgnoreCase));
        if (start < 0) return text;
        int end = start + 1;
        while (end < lines.Count && !lines[end].TrimStart().StartsWith('[')) end++;
        lines.RemoveRange(start, end - start);
        return string.Join(nl, lines);
    }
}
