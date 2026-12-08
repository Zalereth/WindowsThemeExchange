namespace WTE.Core;

/// <summary>What to look for.</summary>
public enum FindKind { Themes, Cursors, Icons, Wallpapers }

/// <summary>
/// A site that hosts theming work published by its own authors. Sites that re-upload other people's themes are left out on
/// purpose: they give no credit and often resell paid themes.
/// </summary>
public sealed record ThemeSite(string Name, string About, IReadOnlyList<FindKind> Kinds)
{
    public bool Has(FindKind kind) => Kinds.Contains(kind);
}

public static class ThemeSites
{
    public static readonly ThemeSite DeviantArt = new("DeviantArt", "Where most Windows theme authors publish",
        [FindKind.Themes, FindKind.Cursors, FindKind.Icons, FindKind.Wallpapers]);
    public static readonly ThemeSite GitHub = new("GitHub", "Open-source styles, cursors and icon packs",
        [FindKind.Themes, FindKind.Cursors, FindKind.Icons]);
    public static readonly ThemeSite Wallhaven = new("Wallhaven", "High-resolution wallpapers, safe for work only",
        [FindKind.Wallpapers]);

    public static IReadOnlyList<ThemeSite> All { get; } = [DeviantArt, GitHub, Wallhaven];

    /// <summary>The sites with <paramref name="kind"/>, the best one for it first.</summary>
    public static IEnumerable<ThemeSite> For(FindKind kind) =>
        All.Where(s => s.Has(kind)).OrderByDescending(s => kind == FindKind.Wallpapers && s == Wallhaven);

    /// <summary>The words added to a search so it finds the right kind of thing on <paramref name="site"/>.</summary>
    static string Terms(ThemeSite site, FindKind kind) => (site.Name, kind) switch
    {
        ("GitHub", FindKind.Themes) => "msstyles",
        ("GitHub", FindKind.Cursors) => "windows cursors",
        ("GitHub", FindKind.Icons) => "windows icon pack",
        (_, FindKind.Themes) => "windows 11 theme",
        (_, FindKind.Cursors) => "windows cursors",
        (_, FindKind.Icons) => "windows icons",
        ("Wallhaven", FindKind.Wallpapers) => "",
        _ => "wallpaper",
    };

    /// <summary>The search page for <paramref name="query"/> (may be empty: then the site's best of that kind).</summary>
    public static string SearchUrl(ThemeSite site, FindKind kind, string? query)
    {
        var q = (query ?? "").Trim();
        var full = string.Join(' ', new[] { Terms(site, kind), q }.Where(s => s.Length > 0));
        var e = Uri.EscapeDataString(full);
        return site.Name switch
        {
            "GitHub" => $"https://github.com/search?q={e}&type=repositories&s=stars",
            "Wallhaven" => q.Length == 0
                ? "https://wallhaven.cc/toplist?purity=100&categories=110"
                : $"https://wallhaven.cc/search?q={Uri.EscapeDataString(q)}&purity=100&categories=110&sorting=relevance",
            _ => q.Length == 0 && kind == FindKind.Themes
                ? "https://www.deviantart.com/tag/windows11theme"
                : $"https://www.deviantart.com/search?q={e}",
        };
    }
}
