namespace WTE.Core;

/// <summary>A set of themes that share a visual style folder ("Delta": Dark, Day, Night...), or one theme on its own.</summary>
public sealed record ThemeFamily(string Name, ThemeSource Source, IReadOnlyList<ThemeFile> Variants);

/// <summary>A visual style (.msstyles) installed on this PC.</summary>
public sealed record InstalledStyle(string Path, string Family, string Name)
{
    public bool IsWindows => ThemeFile.IsWindowsStyle(Path);
    public override string ToString() => IsWindows ? $"Windows · {Name}" : $"{Family} · {Name}";
}

/// <summary>Finds the themes on this PC: Windows' own, aftermarket ones, and the ones the user made or saved.</summary>
public static class ThemeLibrary
{
    /// <summary>Where Windows keeps shared themes (and where aftermarket themes are installed).</summary>
    public static string SystemThemes => Path.Combine(ThemeFile.ResourceDir, "Themes");

    /// <summary>Where Windows keeps the user's own themes (no admin rights needed to write here).</summary>
    public static string UserThemes =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Themes");

    public static IEnumerable<string> Folders()
    {
        yield return SystemThemes;
        yield return UserThemes;
    }

    /// <summary>Every readable .theme file in <paramref name="folders"/> (default: Windows' folders), by name.</summary>
    public static List<ThemeFile> Scan(IEnumerable<string>? folders = null)
    {
        var list = new List<ThemeFile>();
        foreach (var dir in folders ?? Folders())
        {
            if (!Directory.Exists(dir)) continue;
            // Windows installs .themepack files into a folder of their own under the user's themes folder.
            var files = Directory.EnumerateFiles(dir, "*.theme", SearchOption.TopDirectoryOnly);
            if (string.Equals(dir, UserThemes, StringComparison.OrdinalIgnoreCase))
                files = files.Concat(SafeDirs(dir).SelectMany(d => { try { return Directory.EnumerateFiles(d, "*.theme").ToList(); } catch (Exception) { return []; } }));
            foreach (var f in files)
            {
                try { list.Add(ThemeFile.Load(f)); } catch (IOException) { } catch (UnauthorizedAccessException) { }
            }
        }
        return list.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    public static ThemeSource SourceOf(ThemeFile t) =>
        t.IsAftermarket ? ThemeSource.Aftermarket
        : t.MadeWithWte || t.Path.StartsWith(UserThemes, StringComparison.OrdinalIgnoreCase) ? ThemeSource.Mine
        : ThemeSource.Windows;

    /// <summary>Groups aftermarket themes by their style folder; every other theme is its own family.</summary>
    public static List<ThemeFamily> Families(IEnumerable<ThemeFile> themes)
    {
        var result = new List<ThemeFamily>();
        foreach (var g in themes.GroupBy(t => SourceOf(t) == ThemeSource.Aftermarket ? "\0" + t.StyleFamily : "\u0001" + t.Path,
                     StringComparer.OrdinalIgnoreCase))
        {
            var first = g.First();
            var source = SourceOf(first);
            var name = source == ThemeSource.Aftermarket ? first.StyleFamily ?? first.Name : first.Name;
            result.Add(new ThemeFamily(name, source, g.OrderBy(t => t.Name, StringComparer.CurrentCultureIgnoreCase).ToList()));
        }
        return result.OrderBy(f => f.Source == ThemeSource.Windows).ThenBy(f => f.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    /// <summary>A variant's short name inside its family: "Delta - Dark NA" in "Delta" is "Dark NA".</summary>
    public static string VariantName(string family, ThemeFile t)
    {
        var n = t.Name;
        if (n.StartsWith(family, StringComparison.OrdinalIgnoreCase) && n.Length > family.Length)
        {
            var rest = n[family.Length..].TrimStart(' ', '-', '–', '_');
            if (rest.Length > 0) return rest;
        }
        return n;
    }

    /// <summary>Every visual style under Resources\Themes: Windows' own first, then aftermarket ones by folder.</summary>
    public static List<InstalledStyle> Styles(string? root = null)
    {
        root ??= SystemThemes;
        var list = new List<InstalledStyle>();
        if (!Directory.Exists(root)) return list;
        foreach (var dir in SafeDirs(root))
        {
            IEnumerable<string> files;
            try { files = Directory.EnumerateFiles(dir, "*.msstyles").ToList(); } catch (Exception) { continue; }
            foreach (var f in files)
                list.Add(new InstalledStyle(f, Path.GetFileName(dir), Path.GetFileNameWithoutExtension(f)));
        }
        return list.OrderBy(s => !s.IsWindows).ThenBy(s => s.Family, StringComparer.CurrentCultureIgnoreCase)
            .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase).ToList();
    }

    static IEnumerable<string> SafeDirs(string root)
    {
        try { return Directory.EnumerateDirectories(root).ToList(); } catch (Exception) { return []; }
    }
}
