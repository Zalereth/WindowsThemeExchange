using System.IO.Compression;
using WTE.Core;

namespace WTE.Tests;

public class ReleaseTests
{
    [Theory]
    [InlineData(22000, "21H2")]
    [InlineData(22621, "22H2")]
    [InlineData(22631, "23H2")]
    [InlineData(26100, "24H2")]
    [InlineData(26200, "25H2")]
    [InlineData(26300, "26H2")]
    [InlineData(27900, "26H2")]
    public void BuildToRelease(int build, string name) => Assert.Equal(name, WindowsRelease.ForBuild(build)!.Name);

    [Fact]
    public void Windows10IsNotARelease() => Assert.Null(WindowsRelease.ForBuild(19045));

    [Theory]
    [InlineData(@"Themes for Windows 11 24H2\Themes", "24H2")]
    [InlineData(@"22H2-23H2", "22H2")]
    [InlineData(@"Build 22621+", "22H2")]
    [InlineData(@"26100", "24H2")]
    public void FindsReleaseInFolderNames(string text, string name) => Assert.Equal(name, WindowsRelease.FindIn(text)!.Name);

    [Fact]
    public void NoReleaseInPlainNames() => Assert.Null(WindowsRelease.FindIn(@"Delta\Wallpapers 2"));

    [Fact]
    public void Families()
    {
        var r = WindowsRelease.ForName;
        Assert.Equal(Fit.Same, Compatibility.Check(r("24H2"), r("24H2")));
        Assert.Equal(Fit.SameFamily, Compatibility.Check(r("24H2"), r("25H2")));
        Assert.Equal(Fit.SameFamily, Compatibility.Check(r("22H2"), r("23H2")));
        Assert.Equal(Fit.Older, Compatibility.Check(r("22H2"), r("24H2")));
        Assert.Equal(Fit.Newer, Compatibility.Check(r("24H2"), r("21H2")));
        Assert.Equal(Fit.Unknown, Compatibility.Check(null, r("24H2")));
    }

    [Fact]
    public void BestVersionInAPack()
    {
        var offered = new[] { "21H2", "22H2", "24H2" }.Select(n => WindowsRelease.ForName(n)!).ToList();
        Assert.Equal("24H2", ThemePack.Best(offered, WindowsRelease.ForName("25H2")).Name);
        Assert.Equal("22H2", ThemePack.Best(offered, WindowsRelease.ForName("23H2")).Name);
        Assert.Equal("24H2", ThemePack.Best(offered, WindowsRelease.ForName("26H2")).Name);
        Assert.Equal("21H2", ThemePack.Best(offered, WindowsRelease.ForName("21H2")).Name);
    }
}

public class PatcherTests
{
    [Fact]
    public void FindsSecureUxTheme4()
    {
        var s = Patcher.Detect([("Notepad++", "8"), ("SecureUxTheme", "4.0.0")], null, false);
        Assert.Equal(PatcherKind.SecureUxTheme, s.Kind);
        Assert.Equal("4.0.0", s.Version);
    }

    [Fact]
    public void FindsLegacyThemeToolInstall() =>
        Assert.Equal(PatcherKind.SecureUxThemeLegacy, Patcher.Detect([], "SecureUxTheme.dll", true).Kind);

    [Fact]
    public void FindsOtherPatchers() =>
        Assert.Equal(PatcherKind.Other, Patcher.Detect([("UltraUXThemePatcher", "5.0")], null, false).Kind);

    [Fact]
    public void HookWrittenAfterStartNeedsARestart()
    {
        var boot = new DateTime(2026, 12, 6, 13, 30, 0, DateTimeKind.Utc);
        Assert.True(Patcher.NeedsRestart(boot.AddMinutes(6), boot));
        Assert.False(Patcher.NeedsRestart(boot.AddDays(-1), boot));
        Assert.False(Patcher.NeedsRestart(boot.AddSeconds(20), boot)); // written during start-up
        Assert.False(Patcher.NeedsRestart(null, boot));
    }

    [Fact]
    public void NothingFound() => Assert.False(Patcher.Detect([], null, false).CanLoadAftermarket);
}

public class LibraryTests
{
    static ThemeFile T(string name, string? style) => ThemeFile.Parse(
        $"[Theme]\nDisplayName={name}\n[VisualStyles]\n{(style is null ? "" : "Path=" + style)}\n", $@"C:\x\{name}.theme");

    [Fact]
    public void AftermarketThemesGroupByStyleFolder()
    {
        var themes = new[]
        {
            T("Delta - Dark", @"%ResourceDir%\Themes\Delta\Delta - Dark.msstyles"),
            T("Delta - Day", @"%ResourceDir%\Themes\Delta\Delta - Day.msstyles"),
            T("Windows (light)", @"%ResourceDir%\Themes\Aero\Aero.msstyles"),
            T("Glow", null),
        };
        var fams = ThemeLibrary.Families(themes);
        var delta = Assert.Single(fams, f => f.Name == "Delta");
        Assert.Equal(ThemeSource.Aftermarket, delta.Source);
        Assert.Equal(2, delta.Variants.Count);
        Assert.Equal("Dark", ThemeLibrary.VariantName("Delta", delta.Variants[0]));
        Assert.Equal(3, fams.Count);
        Assert.Equal("Delta", fams[0].Name); // aftermarket before Windows' own
    }

    [Fact]
    public void ResourceDirExpands()
    {
        var t = T("Delta - Dark", @"%ResourceDir%\Themes\Delta\Delta - Dark.msstyles");
        Assert.StartsWith(Environment.GetFolderPath(Environment.SpecialFolder.Windows), t.VisualStyle);
        Assert.True(t.IsAftermarket);
        Assert.Equal("Delta", t.StyleFamily);
        Assert.False(T("Aero", @"%ResourceDir%\Themes\Aero\Aero.msstyles").IsAftermarket);
    }
}

public class WriterTests : IDisposable
{
    readonly string dir = Path.Combine(Path.GetTempPath(), "wte-tests-" + Guid.NewGuid().ToString("N"));
    public WriterTests() => Directory.CreateDirectory(dir);
    public void Dispose() => Directory.Delete(dir, true);

    [Fact]
    public void SetValueReplacesAddsAndKeepsTheRest()
    {
        var text = "[A]\nx=1\n; note\n\n[B]\ny=2\n";
        text = ThemeWriter.SetValue(text, "A", "x", "9");
        text = ThemeWriter.SetValue(text, "A", "z", "3");
        text = ThemeWriter.SetValue(text, "C", "w", "4");
        var ini = Ini.Parse(text);
        Assert.Equal("9", ini["A"]["x"]);
        Assert.Equal("3", ini["A"]["z"]);
        Assert.Equal("2", ini["B"]["y"]);
        Assert.Equal("4", ini["C"]["w"]);
        Assert.Contains("; note", text);
    }

    [Fact]
    public void SavedThemeReadsBack()
    {
        var wall = Path.Combine(dir, "pic.jpg");
        File.WriteAllBytes(wall, [1, 2, 3]);
        var d = new ThemeDraft { Name = "Sunset: Pro", Author = "Me", Wallpapers = [wall], Accent = "#FF8800", DarkApps = false };
        var file = ThemeWriter.Save(d, WindowsRelease.ForName("24H2"), Path.Combine(dir, "Themes"));

        var t = ThemeFile.Load(file);
        Assert.Equal("Sunset: Pro", t.Name);
        Assert.Equal("Sunset_ Pro.theme", Path.GetFileName(file));
        Assert.Equal("#FF8800", t.Accent);
        Assert.Equal("Light", t.AppMode);
        Assert.Equal("Dark", t.SystemMode);
        Assert.True(t.MadeWithWte);
        Assert.Equal("24H2", t.MadeFor!.Name);
        Assert.True(File.Exists(t.Wallpaper));
        Assert.False(t.IsAftermarket);
    }

    [Fact]
    public void BaseThemeKeepsCursorsAndDropsSlideshow()
    {
        var baseText = "[Theme]\nDisplayName=Old\n[Control Panel\\Cursors]\nArrow=%SystemRoot%\\Resources\\Themes\\Delta\\Cursors\\a.cur\n[Slideshow]\nInterval=1\n";
        var text = ThemeWriter.ToText(new ThemeDraft { Name = "New", BaseText = baseText }, [@"C:\w.jpg"], null);
        var t = ThemeFile.Parse(text, "x.theme");
        Assert.Equal("New", t.Name);
        Assert.True(t.HasCursors);
        Assert.DoesNotContain("[Slideshow]", text);
    }

    [Fact]
    public void ExportThenImportRoundTrips()
    {
        var wall = Path.Combine(dir, "pic.png");
        File.WriteAllBytes(wall, [1, 2, 3]);
        var zip = Path.Combine(dir, "pack.zip");
        var style = Path.Combine(ThemeFile.ResourceDir, "Themes", "Delta", "Delta - Dark.msstyles");
        var needs = ThemeWriter.Export(new ThemeDraft { Name = "Night", Wallpapers = [wall], VisualStyle = style }, zip, WindowsRelease.ForName("24H2"));
        Assert.Equal(["Delta"], needs);

        var staged = ThemePack.Stage(zip, Path.Combine(dir, "stage"), WindowsRelease.ForName("24H2"));
        Assert.Equal(["Night"], staged.Themes);
        Assert.True(File.Exists(Path.Combine(staged.Folder, "Night", "pic.png")));

        var themes = Path.Combine(dir, "Themes");
        Assert.Equal(2, ThemePack.Install(staged.Folder, themes));
        var t = ThemeFile.Load(Path.Combine(themes, "Night.theme"));
        Assert.EndsWith(@"Resources\Themes\Night\pic.png", t.Wallpaper);
    }

    [Fact]
    public void ImportPicksTheVersionForThisWindowsAndSkipsPrograms()
    {
        var zip = Path.Combine(dir, "multi.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create))
        {
            void Add(string name) { using var s = z.CreateEntry(name).Open(); s.WriteByte(1); }
            Add("Neon/22H2-23H2/Themes/Neon.theme");
            Add("Neon/22H2-23H2/Themes/Neon/Neon.msstyles");
            Add("Neon/24H2/Themes/Neon.theme");
            Add("Neon/24H2/Themes/Neon/Neon.msstyles");
            Add("Neon/24H2/Themes/Neon/en-US/Neon.msstyles.mui");
            Add("Neon/24H2/Themes/Neon/setup.exe");
            Add("../evil.theme");
        }
        var staged = ThemePack.Stage(zip, Path.Combine(dir, "stage"), WindowsRelease.ForName("25H2"));
        Assert.Equal("24H2", staged.Release!.Name);
        Assert.Equal(2, staged.Offered.Count);
        Assert.Equal(3, staged.Files);
        Assert.Equal(1, staged.Skipped);
        Assert.True(File.Exists(Path.Combine(staged.Folder, "Neon", "en-US", "Neon.msstyles.mui")));
        Assert.False(File.Exists(Path.Combine(staged.Folder, "Neon", "setup.exe")));
        Assert.False(File.Exists(Path.Combine(dir, "stage", "evil.theme")));
    }

    [Fact]
    public void ImportWithoutThemesFails()
    {
        var zip = Path.Combine(dir, "empty.zip");
        using (var z = ZipFile.Open(zip, ZipArchiveMode.Create)) z.CreateEntry("readme.txt");
        Assert.Throws<InvalidDataException>(() => ThemePack.Stage(zip, Path.Combine(dir, "stage"), null));
    }
}
