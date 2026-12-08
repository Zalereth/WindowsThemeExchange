using WTE.Core;

namespace WTE.Tests;

public class SearchTests
{
    [Fact]
    public void GitHubSearchesOnlyWhereItHasThatKind()
    {
        Assert.Equal("msstyles in:name,description,topics", ThemeSearch.GitHubQuery(FindKind.Themes, "  "));
        Assert.Equal("dark glass msstyles in:name,description,topics", ThemeSearch.GitHubQuery(FindKind.Themes, " dark   glass "));
        Assert.Equal("topic:windows-cursors", ThemeSearch.GitHubQuery(FindKind.Cursors, null));
        Assert.Null(ThemeSearch.GitHubUrl(FindKind.Wallpapers, "x"));
        Assert.Null(ThemeSearch.GitHubUrl(FindKind.Icons, "x"));
        Assert.Contains("sort=stars", ThemeSearch.GitHubUrl(FindKind.Themes, "aero"));
    }

    [Fact]
    public void WallhavenIsSafeForWorkAndOnlyForWallpapers()
    {
        Assert.Null(ThemeSearch.WallhavenUrl(FindKind.Themes, "x"));
        Assert.Contains("categories=100", ThemeSearch.WallhavenUrl(FindKind.Wallpapers, ""));
        var url = ThemeSearch.WallhavenUrl(FindKind.Wallpapers, "forest lake")!;
        Assert.Contains("q=forest%20lake", url);
        Assert.Contains("purity=100", url);
    }

    [Fact]
    public void ReadsGitHubResults()
    {
        var json = """
        {"total_count":2,"items":[
          {"name":"Aero11","full_name":"Sand216/Aero11","html_url":"https://github.com/Sand216/Aero11","description":"Vista and 7 for Windows 11",
           "stargazers_count":261,"archived":false,"pushed_at":"2026-04-01T00:00:00Z","owner":{"login":"Sand216","html_url":"https://github.com/Sand216"}},
          {"name":"old","full_name":"a/old","html_url":"https://github.com/a/old","stargazers_count":1,"archived":true,"owner":{"login":"a"}}
        ]}
        """;
        var f = Assert.Single(ThemeSearch.ParseGitHub(json));
        Assert.Equal(("Aero11", "Sand216", 261, FindAction.Get, "Sand216/Aero11"), (f.Title, f.Author, f.Score, f.Action, f.Repo));
        Assert.Equal("https://opengraph.githubassets.com/1/Sand216/Aero11", f.Thumb);
        Assert.Equal(new Credit("Sand216", "https://github.com/Sand216/Aero11", "Aero11", "https://github.com/Sand216", "GitHub"), f.Credit);
    }

    [Fact]
    public void PicksTheEasiestPackInARelease()
    {
        var json = """
        {"tag_name":"1.0","assets":[
          {"name":"readme.txt","browser_download_url":"https://x/readme.txt"},
          {"name":"Theme.7z","browser_download_url":"https://x/Theme.7z"},
          {"name":"Theme.zip","browser_download_url":"https://x/Theme.zip"}
        ]}
        """;
        Assert.Equal(("https://x/Theme.zip", "Theme.zip"), ThemeSearch.PickAsset(json));
        Assert.Null(ThemeSearch.PickAsset("""{"assets":[{"name":"setup.exe","browser_download_url":"https://x/setup.exe"}]}"""));
    }

    [Fact]
    public void ReadsWallhavenResultsAndSkipsAnythingNotSafe()
    {
        var json = """
        {"data":[
          {"url":"https://wallhaven.cc/w/1","path":"https://w.wallhaven.cc/full/1.png","purity":"sfw","resolution":"3840x2160","favorites":12,
           "thumbs":{"large":"https://th.wallhaven.cc/lg/1.jpg"}},
          {"url":"https://wallhaven.cc/w/2","path":"https://w.wallhaven.cc/full/2.png","purity":"sketchy"}
        ]}
        """;
        var f = Assert.Single(ThemeSearch.ParseWallhaven(json));
        Assert.Equal(("Wallpaper · 3840x2160", FindAction.Use, "https://w.wallhaven.cc/full/1.png", "https://th.wallhaven.cc/lg/1.jpg"),
            (f.Title, f.Action, f.File, f.Thumb));
    }

    [Fact]
    public void ReadsDeviantArtResultsAndSkipsMature()
    {
        var json = """
        {"has_more":false,"results":[
          {"deviationid":"1","url":"https://www.deviantart.com/niivu/art/Delta-1","title":"Delta","is_mature":false,
           "author":{"username":"niivu"},"stats":{"favourites":900},
           "thumbs":[{"src":"https://t/150.jpg","width":150},{"src":"https://t/300.jpg","width":300},{"src":"https://t/500.jpg","width":500}]},
          {"deviationid":"2","url":"https://www.deviantart.com/a/art/b-2","title":"x","is_mature":true,"author":{"username":"a"}}
        ]}
        """;
        var f = Assert.Single(ThemeSearch.ParseDeviantArt(json));
        Assert.Equal(("Delta", "niivu", 900, "https://t/300.jpg", FindAction.Open), (f.Title, f.Author, f.Score, f.Thumb, f.Action));
        Assert.Equal("https://www.deviantart.com/niivu", f.AuthorUrl);
        Assert.Contains("tag=windows11theme", ThemeSearch.DeviantArtUrl(FindKind.Themes, ""));
        Assert.Contains("mature_content=false", ThemeSearch.DeviantArtUrl(FindKind.Icons, "blue"));
    }

    [Fact]
    public void MixTakesTurnsAndDropsRepeats()
    {
        Find F(string site, string url) => new(site, url, "a", url, null, null, null, null, FindAction.Open);
        var mixed = ThemeSearch.Mix([F("A", "1"), F("A", "2"), F("A", "3")], [F("B", "4"), F("B", "1")]);
        Assert.Equal(["1", "4", "2", "3"], mixed.Select(m => m.Url));
    }

    [Fact]
    public void TagsWhatAResultSaysAboutWindows()
    {
        var r25 = WindowsRelease.ForName("25H2");
        Find F(string title, string? blurb = null) => new("GitHub", title, "a", "u", null, null, blurb, null, FindAction.Get);
        Assert.Equal(("Lists 24H2", true), ThemeSearch.FitTag(F("Glass for 24H2"), r25));
        Assert.Equal(("Made for 22H2", false), ThemeSearch.FitTag(F("Glass", "works on 22H2"), r25));
        Assert.Null(ThemeSearch.FitTag(F("Aero for Windows 11"), r25)); // every theme shown is for Windows 11: no badge
        Assert.Null(ThemeSearch.FitTag(F("Aero"), r25));
    }

    [Fact]
    public void LeavesOutLibrariesAndOtherDesktops()
    {
        Assert.True(ThemeSearch.IsForWindows("Sand216/Aero11 An accurate Windows Vista, 7 and 8.x theme for Windows 11"));
        Assert.True(ThemeSearch.IsForWindows("ful1e5/notwaita-cursor A cursor theme for Windows and Linux"));
        Assert.False(ThemeSearch.IsForWindows("x/libqmsstyles A Qt C++ library made for parsing msstyles"));
        Assert.False(ThemeSearch.IsForWindows("listumps/wine_themes Restyled .msstyles themes for wine"));
        Assert.False(ThemeSearch.IsForWindows("a/b An x-cursor theme for KDE"));
        Assert.False(ThemeSearch.IsForWindows("aubymori/UXEdit A web-based editor for Windows themes (.msstyles)"));
        Assert.False(ThemeSearch.IsForWindows("Sreetx/sxcc Sreetx Cross Cursor Converter! Easy to USE!"));
    }

    static string Repo(string full, string? about, string pushed, bool archived = false) =>
        $$$"""{"name":"{{{full.Split('/')[1]}}}","full_name":"{{{full}}}","html_url":"https://github.com/{{{full}}}","description":{{{(about is null ? "null" : "\"" + about + "\"")}}},"pushed_at":"{{{pushed}}}T00:00:00Z","archived":{{{(archived ? "true" : "false")}}},"stargazers_count":10,"owner":{"login":"{{{full.Split('/')[0]}}}"}}""";

    [Fact]
    public void ShowsOnlyCurrentWindows11Themes()
    {
        var json = "{\"items\":[" + string.Join(",",
            Repo("Sand216/Aero11", "An accurate Windows Vista, 7, and 8.x theme for Windows 11", "2026-04-01"),
            Repo("JeyKul/Win8BetaLook", "Windows 8 beta look on Windows 11 25H2: msstyles port", "2026-11-01"),
            Repo("vaporvance/aero10", "Aero theme from various eras ported to Windows 10", "2026-12-01"),
            Repo("Goujer/Legacy-Styles", "msstyles of older windows ported to Windows 8.1", "2019-11-01"),
            Repo("x/old11", "A theme for Windows 11", "2021-01-01"),
            Repo("aubymori/UXEdit", "A web-based editor for Windows 11 themes (.msstyles)", "2026-05-01"),
            Repo("y/fix", "Dark mode fix for Windows 11", "2024-10-01", archived: true),
            Repo("Sand216/Vibranium11", "Windows 10 msstyles theme for Windows 11", "2026-04-01"),
            Repo("z/cursors", "Smooth pointers in eight colours", "2026-06-01"),
            Repo("v/modern", "Customize your Windows 10/11 with a better cursor", "2026-06-01"),
            Repo("k/theta-msstyles", null, "2026-12-01")) + "]}";
        var now = new DateTime(2026, 12, 7);
        Assert.Equal(["Aero11", "Win8BetaLook"], ThemeSearch.ParseGitHub(json, FindKind.Themes, now).Select(f => f.Title));
        // Pointers need not name Windows 11, but nothing that names Windows 10 is shown.
        Assert.Equal(["Aero11", "Win8BetaLook", "cursors"], ThemeSearch.ParseGitHub(json, FindKind.Cursors, now).Select(f => f.Title));
    }
}