using System.Text.Json;

namespace WTE.Core;

/// <summary>What removing a theme deletes: its .theme files, and the folders only it uses.</summary>
public sealed record RemovalPlan(IReadOnlyList<string> Files, IReadOnlyList<string> Folders)
{
    /// <summary>Something is under Windows' themes folder (administrator rights needed).</summary>
    public bool NeedsAdmin(string systemThemes) =>
        Files.Concat(Folders).Any(p => ThemeRemover.IsUnder(p, systemThemes));

    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this));
    public static RemovalPlan Load(string path) => JsonSerializer.Deserialize<RemovalPlan>(File.ReadAllText(path))!;
}

/// <summary>Removes installed themes. Never touches Windows' own themes, and never deletes outside the themes folders.</summary>
public static class ThemeRemover
{
    /// <summary>Windows' own style folder: never removed.</summary>
    const string WindowsStyleFolder = "aero";

    public static bool IsUnder(string path, string root)
    {
        var full = Path.GetFullPath(path).TrimEnd('\\');
        var r = Path.GetFullPath(root).TrimEnd('\\');
        return full.StartsWith(r + "\\", StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>What to delete for <paramref name="family"/>. <paramref name="all"/> is every theme on the PC (for shared folders).</summary>
    public static RemovalPlan Plan(ThemeFamily family, IEnumerable<ThemeFile> all, string systemThemes, string userThemes)
    {
        if (family.Source == ThemeSource.Windows) return new([], []);
        var files = family.Variants.Select(v => v.Path).ToList();
        var others = all.Where(t => !files.Contains(t.Path, StringComparer.OrdinalIgnoreCase)).ToList();
        var folders = new List<string>();

        void AddFolder(string? dir)
        {
            if (dir is null || !Directory.Exists(dir)) return;
            var root = IsUnder(dir, systemThemes) ? systemThemes : IsUnder(dir, userThemes) ? userThemes : null;
            if (root is null) return;
            // The top folder under the themes folder ("Themes\Delta", not "Themes\Delta\Wallpapers").
            var rel = Path.GetRelativePath(root, dir).Split('\\')[0];
            var top = Path.Combine(root, rel);
            if (rel.Equals(WindowsStyleFolder, StringComparison.OrdinalIgnoreCase) || rel.Equals("WTE", StringComparison.OrdinalIgnoreCase) && root == userThemes && dir.Equals(top, StringComparison.OrdinalIgnoreCase)) return;
            if (rel.Equals("WTE", StringComparison.OrdinalIgnoreCase)) top = dir; // a theme's own assets folder, WTE\<name>
            if (folders.Contains(top, StringComparer.OrdinalIgnoreCase)) return;
            // Keep a folder another theme still uses.
            if (others.Any(o => Uses(o, top))) return;
            folders.Add(top);
        }

        foreach (var v in family.Variants)
        {
            if (v.VisualStyle is { } style) AddFolder(Path.GetDirectoryName(style));
            if (v.Wallpaper is { } wall) AddFolder(Path.GetDirectoryName(wall));
            // Packs Windows installed live in a folder of their own beside the .theme file.
            var own = Path.GetDirectoryName(v.Path);
            if (own is not null && IsUnder(own, userThemes)) AddFolder(own);
        }
        return new(files, folders);
    }

    static bool Uses(ThemeFile t, string folder) =>
        new[] { t.VisualStyle, t.Wallpaper, t.Path }.Any(p => p is not null && IsUnder(p, folder));

    /// <summary>Deletes what the plan lists, staying inside the themes folders. Returns the number of items deleted.</summary>
    public static int Execute(RemovalPlan plan, string systemThemes, string userThemes)
    {
        bool Allowed(string p) =>
            (IsUnder(p, systemThemes) || IsUnder(p, userThemes))
            && !IsUnder(p, Path.Combine(systemThemes, WindowsStyleFolder))
            && !Path.GetFileName(p).Equals(WindowsStyleFolder, StringComparison.OrdinalIgnoreCase);
        int n = 0;
        foreach (var f in plan.Files.Where(f => Allowed(f) && f.EndsWith(".theme", StringComparison.OrdinalIgnoreCase) && File.Exists(f)))
        {
            File.Delete(f);
            n++;
        }
        foreach (var d in plan.Folders.Where(d => Allowed(d) && Directory.Exists(d)))
        {
            Directory.Delete(d, recursive: true);
            n++;
        }
        return n;
    }
}
