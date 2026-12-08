using WTE.Core;

namespace WTE.Tests;

public class SiteTests
{
    [Fact]
    public void EveryKindHasASite()
    {
        foreach (var kind in Enum.GetValues<FindKind>()) Assert.NotEmpty(ThemeSites.For(kind));
        Assert.Equal(["Wallhaven", "DeviantArt"], ThemeSites.For(FindKind.Wallpapers).Select(s => s.Name));
        Assert.DoesNotContain(ThemeSites.GitHub, ThemeSites.For(FindKind.Wallpapers));
    }

    [Fact]
    public void SearchesAddTheRightWords()
    {
        Assert.Equal("https://www.deviantart.com/search?q=windows%2011%20theme%20dark%20glass",
            ThemeSites.SearchUrl(ThemeSites.DeviantArt, FindKind.Themes, " dark glass "));
        Assert.Equal("https://github.com/search?q=msstyles%20aero&type=repositories&s=stars",
            ThemeSites.SearchUrl(ThemeSites.GitHub, FindKind.Themes, "aero"));
        Assert.Contains("purity=100", ThemeSites.SearchUrl(ThemeSites.Wallhaven, FindKind.Wallpapers, "forest"));
        Assert.Contains("q=forest", ThemeSites.SearchUrl(ThemeSites.Wallhaven, FindKind.Wallpapers, "forest"));
        Assert.Equal("https://www.deviantart.com/tag/windows11theme", ThemeSites.SearchUrl(ThemeSites.DeviantArt, FindKind.Themes, ""));
        Assert.Contains("windows%20cursors", ThemeSites.SearchUrl(ThemeSites.DeviantArt, FindKind.Cursors, null));
    }

    [Theory]
    [InlineData("https://github.com/SandTechStuff/aero11/releases/tag/v1", "SandTechStuff", "aero11")]
    [InlineData("https://github.com/niivu/Delta", "niivu", "Delta")]
    public void CreditsGitHubRepositories(string url, string owner, string repo)
    {
        var c = Credit.FromPage(url, "whatever")!;
        Assert.Equal(owner, c.Author);
        Assert.Equal(repo, c.Title);
        Assert.Equal($"https://github.com/{owner}/{repo}", c.Url);
        Assert.Equal("GitHub", c.SiteName);
    }

    [Theory]
    [InlineData("https://github.com/search?q=msstyles")]
    [InlineData("https://github.com/topics/windows")]
    [InlineData("https://github.com/niivu")]
    [InlineData("https://wallhaven.cc/w/abc123")]
    public void NoCreditForListPages(string url) => Assert.Null(Credit.FromPage(url, null));
}
