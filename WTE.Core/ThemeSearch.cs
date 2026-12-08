using System.Net;
using System.Net.Http.Headers;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace WTE.Core;

/// <summary>What a search result offers: a pack to install, a picture to use, or only a page to look at.</summary>
public enum FindAction { Open, Get, Use }

/// <summary>One search result: a theme, cursor set, icon pack or wallpaper on the site its author published it on.</summary>
/// <param name="Repo">GitHub "owner/repo", for finding its download.</param>
/// <param name="File">A wallpaper's full-size picture.</param>
/// <param name="Score">Stars on GitHub, favourites elsewhere.</param>
/// <param name="Avatar">The author's picture, shown when the preview cannot be loaded.</param>
public sealed record Find(
    string Site, string Title, string Author, string Url, string? AuthorUrl, string? Thumb, string? Blurb,
    int? Score, FindAction Action, string? Repo = null, string? File = null, string? Avatar = null)
{
    /// <summary>The credit that goes with whatever is installed from it.</summary>
    public Credit Credit => new(Author, Url, Title, AuthorUrl, Site);
}

/// <summary>What one search found, and a line for each site that could not be searched.</summary>
public sealed record FindResults(IReadOnlyList<Find> Items, IReadOnlyList<string> Notes, IReadOnlyList<ThemeSite> Searched);

/// <summary>
/// Building searches and reading results from the sites' own public APIs (GitHub, Wallhaven, and DeviantArt when the app
/// has a DeviantArt key). Pages are never scraped.
/// </summary>
public static class ThemeSearch
{
    // ---- GitHub ----

    /// <summary>The GitHub repository search for a kind, or null when GitHub has none worth showing.</summary>
    public static string? GitHubQuery(FindKind kind, string? query)
    {
        var q = Clean(query);
        var basis = kind switch
        {
            FindKind.Themes => "msstyles in:name,description,topics",
            FindKind.Cursors => "topic:windows-cursors",
            _ => null,
        };
        return basis is null ? null : q.Length == 0 ? basis : $"{q} {basis}";
    }

    public static string? GitHubUrl(FindKind kind, string? query) =>
        GitHubQuery(kind, query) is { } q ? $"https://api.github.com/search/repositories?q={Uri.EscapeDataString(q)}&sort=stars&per_page=100" : null;

    /// <summary>A repository not touched for this long is left out: its styles were made for a Windows that has moved on.</summary>
    public static readonly TimeSpan Stale = TimeSpan.FromDays(3 * 365);

    /// <summary>
    /// The results worth showing: a theme or pointer set to use on Windows 11 today. Left out: archived and long-untouched
    /// repositories, ones with no description, code and tools (libraries, editors, converters), styles for Wine, Linux or
    /// older Windows, and (for themes) anything that does not say it is for Windows 11.
    /// </summary>
    public static IReadOnlyList<Find> ParseGitHub(string json, FindKind kind = FindKind.Themes, DateTime? now = null)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("items", out var items)) return [];
        var today = now ?? DateTime.UtcNow;
        var list = new List<Find>();
        foreach (var r in items.EnumerateArray())
        {
            if (Bool(r, "archived") == true) continue;
            if (Str(r, "pushed_at") is { } pushed && DateTime.TryParse(pushed, null, System.Globalization.DateTimeStyles.AdjustToUniversal, out var at)
                && today - at > Stale) continue;
            var full = Str(r, "full_name");
            var url = Str(r, "html_url");
            var about = Str(r, "description");
            if (full is null || url is null || string.IsNullOrWhiteSpace(about) || !r.TryGetProperty("owner", out var owner)) continue;
            var topics = r.TryGetProperty("topics", out var t) && t.ValueKind == JsonValueKind.Array
                ? string.Join(' ', t.EnumerateArray().Select(x => x.GetString())) : "";
            var text = $"{full} {about} {topics}";
            if (!IsForWindows(text)) continue;
            if (kind == FindKind.Themes && !IsForWindows11(text)) continue;
            if (MentionsOlderWindows($"{full} {about}")) continue;
            var login = Str(owner, "login") ?? full.Split('/')[0];
            list.Add(new Find("GitHub", Str(r, "name") ?? full, login, url, Str(owner, "html_url"),
                $"https://opengraph.githubassets.com/1/{full}", Str(r, "description"), Int(r, "stargazers_count"), FindAction.Get, Repo: full,
                Avatar: Str(owner, "avatar_url")));
        }
        return list;
    }

    /// <summary>
    /// Leaves out repositories that are about styles but are not one to use on Windows: code libraries and parsers, and
    /// styles for Wine or Linux desktops that do not mention Windows.
    /// </summary>
    public static bool IsForWindows(string text)
    {
        if (Regex.IsMatch(text, @"\b(library|libraries|parser|parsing|sdk|wine|bindings|interpreter|editor|loader|converter|utility|util|catalog|archive|engine|simulation|reactos|cinnamon)\b",
            RegexOptions.IgnoreCase)) return false;
        var elsewhere = Regex.IsMatch(text, @"\b(linux|gnome|kde|gtk|x11|xcursor|macos only)\b", RegexOptions.IgnoreCase);
        return !elsewhere || Regex.IsMatch(text, @"\bwin(dows)?\s?(1[01]|7|xp)?\b", RegexOptions.IgnoreCase);
    }

    /// <summary>Says it is for Windows 11 (or names a Windows 11 release such as 24H2). Styles break between Windows versions.</summary>
    public static bool IsForWindows11(string text) =>
        Regex.IsMatch(text, @"(windows|win)[\s\-_]?11|\bw11\b|\b2[1-9]h[12]\b", RegexOptions.IgnoreCase);

    /// <summary>
    /// Names Windows 10 anywhere (a Windows 10 look, "Windows 10/11"), or an older Windows without Windows 11: not shown, so
    /// nothing in Discover reads as made for another Windows.
    /// </summary>
    public static bool MentionsOlderWindows(string text)
    {
        if (Regex.IsMatch(text, @"(windows|win)[\s\-_]?10\b|\bw10\b", RegexOptions.IgnoreCase)) return true;
        var older = Regex.IsMatch(text, @"(windows|win)[\s\-_]?(8(\.1)?|7|xp|vista)\b", RegexOptions.IgnoreCase);
        return older && !IsForWindows11(text);
    }

    /// <summary>The first theme pack in a GitHub release (the JSON of /releases/latest), or null.</summary>
    public static (string Url, string Name)? PickAsset(string releaseJson)
    {
        using var doc = JsonDocument.Parse(releaseJson);
        if (!doc.RootElement.TryGetProperty("assets", out var assets)) return null;
        var packs = assets.EnumerateArray()
            .Select(a => (Url: Str(a, "browser_download_url"), Name: Str(a, "name")))
            .Where(a => a.Url is not null && a.Name is not null && (ThemePack.IsArchive(a.Name) || ThemePack.IsWindowsPack(a.Name)))
            .Select(a => (a.Url!, a.Name!))
            .ToList();
        // A .themepack or .zip before .7z and .rar: they need nothing extra to open.
        return packs.Count == 0 ? null : packs.OrderBy(p => Path.GetExtension(p.Item2).ToLowerInvariant() switch
        {
            ".themepack" or ".deskthemepack" => 0, ".zip" => 1, _ => 2,
        }).First();
    }

    // ---- Wallhaven ----

    public static string? WallhavenUrl(FindKind kind, string? query)
    {
        if (kind != FindKind.Wallpapers) return null;
        var q = Clean(query);
        // purity=100: safe for work only. categories=110: general and anime, no photos of people. Without a search, the
        // most favourited landscapes: the plain top list is safe for work but not always what a desktop should open on.
        return q.Length == 0
            ? "https://wallhaven.cc/api/v1/search?q=landscape&sorting=favorites&purity=100&categories=100"
            : $"https://wallhaven.cc/api/v1/search?q={Uri.EscapeDataString(q)}&sorting=relevance&purity=100&categories=110";
    }

    public static IReadOnlyList<Find> ParseWallhaven(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("data", out var data)) return [];
        var list = new List<Find>();
        foreach (var w in data.EnumerateArray())
        {
            if (Str(w, "purity") is { } p && p != "sfw") continue;
            var url = Str(w, "url");
            var file = Str(w, "path");
            if (url is null || file is null) continue;
            var thumb = w.TryGetProperty("thumbs", out var t) ? Str(t, "large") ?? Str(t, "small") : null;
            var res = Str(w, "resolution");
            list.Add(new Find("Wallhaven", res is null ? "Wallpaper" : $"Wallpaper · {res}", "Wallhaven", url, null, thumb,
                null, Int(w, "favorites"), FindAction.Use, File: file));
        }
        return list;
    }

    // ---- DeviantArt (official API, needs the app's key) ----

    /// <summary>The DeviantArt browse request for a kind (without its access token).</summary>
    public static string DeviantArtUrl(FindKind kind, string? query)
    {
        var q = Clean(query);
        if (q.Length == 0)
        {
            var tag = kind switch
            {
                FindKind.Themes => "windows11theme",
                FindKind.Cursors => "cursors",
                FindKind.Icons => "iconpack",
                _ => "wallpaper",
            };
            return $"https://www.deviantart.com/api/v1/oauth2/browse/tags?tag={tag}&limit=24&mature_content=false";
        }
        var words = kind switch
        {
            FindKind.Themes => "windows 11 theme",
            FindKind.Cursors => "windows cursors",
            FindKind.Icons => "windows icons",
            _ => "wallpaper",
        };
        return $"https://www.deviantart.com/api/v1/oauth2/browse/popular?q={Uri.EscapeDataString($"{q} {words}")}&timerange=alltime&limit=24&mature_content=false";
    }

    public static IReadOnlyList<Find> ParseDeviantArt(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (!doc.RootElement.TryGetProperty("results", out var results)) return [];
        var list = new List<Find>();
        foreach (var d in results.EnumerateArray())
        {
            if (Bool(d, "is_mature") == true || Bool(d, "is_deleted") == true) continue;
            var url = Str(d, "url");
            if (url is null || !d.TryGetProperty("author", out var author) || Str(author, "username") is not { } name) continue;
            string? thumb = null;
            if (d.TryGetProperty("thumbs", out var thumbs))
                thumb = thumbs.EnumerateArray()
                    .Select(t => (Src: Str(t, "src"), W: Int(t, "width") ?? 0))
                    .Where(t => t.Src is not null)
                    .OrderBy(t => t.W >= 300 ? t.W : 10000 - t.W)
                    .Select(t => t.Src).FirstOrDefault();
            if (thumb is null && d.TryGetProperty("preview", out var preview)) thumb = Str(preview, "src");
            var favs = d.TryGetProperty("stats", out var stats) ? Int(stats, "favourites") : null;
            list.Add(new Find("DeviantArt", Str(d, "title") ?? "Untitled", name, url, $"https://www.deviantart.com/{Uri.EscapeDataString(name)}",
                thumb, null, favs, FindAction.Open));
        }
        return list;
    }

    // ---- Results ----

    /// <summary>Results from several sites, taking turns, so no site buries the others.</summary>
    public static List<Find> Mix(params IReadOnlyList<Find>[] lists)
    {
        var mixed = new List<Find>();
        var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; lists.Any(l => i < l.Count); i++)
            foreach (var l in lists)
                if (i < l.Count && seen.Add(l[i].Url)) mixed.Add(l[i]);
        return mixed;
    }

    /// <summary>
    /// What a result's title and description say about the Windows it is made for, next to the running release: a short
    /// tag, and whether it is good news. Null when it names no release (every theme shown is for Windows 11 already).
    /// </summary>
    public static (string Text, bool Good)? FitTag(Find f, WindowsRelease? running)
    {
        if (WindowsRelease.FindIn($"{f.Title} {f.Blurb}") is not { } r) return null;
        var fit = Compatibility.Check(r, running);
        return fit is Fit.Same or Fit.SameFamily ? ($"Lists {r.Name}", true) : ($"Made for {r.Name}", false);
    }

    static string Clean(string? q) => Regex.Replace(q ?? "", @"\s+", " ").Trim();

    static string? Str(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
    static int? Int(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind == JsonValueKind.Number && v.TryGetInt32(out var i) ? i : null;
    static bool? Bool(JsonElement e, string name) =>
        e.TryGetProperty(name, out var v) && v.ValueKind is JsonValueKind.True or JsonValueKind.False ? v.GetBoolean() : null;
}

/// <summary>
/// Searches every site that has the kind at once. Results are kept for ten minutes, so going back and forth does not use up
/// GitHub's allowance (ten searches a minute without an account). Sends nothing about the user: only the search words.
/// </summary>
public sealed class ThemeSearchClient(HttpClient http, string? deviantArtId = null, string? deviantArtSecret = null)
{
    readonly Dictionary<string, (DateTime At, FindResults Results)> cache = new();
    string? daToken;
    DateTime daTokenUntil;

    public bool HasDeviantArt => !string.IsNullOrWhiteSpace(deviantArtId) && !string.IsNullOrWhiteSpace(deviantArtSecret);

    public static HttpClient CreateHttp()
    {
        var h = new HttpClient { Timeout = TimeSpan.FromSeconds(30) };
        h.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("WTE-ThemeManager", "1.0"));
        return h;
    }

    public async Task<FindResults> SearchAsync(FindKind kind, string? query, CancellationToken ct = default)
    {
        var key = $"{kind}|{(query ?? "").Trim().ToLowerInvariant()}";
        if (cache.TryGetValue(key, out var hit) && DateTime.UtcNow - hit.At < TimeSpan.FromMinutes(10)) return hit.Results;

        var notes = new List<string>();
        var searched = new List<ThemeSite>();
        var tasks = new List<Task<IReadOnlyList<Find>>>();
        if (HasDeviantArt) { searched.Add(ThemeSites.DeviantArt); tasks.Add(Guard("DeviantArt", notes, () => DeviantArtAsync(kind, query, ct))); }
        if (ThemeSearch.GitHubUrl(kind, query) is { } gh)
        {
            searched.Add(ThemeSites.GitHub);
            tasks.Add(Guard("GitHub", notes, async () => ThemeSearch.ParseGitHub(await GetAsync(gh, ct, github: true), kind)));
        }
        if (ThemeSearch.WallhavenUrl(kind, query) is { } wh)
        {
            searched.Add(ThemeSites.Wallhaven);
            tasks.Add(Guard("Wallhaven", notes, async () => ThemeSearch.ParseWallhaven(await GetAsync(wh, ct))));
        }
        var lists = await Task.WhenAll(tasks);
        var results = new FindResults(ThemeSearch.Mix(lists), notes, searched);
        if (notes.Count == 0) cache[key] = (DateTime.UtcNow, results);
        return results;
    }

    /// <summary>Where to download a GitHub result's pack: its latest release's pack, else the whole repository as a .zip.</summary>
    public async Task<(string Url, string Name)> DownloadFor(Find f, CancellationToken ct = default)
    {
        if (f.Repo is null) throw new InvalidOperationException("Only GitHub results have a download.");
        var name = f.Repo.Split('/')[1];
        try
        {
            var json = await GetAsync($"https://api.github.com/repos/{f.Repo}/releases/latest", ct, github: true);
            if (ThemeSearch.PickAsset(json) is { } asset) return asset;
        }
        catch (HttpRequestException e) when (e.StatusCode == HttpStatusCode.NotFound) { } // no releases
        return ($"https://api.github.com/repos/{f.Repo}/zipball", name + ".zip");
    }

    /// <summary>Downloads to <paramref name="file"/>, reporting progress from 0 to 1 when the size is known.</summary>
    public async Task DownloadAsync(string url, string file, IProgress<double>? progress, CancellationToken ct = default)
    {
        using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        var total = res.Content.Headers.ContentLength;
        await using var from = await res.Content.ReadAsStreamAsync(ct);
        await using var to = System.IO.File.Create(file);
        var buffer = new byte[81920];
        long done = 0;
        int n;
        while ((n = await from.ReadAsync(buffer, ct)) > 0)
        {
            await to.WriteAsync(buffer.AsMemory(0, n), ct);
            done += n;
            if (total is > 0) progress?.Report((double)done / total.Value);
        }
    }

    async Task<IReadOnlyList<Find>> DeviantArtAsync(FindKind kind, string? query, CancellationToken ct)
    {
        if (daToken is null || DateTime.UtcNow >= daTokenUntil)
        {
            using var form = new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["grant_type"] = "client_credentials", ["client_id"] = deviantArtId!, ["client_secret"] = deviantArtSecret!,
            });
            using var res = await http.PostAsync("https://www.deviantart.com/oauth2/token", form, ct);
            res.EnsureSuccessStatusCode();
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            daToken = doc.RootElement.GetProperty("access_token").GetString();
            var life = doc.RootElement.TryGetProperty("expires_in", out var e) && e.TryGetInt32(out var s) ? s : 3600;
            daTokenUntil = DateTime.UtcNow.AddSeconds(life - 60);
        }
        using var req = new HttpRequestMessage(HttpMethod.Get, ThemeSearch.DeviantArtUrl(kind, query));
        req.Headers.Authorization = new AuthenticationHeaderValue("Bearer", daToken);
        using var r = await http.SendAsync(req, ct);
        r.EnsureSuccessStatusCode();
        return ThemeSearch.ParseDeviantArt(await r.Content.ReadAsStringAsync(ct));
    }

    async Task<string> GetAsync(string url, CancellationToken ct, bool github = false)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, url);
        if (github) req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var res = await http.SendAsync(req, ct);
        if (github && res.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new BusyException();
        res.EnsureSuccessStatusCode();
        return await res.Content.ReadAsStringAsync(ct);
    }

    static async Task<IReadOnlyList<Find>> Guard(string site, List<string> notes, Func<Task<IReadOnlyList<Find>>> search)
    {
        try { return await search(); }
        catch (OperationCanceledException) { throw; }
        catch (BusyException) { lock (notes) notes.Add($"{site} asks to wait a minute between many searches."); }
        catch (Exception) { lock (notes) notes.Add($"{site} could not be reached."); }
        return [];
    }

    sealed class BusyException : Exception;
}
