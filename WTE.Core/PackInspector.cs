using System.IO.Compression;
using System.Text.RegularExpressions;

namespace WTE.Core;

/// <summary>One file in a pack: its path inside the pack, its size, and how to read it.</summary>
public sealed record PackEntry(string Rel, long Size, Func<Stream> Open);

/// <summary>A pack opened for reading: a .zip, .7z or .rar, or a folder. Nothing is extracted until asked.</summary>
public sealed class PackArchive : IDisposable
{
    public string Source { get; }
    public List<PackEntry> Entries { get; } = [];
    readonly ZipArchive? zip;
    readonly SharpCompress.Archives.IArchive? archive;

    public static bool CanOpen(string path) =>
        Directory.Exists(path) || Path.GetExtension(path).ToLowerInvariant() is ".zip" or ".7z" or ".rar";

    public PackArchive(string source)
    {
        Source = source;
        if (Directory.Exists(source))
        {
            foreach (var f in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                Entries.Add(new(Path.GetRelativePath(source, f), new FileInfo(f).Length, () => File.OpenRead(f)));
        }
        else if (Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase))
        {
            zip = ZipFile.OpenRead(source);
            foreach (var e in zip.Entries)
            {
                if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) continue;
                var entry = e;
                Entries.Add(new(e.FullName.Replace('/', '\\'), e.Length, () => entry.Open()));
            }
        }
        else if (Path.GetExtension(source).ToLowerInvariant() is ".7z" or ".rar")
        {
            archive = SharpCompress.Archives.ArchiveFactory.OpenArchive(source);
            foreach (var e in archive.Entries)
            {
                if (e.IsDirectory || e.Key is null) continue;
                var entry = e;
                Entries.Add(new(e.Key.Replace('/', '\\'), e.Size, () => entry.OpenEntryStream()));
            }
        }
        else throw new InvalidDataException("Choose a .zip, .7z or .rar file, or a folder.");
        // Never anything outside the pack: no rooted paths, no "..".
        Entries.RemoveAll(e => Path.IsPathRooted(e.Rel) || e.Rel.Split('\\').Any(p => p == ".."));
    }

    public string ReadText(PackEntry e, int max = 256 * 1024)
    {
        using var s = e.Open();
        using var r = new StreamReader(s, detectEncodingFromByteOrderMarks: true);
        var buffer = new char[max];
        var n = r.ReadBlock(buffer, 0, max);
        return new string(buffer, 0, n);
    }

    /// <summary>Copies the pack (programs and scripts left out) into <paramref name="dest"/>. A folder is used where it is.</summary>
    public string ExtractTo(string dest)
    {
        if (Directory.Exists(Source)) return Source;
        Directory.CreateDirectory(dest);
        var root = Path.GetFullPath(dest).TrimEnd('\\') + "\\";
        foreach (var e in Entries.Where(e => !PackInspector.IsProgram(e.Rel)))
        {
            var target = Path.GetFullPath(Path.Combine(dest, e.Rel));
            if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var s = e.Open();
            using var d = File.Create(target);
            s.CopyTo(d);
        }
        return dest;
    }

    public void Dispose() { zip?.Dispose(); archive?.Dispose(); }
}

/// <summary>A set of loose icons in a pack (an icon pack), and the desktop icons it has a picture for.</summary>
public sealed record IconSet(string Name, string Folder, int Count, Dictionary<DesktopIcon, string> Desktop);

/// <summary>A set of mouse pointers in a pack, and which pointer each file is.</summary>
public sealed record CursorSet(string Name, string Folder, Dictionary<string, string> Pointers);

/// <summary>
/// Everything in a pack that Theme Exchange can use, read without installing anything: Windows themes, the parts for
/// StartAllBack / Windhawk / xoblite / Rainmeter, icon packs, cursor sets, wallpapers, fonts, its instructions; and what it
/// leaves alone (programs are never opened).
/// </summary>
public sealed class PackContents
{
    public required string Source { get; init; }
    public string Title { get; set; } = "";
    public string? Author { get; set; }
    public List<string> Themes { get; } = [];
    public List<WindowsRelease> Offered { get; } = [];
    public WindowsRelease? Picked { get; set; }
    public List<string> StyleFolders { get; } = [];
    public PackKit Kit { get; init; } = new() { Root = "" };
    public List<IconSet> IconSets { get; } = [];
    public List<CursorSet> CursorSets { get; } = [];
    public List<string> Wallpapers { get; } = [];
    public string? ReadmeText { get; set; }
    public PackReadme? Readme => ReadmeText is null ? null : readme ??= PackReadme.Read(ReadmeText);
    PackReadme? readme;
    public List<string> Programs { get; } = [];
    public int Files { get; set; }

    public bool HasKit => !Kit.IsEmpty;
    public bool IsEmpty => Themes.Count == 0 && !HasKit && IconSets.Count == 0 && CursorSets.Count == 0 && Wallpapers.Count == 0;

    /// <summary>What it is, in a few words.</summary>
    public string Kind
    {
        get
        {
            var parts = new List<string>();
            if (Kit.SabStyles.Count + Kit.SabOrbs.Count + Kit.Mods.Count + Kit.BorderConfigs.Count + Kit.BlurConfigs.Count + Kit.ExplorerBlurConfigs.Count > 0 || Kit.IconTheme is not null || Kit.Xoblite is not null) parts.Add("tools");
            if (IconSets.Count > 0) parts.Add("icons");
            if (CursorSets.Count > 0) parts.Add("cursors");
            if (Wallpapers.Count > 0) parts.Add("wallpapers");
            if (Kit.Skins.Count > 0) parts.Add("skin");
            if (Kit.Fonts.Count > 0) parts.Add("fonts");
            if (Themes.Count > 0) return parts.Count >= 2 ? "Complete theme pack" : "Windows theme";
            return parts.Count switch
            {
                0 => "Nothing usable",
                1 => parts[0] switch
                {
                    "tools" => "Styles for StartAllBack and Windhawk", "icons" => "Icon pack", "cursors" => "Cursor pack",
                    "wallpapers" => "Wallpaper pack", "skin" => "Rainmeter skin", _ => "Fonts",
                },
                _ => "Theme parts",
            };
        }
    }

    /// <summary>A one-line summary: "30 themes · StartAllBack style · 7 Windhawk mods · 2,393 icons · 2 cursor sets · 3 fonts".</summary>
    public string Summary
    {
        get
        {
            var s = new List<string>();
            if (Themes.Count > 0) s.Add($"{Themes.Count} theme{(Themes.Count == 1 ? "" : "s")}");
            if (Kit.SabStyles.Count > 0) s.Add("StartAllBack style");
            var mods = Kit.Mods.Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase).Count();
            if (mods > 0) s.Add($"{mods} Windhawk mod{(mods == 1 ? "" : "s")}");
            if (Kit.IconTheme is not null) s.Add("system icon theme");
            if (Kit.Xoblite is not null) s.Add("xoblite menu");
            if (Kit.BorderConfigs.Count > 0) s.Add("window borders");
            if (Kit.BlurConfigs.Count + Kit.ExplorerBlurConfigs.Count > 0) s.Add("glass effects");
            var icons = IconSets.Sum(i => i.Count);
            if (icons > 0) s.Add($"{icons:N0} icons");
            if (CursorSets.Count > 0) s.Add($"{CursorSets.Count} cursor set{(CursorSets.Count == 1 ? "" : "s")}");
            if (Wallpapers.Count > 0) s.Add($"{Wallpapers.Count} wallpaper{(Wallpapers.Count == 1 ? "" : "s")}");
            if (Kit.Skins.Count > 0) s.Add($"{Kit.Skins.Count} Rainmeter skin{(Kit.Skins.Count == 1 ? "" : "s")}");
            if (Kit.Fonts.Count > 0) s.Add($"{Kit.Fonts.Count} font{(Kit.Fonts.Count == 1 ? "" : "s")}");
            return string.Join(" · ", s);
        }
    }
}

public static partial class PackInspector
{
    static readonly HashSet<string> ProgramExtensions = new(StringComparer.OrdinalIgnoreCase)
        { ".exe", ".msi", ".msix", ".appx", ".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".scr", ".com", ".reg", ".lnk", ".hta" };

    public static bool IsProgram(string rel) => ProgramExtensions.Contains(Path.GetExtension(rel));

    /// <summary>
    /// The pack's instructions, main one first: files named readme, credits, instructions, "How to …", and the notes at the top
    /// of the pack whatever their name. Main: a readme outside the tools' folders, then the shallowest. At most eight.
    /// </summary>
    /// <summary>A pack folder's instructions as one text, main readme first, the others under their file names. Null when none.</summary>
    public static string? ReadHelp(string folder)
    {
        if (!Directory.Exists(folder)) return null;
        var rels = Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Select(f => Path.GetRelativePath(folder, f));
        var texts = new List<string>();
        foreach (var r in HelpFiles(rels))
            try
            {
                var text = File.ReadAllText(Path.Combine(folder, r));
                texts.Add(texts.Count == 0 ? text : $"--- {Path.GetFileName(r)} ---\n{text}");
            }
            catch (Exception) { }
        return texts.Count == 0 ? null : string.Join("\n\n", texts);
    }

    public static List<string> HelpFiles(IEnumerable<string> rels)
    {
        int Depth(string r) => r.Count(ch => ch is '\\' or '/');
        var all = rels.Where(r => Path.GetExtension(r).ToLowerInvariant() is ".txt" or ".md" or ".nfo").ToList();
        if (all.Count == 0) return [];
        var top = all.Min(Depth);
        static bool Named(string r) => Regex.IsMatch(Path.GetFileNameWithoutExtension(r), @"read\s*_?-?me|credit|instruction|install|how\s*to|guide", RegexOptions.IgnoreCase);
        return all.Where(r => (Named(r) || Depth(r) <= Math.Max(top, 1))
                              && !Regex.IsMatch(Path.GetFileNameWithoutExtension(r), @"licen[cs]e|copying|changelog", RegexOptions.IgnoreCase)
                              && !PackKit.IsKitPath(r) || Named(r) && PackKit.IsKitPath(r) && !r.Contains("tacky", StringComparison.OrdinalIgnoreCase))
            .OrderBy(r => PackKit.IsKitPath(r) ? 1 : 0)
            .ThenBy(r => Regex.IsMatch(Path.GetFileName(r), @"read\s*_?-?me", RegexOptions.IgnoreCase) && !Regex.IsMatch(r, @"icon", RegexOptions.IgnoreCase) ? 0 : Named(r) ? 2 : 1)
            .ThenBy(Depth).ThenBy(r => r, StringComparer.OrdinalIgnoreCase)
            .Take(8).ToList();
    }

    /// <summary>Reads a pack and sorts everything in it. Nothing is written.</summary>
    public static PackContents Inspect(string source, WindowsRelease? running)
    {
        using var pack = new PackArchive(source);
        var entries = pack.Entries;
        var c = new PackContents { Source = source, Kit = new PackKit { Root = source }, Files = entries.Count };

        // Windows themes: .theme files beside the folders they use; one release's set when there are several.
        var roots = entries.Where(e => e.Rel.EndsWith(".theme", StringComparison.OrdinalIgnoreCase))
            .Select(e => Path.GetDirectoryName(e.Rel) ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var tagged = roots.Select(r => (Root: r, Release: WindowsRelease.FindIn(r))).ToList();
        c.Offered.AddRange(tagged.Where(t => t.Release is not null).Select(t => t.Release!).DistinctBy(r => r.Name).OrderBy(r => r.Build));
        if (c.Offered.Count > 0)
        {
            c.Picked = ThemePack.Best(c.Offered, running);
            roots = tagged.Where(t => t.Release?.Name == c.Picked.Name).Select(t => t.Root).ToList();
        }
        foreach (var root in roots)
        {
            var prefix = root.Length == 0 ? "" : root + "\\";
            foreach (var e in entries.Where(e => e.Rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                var rel = e.Rel[prefix.Length..];
                if (!rel.Contains('\\') && rel.EndsWith(".theme", StringComparison.OrdinalIgnoreCase))
                {
                    c.Themes.Add(Path.GetFileNameWithoutExtension(rel));
                    if (c.Author is null) try { c.Author = ThemeFile.FindAuthor(pack.ReadText(e, 64 * 1024)); } catch (Exception) { }
                }
                if (rel.EndsWith(".msstyles", StringComparison.OrdinalIgnoreCase) && rel.Split('\\') is { Length: >= 2 } p)
                    if (!c.StyleFolders.Contains(p[0], StringComparer.OrdinalIgnoreCase)) c.StyleFolders.Add(p[0]);
            }
        }
        // A theme's own folders (style, its cursors, icons, wallpapers) belong to the theme, not to the extras below.
        var themeOwned = entries.Where(e => e.Rel.EndsWith(".msstyles", StringComparison.OrdinalIgnoreCase) && !PackKit.IsKitPath(e.Rel))
            .Select(e => Path.GetDirectoryName(e.Rel) ?? "").Where(d => d.Length > 0)
            .Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        bool Owned(string rel) => themeOwned.Any(d => rel.StartsWith(d + "\\", StringComparison.OrdinalIgnoreCase));

        // Parts for other tools, fonts and skins.
        foreach (var e in entries.Where(e => !IsProgram(e.Rel)))
        {
            var entry = e;
            c.Kit.Add(e.Rel, e.Rel, () => { try { return pack.ReadText(entry, 64 * 1024); } catch (Exception) { return ""; } });
        }

        // Icon packs: loose .ico files that are not a theme's, grouped by set.
        var icons = entries.Where(e => e.Rel.EndsWith(".ico", StringComparison.OrdinalIgnoreCase) && !Owned(e.Rel) && !PackKit.IsKitPath(e.Rel)).ToList();
        var wrapper = Wrapper(entries);
        // Icons right at the top of the pack: it is one set, sub-folders ("Apps", "Places") included.
        var flat = icons.Any(e => e.Rel.Count(ch => ch == '\\') == wrapper);
        foreach (var g in icons.GroupBy(e => flat ? string.Join("\\", e.Rel.Split('\\').Take(wrapper)) : IconSetFolder(e.Rel, wrapper), StringComparer.OrdinalIgnoreCase))
        {
            var files = g.Select(e => e.Rel).ToList();
            var desktop = DesktopIcons.Match(files);
            // One stray icon (an app's own) is not an icon pack.
            if (files.Count >= 8 || desktop.Count >= 2) c.IconSets.Add(new IconSet(SetName(g.Key, source), g.Key, files.Count, desktop));
        }

        // Cursor sets: folders of .cur/.ani that are not a theme's.
        var cursors = entries.Where(e => Path.GetExtension(e.Rel).ToLowerInvariant() is ".cur" or ".ani" && !Owned(e.Rel)).ToList();
        foreach (var g in cursors.GroupBy(e => Path.GetDirectoryName(e.Rel) ?? "", StringComparer.OrdinalIgnoreCase))
        {
            var inf = entries.FirstOrDefault(e => (Path.GetDirectoryName(e.Rel) ?? "").Equals(g.Key, StringComparison.OrdinalIgnoreCase)
                                                  && e.Rel.EndsWith(".inf", StringComparison.OrdinalIgnoreCase));
            var map = CursorSchemes.Map(g.Select(e => e.Rel).ToList(), inf is null ? null : pack.ReadText(inf));
            if (map.Count >= 5) c.CursorSets.Add(new CursorSet(SetName(g.Key, source), g.Key, map));
        }

        // Wallpapers: pictures in a wallpaper folder, or big pictures in a pack without themes. Previews are not wallpapers,
        // and neither is the picture that comes with a Photoshop or Illustrator download (a text effect, a mockup).
        var designFiles = entries.Any(e => Path.GetExtension(e.Rel).ToLowerInvariant() is ".psd" or ".ai" or ".abr" or ".atn" or ".asl" or ".eps" or ".fig" or ".sketch");
        foreach (var e in entries.Where(e => !designFiles || e.Rel.Split('\\').SkipLast(1).Any(p => Regex.IsMatch(p, @"wall|background|backdrop", RegexOptions.IgnoreCase))).Where(e => Path.GetExtension(e.Rel).ToLowerInvariant() is ".jpg" or ".jpeg" or ".png" or ".bmp" or ".webp" && !Owned(e.Rel) && !PackKit.IsKitPath(e.Rel)))
        {
            var name = Path.GetFileNameWithoutExtension(e.Rel);
            if (Regex.IsMatch(name, "preview|palette|screenshot|screen ?shot|thumb|banner|logo", RegexOptions.IgnoreCase)) continue;
            var inWallFolder = e.Rel.Split('\\').SkipLast(1).Any(p => Regex.IsMatch(p, @"wall|background|backdrop", RegexOptions.IgnoreCase));
            if (inWallFolder || (roots.Count == 0 && e.Size >= 400 * 1024)) c.Wallpapers.Add(e.Rel);
        }

        foreach (var e in entries.Where(e => IsProgram(e.Rel))) c.Programs.Add(e.Rel);

        // Its instructions, and a name and author for it.
        // Authors split them up: the main readme (sometimes just "Delta for Windows 11 by niivu.txt" at the top), then notes
        // on icons, the sidebar or Windhawk in their folders. All are read, the main one first, so every step they give is seen.
        var notes = HelpFiles(entries.Select(e => e.Rel)).Select(r => entries.First(e => e.Rel == r)).ToList();
        if (notes.Count > 0)
        {
            var texts = new List<string>();
            foreach (var n in notes)
                try { texts.Add(texts.Count == 0 ? pack.ReadText(n) : $"--- {Path.GetFileName(n.Rel)} ---\n{pack.ReadText(n)}"); } catch (Exception) { }
            if (texts.Count > 0) c.ReadmeText = string.Join("\n\n", texts);
        }
        c.Title = CleanName(source);
        if (c.Readme?.Title is { Length: > 0 and <= 70 } t && !Regex.IsMatch(t, @"^\s*by\b|:\s*$", RegexOptions.IgnoreCase) && SharesWord(t, c.Title)) c.Title = Regex.Replace(t, @"\s*[-–(]+\s*https?://\S+\)?\s*$", "").Trim('-', ' ');
        c.Author ??= ReadmeAuthor(c.Readme) ?? NameAuthor(source);
        return c;
    }

    /// <summary>The set an icon belongs to: the folder after "icons" ("ICONS\Delta POP!\Apps\x.ico" → "ICONS\Delta POP!"), else its folder.</summary>
    static string IconSetFolder(string rel, int wrapper)
    {
        var dirs = rel.Split('\\').SkipLast(1).ToArray();
        if (dirs.Length <= wrapper) return string.Join("\\", dirs);
        var take = wrapper + 1;
        // "ICONS\Delta POP!\Apps": the set is "Delta POP!", not every folder of it.
        if (Regex.IsMatch(dirs[wrapper], @"^icons?\b|icon ?packs?$", RegexOptions.IgnoreCase) && dirs.Length > take) take++;
        return string.Join("\\", dirs.Take(take));
    }

    /// <summary>How many folders every file sits in (a download is often one folder wrapping everything).</summary>
    static int Wrapper(List<PackEntry> entries)
    {
        int depth = 0;
        while (true)
        {
            var firsts = entries.Select(e => e.Rel.Split('\\')).Where(p => p.Length > depth + 1).Select(p => p[depth]).Distinct(StringComparer.OrdinalIgnoreCase).Take(2).ToList();
            if (firsts.Count != 1 || entries.Any(e => e.Rel.Split('\\').Length <= depth + 1)) return depth;
            depth++;
        }
    }

    static bool SharesWord(string a, string b)
    {
        static HashSet<string> Words(string s) => Regex.Split(s.ToLowerInvariant(), "[^a-z0-9]+").Where(w => w.Length >= 3 && !w.Any(char.IsDigit) && w is not ("for" or "the" or "windows" or "win" or "theme" or "themes" or "icons" or "icon" or "cursors" or "cursor" or "pack" or "extras" or "guide" or "installation" or "niivu" or "designs")).ToHashSet();
        return Words(a).Overlaps(Words(b));
    }

    /// <summary>A set's name: its folder's, unless that only says what it is ("Cursors", "Icons"); then the pack's.</summary>
    static string SetName(string folder, string source)
    {
        var name = Path.GetFileName(folder);
        return folder.Length == 0 || Regex.IsMatch(name, @"^(cursors?|pointers?|icons?|icon ?pack|set|files|aero|windows)$", RegexOptions.IgnoreCase) ? CleanName(source) : name;
    }

    /// <summary>"pop_for_windows_11_by_niivu_dndxrw8.zip" → "Pop for windows 11 by niivu".</summary>
    public static string CleanName(string source)
    {
        var name = Directory.Exists(source) ? Path.GetFileName(source.TrimEnd('\\')) : Path.GetFileNameWithoutExtension(source);
        name = Regex.Replace(name, @"_d[a-z0-9]{6,7}$", "");            // DeviantArt's id on downloads
        name = Regex.Replace(name, @"[_]+", " ").Trim();
        return name.Length == 0 ? "Pack" : char.ToUpper(name[0]) + name[1..];
    }

    static string? NameAuthor(string source)
    {
        var m = Regex.Match(Path.GetFileName(source.TrimEnd('\\')), @"(?:^|[_\s\-])by[_\s\-]+([A-Za-z0-9]+)", RegexOptions.IgnoreCase);
        return m.Success ? m.Groups[1].Value : null;
    }

    static string? ReadmeAuthor(PackReadme? r) =>
        r?.Credits.FirstOrDefault(c => Regex.IsMatch(c.Role, "design|port|theme|author|made", RegexOptions.IgnoreCase))?.Author;

    /// <summary>
    /// Packs in a folder: archives, extracted pack folders and loose skins, fonts or Windows theme packs at its top, each
    /// read for what it holds, and the loose wallpapers, icons, pointers and .theme files at its top, each kind as one
    /// group. Only lists; nothing is installed.
    /// </summary>
    public static List<PackContents> Find(string folder, WindowsRelease? running, CancellationToken ct = default)
    {
        var found = new List<PackContents>();
        if (!Directory.Exists(folder)) return found;
        IEnumerable<string> items;
        try { items = Directory.EnumerateFileSystemEntries(folder).ToList(); } catch (Exception) { return found; }
        // The app's own folders (kept wallpapers and icons, its settings) are not downloads.
        string[] own = [Wallpapers.Folder, Settings.Folder];
        items = items.Where(i => !own.Any(o => string.Equals(Path.GetFullPath(i).TrimEnd('\\'), Path.GetFullPath(o).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase)));
        try { found.AddRange(LooseGroups(folder, items, running, ct)); }
        catch (OperationCanceledException) { throw; }
        catch (Exception) { }
        foreach (var item in items)
        {
            ct.ThrowIfCancellationRequested();
            try
            {
                var ext = Path.GetExtension(item).ToLowerInvariant();
                if (ext is ".themepack" or ".deskthemepack")
                {
                    found.Add(new PackContents { Source = item, Title = Path.GetFileNameWithoutExtension(item), Themes = { Path.GetFileNameWithoutExtension(item) } });
                    continue;
                }
                if (!PackArchive.CanOpen(item) && ext is not (".rmskin" or ".ttf" or ".otf")) continue;
                if (ext is ".rmskin" or ".ttf" or ".otf")
                {
                    var loose = new PackContents { Source = item, Title = Path.GetFileNameWithoutExtension(item), Kit = new PackKit { Root = folder } };
                    loose.Kit.Add(Path.GetFileName(item), item, () => "");
                    found.Add(loose);
                    continue;
                }
                if (Directory.Exists(item) && Size(item) > 4L * 1024 * 1024 * 1024) continue; // not a pack: too big to read
                var c = Inspect(item, running);
                // An app or game folder with some pictures in it is not a pack.
                var toolParts = c.Kit.SabStyles.Count + c.Kit.Mods.Count > 0 || c.Kit.IconTheme is not null || c.Kit.Xoblite is not null;
                // The tools' own downloads (xoblite's, say) are apps, not packs: Theme Exchange installs those itself.
                if (c.Programs.Any(p => Regex.IsMatch(Path.GetFileName(p), @"^(blackbox|xoblite|startallback|windhawk|rainmeter)\b.*\.exe$", RegexOptions.IgnoreCase))) continue;
                if (c.Programs.Count >= 3 && c.Themes.Count == 0 && !toolParts && c.CursorSets.Count == 0 && c.IconSets.Count == 0) continue;
                if (!c.IsEmpty) found.Add(c);
            }
            catch (Exception) { } // unreadable or damaged: skipped
        }
        // "x.zip" and the "x" folder it was extracted to: the download is listed once.
        static string Base(string p) => Regex.Replace(Path.GetFileNameWithoutExtension(p.TrimEnd('\\')).ToLowerInvariant(), @"(_unzipped|_temp| \(\d+\))$", "");
        var zips = found.Where(c => File.Exists(c.Source)).Select(c => Base(c.Source)).ToHashSet();
        found.RemoveAll(c => Directory.Exists(c.Source) && zips.Contains(Base(c.Source)));
        return found;
    }

    static long Size(string dir)
    {
        long total = 0;
        try { foreach (var f in Directory.EnumerateFiles(dir, "*", SearchOption.AllDirectories)) { total += new FileInfo(f).Length; if (total > 4L * 1024 * 1024 * 1024) break; } }
        catch (Exception) { }
        return total;
    }
}
