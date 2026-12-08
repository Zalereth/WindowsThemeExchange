using System.IO.Compression;

namespace WTE.Core;

/// <summary>What <see cref="ThemePack.Stage"/> found in a pack and copied to the staging folder.</summary>
/// <param name="Release">The Windows release of the version picked, when the pack holds one per release.</param>
/// <param name="Offered">Every release the pack has a version for.</param>
public sealed record StagedPack(string Folder, IReadOnlyList<string> Themes, WindowsRelease? Release, IReadOnlyList<WindowsRelease> Offered, int Files, int Skipped)
{
    /// <summary>The style folders it installs ("Delta"): the keys its credit is recorded under.</summary>
    public IReadOnlyList<string> StyleFolders { get; init; } = [];
    /// <summary>The credit written inside the pack (by its author, or by Theme Exchange when it was exported), if any.</summary>
    public Credit? Credit { get; init; }
    /// <summary>The author's instructions (README and credits text files), read but never installed. Null when there are none.</summary>
    public string? Readme { get; init; }
    /// <summary>The other parts of the theme the pack carries, copied aside: fonts (.ttf, .otf) and Rainmeter skins (.rmskin).</summary>
    public IReadOnlyList<string> Extras { get; init; } = [];
    /// <summary>The pack's parts for other tools (StartAllBack, Windhawk, xoblite, skins, fonts), kept aside with their folders. Null when none.</summary>
    public string? KitFolder { get; init; }

    public string Describe(WindowsRelease? running)
    {
        var s = $"{Themes.Count} theme{(Themes.Count == 1 ? "" : "s")}";
        if (Release is not null)
        {
            s += $", the {Release.Name} version";
            var fit = Compatibility.Check(Release, running);
            if (fit is Fit.Older or Fit.Newer)
                s += $" (the pack has none for {running?.Name}; offered: {string.Join(", ", Offered.Select(r => r.Name))})";
        }
        if (Skipped > 0) s += $"; skipped {Skipped} file{(Skipped == 1 ? "" : "s")} that are not theme files";
        return s;
    }
}

/// <summary>
/// Theme packs: a .zip or folder laid out the way Windows wants it — .theme files with the folders they use beside them
/// ("Delta - Dark.theme" and "Delta\Delta - Dark.msstyles") — which install into C:\Windows\Resources\Themes.
/// Aftermarket packs often hold one such set per Windows release ("22H2-23H2\Themes", "24H2\Themes"): the one that
/// fits this PC is picked.
/// </summary>
public static class ThemePack
{
    /// <summary>The only kinds of file copied out of a pack. A pack never needs a program, script or system DLL.</summary>
    public static readonly HashSet<string> AllowedExtensions = new(StringComparer.OrdinalIgnoreCase)
    {
        ".theme", ".msstyles", ".mui", ".png", ".jpg", ".jpeg", ".bmp", ".gif", ".webp", ".tif", ".tiff",
        ".cur", ".ani", ".ico", ".wav",
    };

    public static bool IsAllowed(string path) => AllowedExtensions.Contains(Path.GetExtension(path));

    /// <summary>A pack Windows itself installs when opened.</summary>
    /// <summary>Archives Import can open.</summary>
    public static bool IsArchive(string path) => Path.GetExtension(path).ToLowerInvariant() is ".zip" or ".7z" or ".rar";

    public static bool IsWindowsPack(string path) =>
        Path.GetExtension(path).ToLowerInvariant() is ".themepack" or ".deskthemepack";

    /// <summary>Copies the right parts of a pack (a .zip or a folder) to a new folder under <paramref name="stagingRoot"/>.</summary>
    public static StagedPack Stage(string source, string stagingRoot, WindowsRelease? running)
    {
        var entries = new List<(string Rel, Func<Stream> Open)>();
        ZipArchive? zip = null;
        SharpCompress.Archives.IArchive? archive = null;
        try
        {
            if (Directory.Exists(source))
            {
                foreach (var f in Directory.EnumerateFiles(source, "*", SearchOption.AllDirectories))
                    entries.Add((Path.GetRelativePath(source, f), () => File.OpenRead(f)));
            }
            else if (Path.GetExtension(source).Equals(".zip", StringComparison.OrdinalIgnoreCase))
            {
                zip = ZipFile.OpenRead(source);
                foreach (var e in zip.Entries)
                {
                    if (e.FullName.EndsWith('/') || e.FullName.EndsWith('\\')) continue;
                    var entry = e;
                    entries.Add((e.FullName.Replace('/', '\\'), () => entry.Open()));
                }
            }
            else if (Path.GetExtension(source).ToLowerInvariant() is ".7z" or ".rar")
            {
                archive = SharpCompress.Archives.ArchiveFactory.OpenArchive(source);
                foreach (var e in archive.Entries)
                {
                    if (e.IsDirectory || e.Key is null) continue;
                    var entry = e;
                    entries.Add((e.Key.Replace('/', '\\'), () => entry.OpenEntryStream()));
                }
            }
            else throw new InvalidDataException("Choose a .zip, .7z or .rar file, or a folder.");

            return StageEntries(entries, stagingRoot, running);
        }
        finally { zip?.Dispose(); archive?.Dispose(); }
    }

    static StagedPack StageEntries(List<(string Rel, Func<Stream> Open)> entries, string stagingRoot, WindowsRelease? running)
    {
        // Never write outside the staging folder: drop rooted paths and any ".." part.
        var safe = entries.Where(e => !Path.IsPathRooted(e.Rel) && !e.Rel.Split('\\').Any(p => p == "..")).ToList();

        var roots = safe.Where(e => e.Rel.EndsWith(".theme", StringComparison.OrdinalIgnoreCase))
            .Select(e => Path.GetDirectoryName(e.Rel) ?? "").Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (roots.Count == 0) throw new InvalidDataException("No .theme file in it. A theme pack has .theme files beside the folders they use.");

        var tagged = roots.Select(r => (Root: r, Release: WindowsRelease.FindIn(r))).ToList();
        var offered = tagged.Where(t => t.Release is not null).Select(t => t.Release!).DistinctBy(r => r.Name).OrderBy(r => r.Build).ToList();
        WindowsRelease? picked = null;
        if (offered.Count > 0)
        {
            picked = Best(offered, running);
            roots = tagged.Where(t => t.Release?.Name == picked.Name).Select(t => t.Root).ToList();
        }

        var folder = Path.Combine(stagingRoot, Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        int files = 0, skipped = 0;
        var themes = new List<string>();
        foreach (var root in roots)
        {
            var prefix = root.Length == 0 ? "" : root + "\\";
            foreach (var e in safe.Where(e => e.Rel.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)))
            {
                var rel = e.Rel[prefix.Length..];
                if (!IsAllowed(rel)) { skipped++; continue; }
                var dest = Path.GetFullPath(Path.Combine(folder, rel));
                if (!dest.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)) { skipped++; continue; }
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                using (var src = e.Open())
                using (var dst = File.Create(dest)) src.CopyTo(dst);
                files++;
                if (!rel.Contains('\\') && rel.EndsWith(".theme", StringComparison.OrdinalIgnoreCase))
                    themes.Add(Path.GetFileNameWithoutExtension(rel));
            }
        }
        var styleFolders = Directory.EnumerateDirectories(folder)
            .Where(d => Directory.EnumerateFiles(d, "*.msstyles").Any()).Select(Path.GetFileName).OfType<string>().ToList();
        Credit? credit = null;
        foreach (var t in Directory.EnumerateFiles(folder, "*.theme"))
        {
            ThemeFile tf;
            try { tf = ThemeFile.Load(t); } catch (Exception) { continue; }
            if (tf.Author is null) continue;
            credit = new Credit(tf.Author, Credit.IsWebLink(tf.SourceUrl) ? tf.SourceUrl : null);
            if (credit.Url is not null) break;
        }
        return new StagedPack(folder, themes, picked, offered, files, skipped)
        {
            StyleFolders = styleFolders, Credit = credit, Readme = ReadInstructions(safe), Extras = CopyExtras(safe, folder + "-extras"), KitFolder = CopyKit(safe, folder + "-kit"),
        };
    }

    /// <summary>Fonts and Rainmeter skins anywhere in the pack: kept aside for the app to install after the theme.</summary>
    public static readonly HashSet<string> ExtraExtensions = new(StringComparer.OrdinalIgnoreCase) { ".ttf", ".otf", ".rmskin" };

    static string? CopyKit(List<(string Rel, Func<Stream> Open)> entries, string dest)
    {
        var kit = entries.Where(e => PackKit.IsKitPath(e.Rel)).ToList();
        if (kit.Count == 0) return null;
        foreach (var e in kit)
        {
            var target = Path.GetFullPath(Path.Combine(dest, e.Rel));
            if (!target.StartsWith(dest + "\\", StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            using var s = e.Open();
            using var d = File.Create(target);
            s.CopyTo(d);
        }
        return dest;
    }

    static List<string> CopyExtras(List<(string Rel, Func<Stream> Open)> entries, string dest)
    {
        var copied = new List<string>();
        foreach (var e in entries.Where(e => ExtraExtensions.Contains(Path.GetExtension(e.Rel))).Take(200))
        {
            Directory.CreateDirectory(dest);
            var target = Path.Combine(dest, Path.GetFileName(e.Rel));
            if (File.Exists(target)) continue; // the same font in two release folders
            using (var s = e.Open())
            using (var d = File.Create(target)) s.CopyTo(d);
            copied.Add(target);
        }
        return copied;
    }

    /// <summary>
    /// The pack's instructions: text files named like a README, credits or install notes, README first, as one text.
    /// </summary>
    static string? ReadInstructions(List<(string Rel, Func<Stream> Open)> entries)
    {
        var notes = PackInspector.HelpFiles(entries.Select(e => e.Rel)).Select(r => entries.First(e => e.Rel == r)).ToList();
        if (notes.Count == 0) return null;
        var text = new System.Text.StringBuilder();
        foreach (var e in notes)
        {
            using var s = e.Open();
            using var r = new StreamReader(s, detectEncodingFromByteOrderMarks: true);
            var buffer = new char[128 * 1024];
            var n = r.ReadBlock(buffer, 0, buffer.Length);
            if (text.Length > 0) text.Append($"\n\n--- {Path.GetFileName(e.Rel)} ---\n");
            text.Append(buffer, 0, n);
        }
        return text.ToString();
    }

    /// <summary>The release to use: this PC's, else one from the same family, else the newest older one, else the oldest.</summary>
    public static WindowsRelease Best(IReadOnlyList<WindowsRelease> offered, WindowsRelease? running)
    {
        if (running is null) return offered.MaxBy(r => r.Build)!;
        return offered.FirstOrDefault(r => r.Name == running.Name)
            ?? offered.Where(r => r.Family == running.Family).MaxBy(r => r.Build)
            ?? offered.Where(r => r.Build < running.Build).MaxBy(r => r.Build)
            ?? offered.MinBy(r => r.Build)!;
    }

    /// <summary>Copies a staged pack into <paramref name="themesDir"/> (Windows' themes folder; needs admin rights).</summary>
    public static int Install(string stagedFolder, string themesDir)
    {
        var root = Path.GetFullPath(stagedFolder);
        var dest = Path.GetFullPath(themesDir);
        int n = 0;
        foreach (var f in Directory.EnumerateFiles(root, "*", SearchOption.AllDirectories))
        {
            if (!IsAllowed(f)) continue;
            var target = Path.GetFullPath(Path.Combine(dest, Path.GetRelativePath(root, f)));
            if (!target.StartsWith(dest + "\\", StringComparison.OrdinalIgnoreCase)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            File.Copy(f, target, overwrite: true);
            n++;
        }
        return n;
    }
}
