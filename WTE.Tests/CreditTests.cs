using System.IO.Compression;
using WTE.Core;

namespace WTE.Tests;

public class CreditTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "wte-credit-" + Guid.NewGuid().ToString("N"));
    public CreditTests() => Directory.CreateDirectory(dir);
    public void Dispose() => Directory.Delete(dir, true);

    [Theory]
    [InlineData("; Copyright \uFFFD NIIVU DESIGNS 2025.\n[Theme]", "NIIVU DESIGNS")]
    [InlineData("; Copyright © Jane Doe 2023-2025\n", "Jane Doe")]
    [InlineData("; Copyright (c) 2024 Some Artist\n", "Some Artist")]
    [InlineData("; WTE author=kei\n; Copyright © Other 2020\n", "kei")]
    public void FindsTheAuthor(string text, string author) => Assert.Equal(author, ThemeFile.FindAuthor(text));

    [Theory]
    [InlineData("; Copyright © Microsoft Corp.\n[Theme]")]
    [InlineData("[Theme]\nDisplayName=x\n")]
    public void NoAuthor(string text) => Assert.Null(ThemeFile.FindAuthor(text));

    [Fact]
    public void StoreRoundTripsAndPrefersRecordedCredit()
    {
        var path = Path.Combine(dir, "credits.json");
        var s = CreditStore.Load(path);
        s.Set(CreditStore.KeyForStyle("Delta"), new Credit(" niivu ", "https://www.deviantart.com/niivu/art/Delta-1", "Delta"));
        s.Set("style:Bad", new Credit("x", "file:///C:/Windows/evil.exe"));
        s.SetPending(new Credit("someone", "https://www.deviantart.com/someone/art/x"), new DateTime(2026, 1, 1));
        s.Save();

        var back = CreditStore.Load(path);
        var c = back.Credits["style:delta"];
        Assert.Equal("niivu", c.Author);
        Assert.Equal("DeviantArt", c.SiteName);
        Assert.Null(back.Credits["style:Bad"].Url); // only web links are kept
        Assert.NotNull(back.RecentPending(new DateTime(2026, 1, 1, 12, 0, 0)));
        Assert.Null(back.RecentPending(new DateTime(2026, 1, 3)));

        var theme = ThemeFile.Parse("; Copyright © From File 2025\n[Theme]\nDisplayName=Delta - Dark\n[VisualStyles]\nPath=%ResourceDir%\\Themes\\Delta\\d.msstyles\n", @"C:\x\d.theme");
        var fam = ThemeLibrary.Families([theme])[0];
        Assert.Equal("niivu", back.For(fam)!.Author);
        back.Set(CreditStore.KeyFor(fam), null);
        Assert.Equal("From File", back.For(fam)!.Author); // falls back to the file's own notice
    }

    [Fact]
    public void ExportCarriesCreditsAndImportReadsThem()
    {
        var zip = Path.Combine(dir, "p.zip");
        var style = Path.Combine(ThemeFile.ResourceDir, "Themes", "Delta", "Delta - Dark.msstyles");
        var draft = new ThemeDraft { Name = "Mine", Author = "Me", SourceUrl = "https://www.deviantart.com/me/art/mine-1", VisualStyle = style };
        ThemeWriter.Export(draft, zip, null, f => f == "Delta" ? new Credit("niivu", "https://www.deviantart.com/niivu/art/Delta-1") : null);

        using (var z = ZipFile.OpenRead(zip))
        using (var r = new StreamReader(z.GetEntry("Mine.theme")!.Open()))
        {
            var text = r.ReadToEnd();
            Assert.Contains("; WTE credit=Delta by niivu https://www.deviantart.com/niivu/art/Delta-1", text);
        }

        var staged = ThemePack.Stage(zip, Path.Combine(dir, "stage"), null);
        Assert.Equal("Me", staged.Credit!.Author);
        Assert.Equal("https://www.deviantart.com/me/art/mine-1", staged.Credit.Url);
    }

    [Fact]
    public void StagedPackListsStyleFolders()
    {
        var zip = Path.Combine(dir, "s.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            void Add(string name, string body = "x") { using var w = new StreamWriter(z.CreateEntry(name).Open()); w.Write(body); }
            Add("Neon.theme", "; Copyright © Neon Person 2025\n[Theme]\nDisplayName=Neon\n");
            Add("Neon/Neon.msstyles");
            Add("Neon/Wallpapers/a.jpg");
        }
        var staged = ThemePack.Stage(zip, Path.Combine(dir, "stage"), null);
        Assert.Equal(["Neon"], staged.StyleFolders);
        Assert.Equal("Neon Person", staged.Credit!.Author);
    }
}

public class DeviantArtPageTests
{
    [Fact]
    public void CreditFromPostPage()
    {
        var c = Credit.FromDeviantArtPage("https://www.deviantart.com/niivu/art/Delta-for-Windows-11-1166434583?comment=1", "Delta for Windows 11 by niivu on DeviantArt")!;
        Assert.Equal("niivu", c.Author);
        Assert.Equal("Delta for Windows 11", c.Title);
        Assert.Equal("https://www.deviantart.com/niivu/art/Delta-for-Windows-11-1166434583", c.Url);
        Assert.Equal("https://www.deviantart.com/niivu", c.AuthorUrl);
    }

    [Fact]
    public void TitleFromSlugWithoutPageTitle() =>
        Assert.Equal("Delta for Windows 11", Credit.FromDeviantArtPage("https://www.deviantart.com/niivu/art/Delta-for-Windows-11-1166434583", null)!.Title);

    [Theory]
    [InlineData("https://www.deviantart.com/niivu")]
    [InlineData("https://www.deviantart.com/niivu/gallery")]
    [InlineData("https://evil.example/niivu/art/x-1")]
    public void NotAPost(string url) => Assert.Null(Credit.FromDeviantArtPage(url, "x"));
}
