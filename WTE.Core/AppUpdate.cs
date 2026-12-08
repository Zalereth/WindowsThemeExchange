using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;

namespace WTE.Core;

/// <summary>A newer Theme Exchange on GitHub: its version, the file for this PC, and its SHA-256 to check the download.</summary>
public sealed record AppRelease(Version Version, string Tag, string Page, string Notes, string AssetName, string DownloadUrl, long Size, string? Sha256);

/// <summary>
/// Theme Exchange keeping itself up to date from its GitHub releases. A release carries one self-contained exe per
/// processor (ThemeExchange-win-x64.exe, ThemeExchange-win-arm64.exe); the running exe is swapped for the new one and the
/// app starts again. Every download is checked against the SHA-256 GitHub records for the file.
/// </summary>
public static class AppUpdate
{
    public const string Owner = "Zalereth";
    public const string Repo = "WindowsThemeExchange";
    public static string ReleasesPage => $"https://github.com/{Owner}/{Repo}/releases";
    static string LatestApi => $"https://api.github.com/repos/{Owner}/{Repo}/releases/latest";

    /// <summary>"win-x64" or "win-arm64": which build this PC runs.</summary>
    public static string Platform => RuntimeInformation.OSArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";
    public static string AssetFor(string platform) => $"ThemeExchange-{platform}.exe";

    /// <summary>This copy's version (from the build).</summary>
    public static Version Current =>
        typeof(AppUpdate).Assembly.GetName().Version is { } v ? new Version(v.Major, v.Minor, Math.Max(v.Build, 0)) : new Version(1, 0, 0);

    /// <summary>
    /// Whether this copy can replace itself: a released single-file exe (not a development build, whose app is many files),
    /// in a folder the user can write to.
    /// </summary>
    public static bool CanSelfUpdate(out string why)
    {
        why = "";
        if (Environment.ProcessPath is not { } exe) { why = "Theme Exchange could not find its own file."; return false; }
        // A released app is one exe; a development build has its code beside it in ThemeExchange.dll.
        if (File.Exists(Path.ChangeExtension(exe, ".dll")))
        {
            why = "This is a development build: updates come with the released app.";
            return false;
        }
        try
        {
            var probe = Path.Combine(Path.GetDirectoryName(exe)!, $".wte-write-{Guid.NewGuid():N}");
            File.WriteAllText(probe, "");
            File.Delete(probe);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            why = "Theme Exchange is in a folder it can't change. Download the new version from its releases page.";
            return false;
        }
        return true;
    }

    /// <summary>"v1.2.0", "1.2", "v1.2.0-beta" → a version; null when it isn't one.</summary>
    public static Version? ParseTag(string? tag)
    {
        if (string.IsNullOrWhiteSpace(tag)) return null;
        var t = tag.Trim().TrimStart('v', 'V');
        var cut = t.IndexOfAny(['-', '+', ' ']);
        if (cut >= 0) t = t[..cut];
        if (!Version.TryParse(t.Contains('.') ? t : t + ".0", out var v)) return null;
        return new Version(v.Major, v.Minor, Math.Max(v.Build, 0));
    }

    /// <summary>Reads GitHub's "latest release" answer: the release, if it is newer and has a file for <paramref name="platform"/>.</summary>
    public static AppRelease? Read(string json, Version current, string platform)
    {
        using var doc = JsonDocument.Parse(json);
        var r = doc.RootElement;
        if (r.TryGetProperty("draft", out var d) && d.ValueKind == JsonValueKind.True) return null;
        if (r.TryGetProperty("prerelease", out var p) && p.ValueKind == JsonValueKind.True) return null;
        var tag = r.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
        if (ParseTag(tag) is not { } version || version <= current) return null;
        if (!r.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) return null;
        var want = AssetFor(platform);
        foreach (var a in assets.EnumerateArray())
        {
            if (!string.Equals(a.GetProperty("name").GetString(), want, StringComparison.OrdinalIgnoreCase)) continue;
            var url = a.TryGetProperty("browser_download_url", out var u) ? u.GetString() : null;
            if (url is null || !url.StartsWith($"https://github.com/{Owner}/{Repo}/releases/download/", StringComparison.OrdinalIgnoreCase)) return null;
            var digest = a.TryGetProperty("digest", out var dg) && dg.ValueKind == JsonValueKind.String ? dg.GetString() : null;
            var sha = digest is not null && digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase) ? digest[7..].ToLowerInvariant() : null;
            return new AppRelease(version, tag!, r.TryGetProperty("html_url", out var h) ? h.GetString() ?? ReleasesPage : ReleasesPage,
                r.TryGetProperty("body", out var b) ? b.GetString() ?? "" : "", want, url,
                a.TryGetProperty("size", out var s) && s.TryGetInt64(out var size) ? size : 0, sha);
        }
        return null;
    }

    public static HttpClient CreateHttp()
    {
        var http = new HttpClient { Timeout = TimeSpan.FromMinutes(10) };
        http.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("ThemeExchange", Current.ToString()));
        return http;
    }

    /// <summary>The newer release for this PC, or null when this is the latest.</summary>
    public static async Task<AppRelease?> CheckAsync(HttpClient http, CancellationToken ct = default)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, LatestApi);
        req.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        using var res = await http.SendAsync(req, ct);
        if (res.StatusCode == System.Net.HttpStatusCode.NotFound) return null; // no release yet
        res.EnsureSuccessStatusCode();
        var release = Read(await res.Content.ReadAsStringAsync(ct), Current, Platform);
        // Without GitHub's own checksum, the release's .sha256 file.
        if (release is { Sha256: null })
        {
            try
            {
                var text = await http.GetStringAsync(release.DownloadUrl + ".sha256", ct);
                var hash = text.Split([' ', '\t', '\r', '\n', '*'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault()?.ToLowerInvariant();
                if (hash is { Length: 64 } && hash.All(Uri.IsHexDigit)) release = release with { Sha256 = hash };
            }
            catch (HttpRequestException) { }
        }
        return release;
    }

    public static string Staging => Path.Combine(Settings.Folder, "update");

    /// <summary>Downloads the release and checks it. Returns the downloaded exe.</summary>
    public static async Task<string> DownloadAsync(HttpClient http, AppRelease release, IProgress<double>? progress = null, CancellationToken ct = default)
    {
        if (release.Sha256 is null) throw new InvalidDataException("The release has no checksum, so the download can't be checked. Get it from the releases page instead.");
        Directory.CreateDirectory(Staging);
        var file = Path.Combine(Staging, $"ThemeExchange-{release.Version}.exe");
        var part = file + ".part";
        try
        {
            using (var res = await http.GetAsync(release.DownloadUrl, HttpCompletionOption.ResponseHeadersRead, ct))
            {
                res.EnsureSuccessStatusCode();
                var total = res.Content.Headers.ContentLength ?? release.Size;
                await using var from = await res.Content.ReadAsStreamAsync(ct);
                await using var to = File.Create(part);
                var buffer = new byte[81920];
                long done = 0;
                int n;
                while ((n = await from.ReadAsync(buffer, ct)) > 0)
                {
                    await to.WriteAsync(buffer.AsMemory(0, n), ct);
                    done += n;
                    if (total > 0) progress?.Report((double)done / total);
                }
            }
            if (!Matches(part, release.Sha256))
                throw new InvalidDataException("The download doesn't match the release's checksum, so it was thrown away. Try again later.");
            File.Move(part, file, overwrite: true);
            return file;
        }
        finally { try { File.Delete(part); } catch (Exception) { } }
    }

    public static bool Matches(string file, string sha256)
    {
        using var s = File.OpenRead(file);
        return Convert.ToHexString(SHA256.HashData(s)).Equals(sha256, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Puts the downloaded exe in place of <paramref name="exe"/>: the running file is renamed aside (Windows allows that),
    /// the new one moved in. Undone if the move fails. The old file is deleted at the next start (<see cref="CleanUp"/>).
    /// </summary>
    public static void Swap(string downloaded, string exe)
    {
        var old = exe + ".old";
        if (File.Exists(old)) File.Delete(old);
        File.Move(exe, old);
        try { File.Move(downloaded, exe); }
        catch
        {
            File.Move(old, exe);
            throw;
        }
    }

    /// <summary>Removes what an update leaves: the previous exe and downloads.</summary>
    public static void CleanUp(string? exe)
    {
        if (exe is not null) try { File.Delete(exe + ".old"); } catch (Exception) { }
        try { if (Directory.Exists(Staging)) Directory.Delete(Staging, true); } catch (Exception) { }
    }

    /// <summary>
    /// Right after an update the previous version may still be closing, holding its file: keeps trying for a minute.
    /// </summary>
    public static async Task CleanUpAsync(string? exe)
    {
        for (var i = 0; i < 30; i++)
        {
            CleanUp(exe);
            if (exe is null || !File.Exists(exe + ".old")) return;
            await Task.Delay(TimeSpan.FromSeconds(2));
        }
    }
}
