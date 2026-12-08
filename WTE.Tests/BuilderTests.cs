using WTE.Core;

namespace WTE.Tests;

public class BuilderTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "wte-build-" + Guid.NewGuid().ToString("N"));
    public BuilderTests() => Directory.CreateDirectory(dir);
    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void SeveralPicturesMakeASlideshow()
    {
        var pics = new[] { "a.jpg", "b.jpg", "c.png" }.Select(n => { var p = Path.Combine(dir, n); File.WriteAllBytes(p, [1]); return p; }).ToList();
        var file = ThemeWriter.Save(new ThemeDraft { Name = "Show", Wallpapers = pics, SlideshowMinutes = 10, SlideshowShuffle = false }, null, Path.Combine(dir, "Themes"));
        var ini = Ini.Parse(File.ReadAllText(file));
        Assert.Equal("600000", ini["Slideshow"]["Interval"]);
        Assert.Equal("0", ini["Slideshow"]["Shuffle"]);
        Assert.EndsWith(@"WTE\Show", ini["Slideshow"]["ImagesRootPath"]);
        Assert.EndsWith(@"WTE\Show\c.png", ini["Slideshow"]["Item2Path"]);
        Assert.EndsWith(@"WTE\Show\a.jpg", ThemeFile.Load(file).Wallpaper);
        Assert.True(File.Exists(ini["Slideshow"]["Item1Path"]));
    }

    [Fact]
    public void OnePictureIsNoSlideshow()
    {
        var p = Path.Combine(dir, "only.jpg");
        File.WriteAllBytes(p, [1]);
        var text = File.ReadAllText(ThemeWriter.Save(new ThemeDraft { Name = "One", Wallpapers = [p] }, null, Path.Combine(dir, "Themes")));
        Assert.DoesNotContain("[Slideshow]", text);
    }

    [Fact]
    public void TakesCursorsIconsAndSoundsFromOtherThemes()
    {
        const string cursors = """
            [Theme]
            DisplayName=C
            [Control Panel\Cursors]
            Arrow=%SystemRoot%\Resources\Themes\Delta\Cursors\a.cur
            """;
        const string icons = """
            [CLSID\{20D04FE0-3AEA-1069-A2D8-08002B30309D}\DefaultIcon]
            DefaultValue=%SystemRoot%\Resources\Themes\Delta\Icons\pc.ico
            """;
        const string sounds = """
            [Sounds]
            SchemeName=Calm
            [AppEvents\Schemes\Apps\.Default\.Default\.Current]
            DefaultValue=C:\s.wav
            """;
        var baseText = """
            [Theme]
            DisplayName=Old
            [Control Panel\Cursors]
            Arrow=old.cur
            [Sounds]
            SchemeName=Old
            """;
        var text = ThemeWriter.ToText(new ThemeDraft { Name = "Mix", BaseText = baseText, CursorsFrom = cursors, IconsFrom = icons, SoundsFrom = sounds }, [], null);
        var t = ThemeFile.Parse(text, "mix.theme");
        var ini = Ini.Parse(text);
        Assert.EndsWith(@"Delta\Cursors\a.cur", ini[@"Control Panel\Cursors"]["Arrow"]);
        Assert.True(t.HasIcons);
        Assert.True(t.HasSounds);
        Assert.Equal("Calm", ini["Sounds"]["SchemeName"]);
        Assert.Equal("Mix", t.Name);
        Assert.Single(System.Text.RegularExpressions.Regex.Matches(text, @"\[Control Panel\\Cursors\]"));
    }
}
