using WTE.Core;

namespace WTE.Tests;

public class ThemeFileTests
{
    const string Sample = """
        ; Copyright text
        [Theme]
        DisplayName=Glow Night

        [Control Panel\Desktop]
        Wallpaper=%SystemRoot%\Web\Wallpaper\Windows\img19.jpg

        [VisualStyles]
        ColorizationColor=0XC40078D7
        AppMode=Dark
        SystemMode=Dark

        [AppEvents\Schemes]
        Apps\.Default\.Default=ding.wav

        [Control Panel\Cursors]
        Arrow=aero_arrow.cur
        """;

    [Fact]
    public void ReadsTheParts()
    {
        var t = ThemeFile.Parse(Sample, @"C:\x\glow.theme");
        Assert.Equal("Glow Night", t.Name);
        Assert.Equal("#0078D7", t.Accent);
        Assert.Equal("Dark", t.AppMode);
        Assert.EndsWith(@"Web\Wallpaper\Windows\img19.jpg", t.Wallpaper);
        Assert.DoesNotContain("%", t.Wallpaper);
        Assert.True(t.HasSounds);
        Assert.True(t.HasCursors);
    }

    [Fact]
    public void ResourceNameFallsBackToFileName()
    {
        var t = ThemeFile.Parse("[Theme]\nDisplayName=@%SystemRoot%\\System32\\themeui.dll,-2013\n", @"C:\x\aero.theme");
        Assert.Equal("aero", t.Name);
        Assert.Null(t.Wallpaper);
        Assert.Null(t.Accent);
    }

    [Fact]
    public void FindsThemesOnThisPc()
    {
        // Every Windows install ships some (aero.theme at least).
        Assert.NotEmpty(ThemeLibrary.Scan());
    }
}
