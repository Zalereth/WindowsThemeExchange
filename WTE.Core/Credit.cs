using System.Text.Json;
using System.Text.Json.Serialization;

namespace WTE.Core;

/// <summary>Who made a theme and where it is published (its page, for downloads, comments and favourites).</summary>
public sealed record Credit(string Author, string? Url = null, string? Title = null, string? AuthorUrl = null, string? Site = null)
{
    /// <summary>"DeviantArt", "GitHub" or the site's host name; null without a link.</summary>
    [JsonIgnore]
    public string? SiteName => Site ?? SiteOf(Url);

    /// <summary>The author's page, or a DeviantArt search for their name.</summary>
    [JsonIgnore]
    public string ProfileOrSearch => AuthorUrl ?? $"https://www.deviantart.com/search?q={Uri.EscapeDataString(Author)}";

    /// <summary>
    /// The credit for a DeviantArt post page ("https://www.deviantart.com/niivu/art/Delta-1166434583"), with its title
    /// from the page title ("Delta by niivu on DeviantArt"). Null for other pages.
    /// </summary>
    public static Credit? FromDeviantArtPage(string? url, string? pageTitle)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        if (!(u.Host.Equals("www.deviantart.com", StringComparison.OrdinalIgnoreCase) || u.Host.Equals("deviantart.com", StringComparison.OrdinalIgnoreCase))) return null;
        var parts = u.AbsolutePath.Trim('/').Split('/');
        if (parts.Length < 3 || !parts[1].Equals("art", StringComparison.OrdinalIgnoreCase)) return null;
        var author = Uri.UnescapeDataString(parts[0]);
        string? title = pageTitle?.Trim();
        if (title is not null)
        {
            var suffix = $" by {author} on DeviantArt";
            if (title.EndsWith(suffix, StringComparison.OrdinalIgnoreCase)) title = title[..^suffix.Length];
            else if (title.EndsWith(" on DeviantArt", StringComparison.OrdinalIgnoreCase)) title = title[..^" on DeviantArt".Length];
            if (title.Length == 0) title = null;
        }
        title ??= System.Text.RegularExpressions.Regex.Replace(parts[2], @"-\d+$", "").Replace('-', ' ');
        var clean = $"https://www.deviantart.com/{parts[0]}/art/{parts[2]}";
        return new Credit(author, clean, title, $"https://www.deviantart.com/{parts[0]}", "DeviantArt");
    }

    /// <summary>
    /// The credit for a GitHub repository page or any page inside it ("https://github.com/owner/repo/releases"): the owner
    /// is the author and the repository is the theme's page. Null for other pages.
    /// </summary>
    public static Credit? FromGitHubPage(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        if (!(u.Host.Equals("github.com", StringComparison.OrdinalIgnoreCase) || u.Host.Equals("www.github.com", StringComparison.OrdinalIgnoreCase))) return null;
        var parts = u.AbsolutePath.Trim('/').Split('/');
        string[] notOwners = ["search", "topics", "orgs", "settings", "marketplace", "explore", "login", "features", "sponsors", "trending", "collections"];
        if (parts.Length < 2 || parts[0].Length == 0 || parts[1].Length == 0 || notOwners.Contains(parts[0], StringComparer.OrdinalIgnoreCase)) return null;
        var owner = Uri.UnescapeDataString(parts[0]);
        var repo = Uri.UnescapeDataString(parts[1]);
        return new Credit(owner, $"https://github.com/{parts[0]}/{parts[1]}", repo, $"https://github.com/{parts[0]}", "GitHub");
    }

    /// <summary>The credit for the page a download started from, on any site WTE knows. Null when the page does not say.</summary>
    public static Credit? FromPage(string? url, string? pageTitle) => FromDeviantArtPage(url, pageTitle) ?? FromGitHubPage(url);

    /// <summary>
    /// Whether a theme seen on a site (its title) and a pack being installed (its folder and theme names) are likely the same
    /// work: a word of 3 letters or more in common, ignoring words every theme has ("windows", "theme", "11"…).
    /// </summary>
    public static bool SameWork(string? title, IEnumerable<string> names)
    {
        static HashSet<string> Words(string s) => System.Text.RegularExpressions.Regex.Matches(s.ToLowerInvariant(), "[a-z0-9]+")
            .Select(m => m.Value).Where(w => w.Length >= 3 && !Common.Contains(w)).ToHashSet();
        if (string.IsNullOrWhiteSpace(title)) return false;
        var t = Words(title);
        return names.Any(n => Words(n).Overlaps(t));
    }

    static readonly HashSet<string> Common = ["windows", "win", "theme", "themes", "for", "the", "and", "pack", "dark", "light", "style", "styles", "visual", "msstyles", "by"];

    /// <summary>"NIIVU (https://www.deviantart.com/niivu)" as theme files sometimes give it: the name, and the link apart.</summary>
    public static (string Name, string? Url) SplitAuthor(string author)
    {
        var m = System.Text.RegularExpressions.Regex.Match(author, @"^\s*(.*?)\s*[\(\[<]?\s*(https?://[^\s\)\]>]+)\s*[\)\]>]?\s*$");
        return m.Success && m.Groups[1].Value.Length > 0 ? (m.Groups[1].Value.Trim(' ', '-', ':', '|'), m.Groups[2].Value) : (author.Trim(), null);
    }

    public static string? SiteOf(string? url)
    {
        if (url is null || !Uri.TryCreate(url, UriKind.Absolute, out var u)) return null;
        var host = u.Host.StartsWith("www.") ? u.Host[4..] : u.Host;
        return host.Contains("deviantart.") ? "DeviantArt" : host.Contains("github.") ? "GitHub" : host;
    }

    /// <summary>Only web links are opened from credits (never files or other schemes).</summary>
    public static bool IsWebLink(string? url) =>
        url is not null && Uri.TryCreate(url, UriKind.Absolute, out var u) && (u.Scheme == Uri.UriSchemeHttps || u.Scheme == Uri.UriSchemeHttp);
}

/// <summary>
/// The credits the user recorded, kept in %LocalAppData%\WTE\credits.json. Aftermarket families are keyed by their style
/// folder ("style:Delta"), other themes by file name ("theme:Glow"). Also holds the theme last opened from Discover, so the
/// next import can be credited to it.
/// </summary>
public sealed class CreditStore
{
    public static string DefaultPath => Path.Combine(Settings.Folder, "credits.json");

    public Dictionary<string, Credit> Credits { get; set; } = new(StringComparer.OrdinalIgnoreCase);
    public Credit? Pending { get; set; }
    public DateTime? PendingAt { get; set; }

    [JsonIgnore] public string FilePath { get; private set; } = DefaultPath;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static CreditStore Load(string? path = null)
    {
        path ??= DefaultPath;
        CreditStore s;
        try { s = File.Exists(path) ? JsonSerializer.Deserialize<CreditStore>(File.ReadAllText(path), Json) ?? new() : new(); }
        catch (Exception) { s = new(); }
        s.Credits = new(s.Credits, StringComparer.OrdinalIgnoreCase);
        s.FilePath = path;
        return s;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }

    public static string KeyForStyle(string styleFolder) => "style:" + styleFolder;
    public static string KeyForTheme(string themePath) => "theme:" + Path.GetFileNameWithoutExtension(themePath);
    public static string KeyFor(ThemeFamily f) =>
        f.Source == ThemeSource.Aftermarket && f.Variants[0].StyleFamily is { } folder ? KeyForStyle(folder) : KeyForTheme(f.Variants[0].Path);

    /// <summary>The recorded credit, else what the theme file says about its author.</summary>
    public Credit? For(ThemeFamily f)
    {
        if (Credits.TryGetValue(KeyFor(f), out var c)) return c;
        var t = f.Variants.FirstOrDefault(v => v.Author is not null);
        if (t is null) return null;
        var (name, link) = Credit.SplitAuthor(t.Author!);
        return new Credit(name, Credit.IsWebLink(t.SourceUrl) ? t.SourceUrl : link, AuthorUrl: link);
    }

    public void Set(string key, Credit? c)
    {
        if (c is null || string.IsNullOrWhiteSpace(c.Author)) Credits.Remove(key);
        else Credits[key] = c with { Author = c.Author.Trim(), Url = Clean(c.Url), AuthorUrl = Clean(c.AuthorUrl) };
    }

    static string? Clean(string? url) => Credit.IsWebLink(url?.Trim()) ? url!.Trim() : null;

    /// <summary>The theme last opened from Discover, if that was within a day (the download it led to is likely the next import).</summary>
    public Credit? RecentPending(DateTime now) =>
        Pending is not null && PendingAt is { } at && now - at < TimeSpan.FromDays(1) ? Pending : null;

    public void SetPending(Credit c, DateTime now) { Pending = c; PendingAt = now; }
    public void ClearPending() { Pending = null; PendingAt = null; }
}
