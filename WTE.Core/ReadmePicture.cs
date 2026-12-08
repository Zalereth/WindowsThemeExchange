using System.Text.RegularExpressions;

namespace WTE.Core;

/// <summary>
/// A GitHub repository's preview: the first real picture in its README (theme repos show their screenshots there),
/// instead of GitHub's generated card, which is the same white box for every repository.
/// </summary>
public static partial class ReadmePicture
{
    /// <summary>Where a repository's README can be read without the API's rate limit (HEAD is the default branch).</summary>
    public static IEnumerable<string> ReadmeUrls(string repo) =>
        new[] { "README.md", "readme.md", "Readme.md" }.Select(name => $"https://raw.githubusercontent.com/{repo}/HEAD/{name}");

    [GeneratedRegex(@"!\[[^\]]*\]\(\s*<?(?<u>[^)\s>]+)|<img\b[^>]*?\bsrc\s*=\s*[""'](?<u>[^""']+)[""']", RegexOptions.IgnoreCase)]
    private static partial Regex Pictures();

    [GeneratedRegex(@"^https?://github\.com/(?<o>[^/]+)/(?<r>[^/]+)/(?:blob|raw)/(?<path>.+?)(?:\?raw=true)?$", RegexOptions.IgnoreCase)]
    private static partial Regex BlobLink();

    [GeneratedRegex(@"shields\.io|badgen\.net|badge|/workflows/|/actions/|travis-ci|codecov|ko-fi\.com/img|buymeacoffee|paypal|discord(app)?\.com/api|star-history|api\.star|contrib\.rocks|visitor|hits\.|komarev|vercel\.app", RegexOptions.IgnoreCase)]
    private static partial Regex NotAShot();

    [GeneratedRegex(@"\.(png|jpe?g|gif|webp|bmp)$", RegexOptions.IgnoreCase)]
    private static partial Regex PictureFile();

    /// <summary>The first picture in <paramref name="readme"/> that is a screenshot, not a badge or icon, as a full web link; or null.</summary>
    public static string? First(string readme, string repo)
    {
        foreach (Match m in Pictures().Matches(readme))
        {
            var url = System.Net.WebUtility.HtmlDecode(m.Groups["u"].Value.Trim());
            if (url.Length == 0 || url.StartsWith("data:", StringComparison.OrdinalIgnoreCase) || NotAShot().IsMatch(url)) continue;
            if (Resolve(url, repo) is not { } full) continue;
            var path = full.Split('?', '#')[0];
            if (path.EndsWith(".svg", StringComparison.OrdinalIgnoreCase)) continue;
            // Pictures dropped into an issue or README have no extension: github.com/user-attachments/assets/<id>.
            if (!PictureFile().IsMatch(path) && !path.Contains("/user-attachments/assets/", StringComparison.OrdinalIgnoreCase)
                && !path.Contains("user-images.githubusercontent.com", StringComparison.OrdinalIgnoreCase)) continue;
            return full;
        }
        return null;
    }

    static string? Resolve(string url, string repo)
    {
        if (url.StartsWith("//")) url = "https:" + url;
        if (url.StartsWith("http://", StringComparison.OrdinalIgnoreCase) || url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            var blob = BlobLink().Match(url);
            return blob.Success ? $"https://raw.githubusercontent.com/{blob.Groups["o"].Value}/{blob.Groups["r"].Value}/{blob.Groups["path"].Value}" : url;
        }
        if (url.Contains(':')) return null; // another scheme
        var rel = url;
        while (true)
        {
            if (rel.StartsWith("./")) rel = rel[2..];
            else if (rel.StartsWith("../")) rel = rel[3..];
            else if (rel.StartsWith('/')) rel = rel[1..];
            else break;
        }
        return rel.Length == 0 ? null : $"https://raw.githubusercontent.com/{repo}/HEAD/{rel}";
    }
}
