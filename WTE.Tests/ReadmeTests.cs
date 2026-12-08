using WTE.Core;

namespace WTE.Tests;

public class ReadmeTests
{
    // The instructions that come with niivu's POP! theme, as shipped.
    const string Pop = """
        POP! for Windows 11 by niivu

        Changelog:

        * DECEMBER 05 2026 v1.6 - Released to public.

        #####----------#####

        📋 Prerequisites

        Before installing the theme, make sure your system is prepared to run third-party visual styles safely:

        Create a System Restore Point before modifying any system files.

        Patch Windows for Custom Themes: Install SecureUxTheme or UltraUXThemePatcher.

        Recommended Customization Tools:
        	[StartAllBack] — For classic taskbar, start menu, and explorer styling.
        	[MicaForEveryone] — For title bar backdrop effects.
        	[Windhawk] — For advanced taskbar and explorer mods.
        	[xoblite] — For the custom right-click menu.
        	[WiinMac Dock] — A custom dock for Windows 11

        🤝 Credits & Acknowledgments

        Theme Colors:
        Nimbus: (mangosango) - https://www.deviantart.com/mangosango/art/Nimbus---SSC-%2713-369791162
        POP!: (angelessey) - https://www.deviantart.com/angelessey/art/POP%21-872280457

        Theme Design & Port: niivu - (https://www.deviantart.com/niivu)

        Icon Designs:
        Delta for Windows: - https://github.com/Delta-Icons/windows
        Kuyen for Linux: - https://github.com/fabianalexisinostroza/Kuyen-icons
        Numix Squared for Linux: - https://github.com/numixproject/numix-icon-theme-square

        Fonts:  Geist Mono, Bricolage Grotesque

        Wallpapers in the preview by oviotti https://www.deviantart.com/oviotti/art/A-Nothing-Mountain---Wallpapers-1414576949

        Cursors: Posy's improved cursors for Windows - https://www.michieldb.nl/other/cursors/

        Wallpapers included: UNSPLASH

        Community Tools: Community Tools: Special thanks to the developers behind Rainmeter, StartAllBack, Windhawk, MicaForEveryone, WinMac Dock, and xoblite.

        #####----------#####

        ⚠️ Disclaimer

        Always back up your system before applying third-party modifications.
        """;

    [Fact]
    public void FindsWhatTheThemeAsksFor()
    {
        var r = PackReadme.Read(Pop);
        Assert.True(r.WantsPatcher);
        Assert.True(r.WantsRestorePoint);
        Assert.Equal(["startallback", "windhawk", "micaforeveryone", "rainmeter", "winmacdock", "xoblite"], r.Tools.Select(t => t.Id));
        Assert.Equal(["Geist Mono", "Bricolage Grotesque"], r.Fonts);
        Assert.Equal("POP! for Windows 11 by niivu", r.Title);
    }

    [Fact]
    public void ReadsEveryCreditWithItsMakerAndLink()
    {
        var c = PackReadme.Read(Pop).Credits;
        Assert.Contains(new ReadmeCredit("Theme Colors", "Nimbus", "mangosango", "https://www.deviantart.com/mangosango/art/Nimbus---SSC-%2713-369791162"), c);
        Assert.Contains(new ReadmeCredit("Theme Colors", "POP!", "angelessey", "https://www.deviantart.com/angelessey/art/POP%21-872280457"), c);
        Assert.Contains(c, x => x.Role == "Theme Design & Port" && x.Author == "niivu" && x.Url == "https://www.deviantart.com/niivu");
        Assert.Contains(new ReadmeCredit("Icon Designs", "Delta for Windows", "Delta-Icons", "https://github.com/Delta-Icons/windows"), c);
        Assert.Contains(c, x => x.Role == "Icon Designs" && x.Author == "numixproject");
        Assert.Contains(c, x => x.Author == "oviotti" && x.What == "Wallpapers in the preview");
        Assert.Contains(c, x => x.Role == "Cursors" && x.Author == "Posy" && x.Url == "https://www.michieldb.nl/other/cursors/");
        Assert.Contains(c, x => x.Role == "Wallpapers included" && x.What == "UNSPLASH");
        Assert.Contains(c, x => x.Role == "Fonts" && x.What == "Geist Mono, Bricolage Grotesque");
        Assert.DoesNotContain(c, x => x.Role.Contains("Disclaimer"));
    }

    [Fact]
    public void FontsComeFromTheirMakers()
    {
        Assert.Equal("vercel/geist-font", Companions.FontFor("Geist Mono").Source);
        var b = Companions.FontFor("Bricolage Grotesque");
        Assert.Equal("https://api.github.com/repos/google/fonts/contents/ofl/bricolagegrotesque", b.Source);
        Assert.Equal("https://fonts.google.com/specimen/Bricolage+Grotesque", b.Page);
    }

    [Fact]
    public void ToolsKnowHowTheyInstall()
    {
        Assert.Equal(InstallWay.Winget, Companions.ById("windhawk")!.Way);
        Assert.True(Companions.ById("startallback")!.Paid);
        Assert.Equal(InstallWay.GitHubRelease, Companions.ById("winmacdock")!.Way);
        Assert.Equal(InstallWay.WebPortable, Companions.ById("xoblite")!.Way);
        Assert.True(PackReadme.Read("Just a theme. Enjoy!").IsEmpty);
    }

    [Fact]
    public void PacksKeepTheirInstructions()
    {
        var src = Path.Combine(Path.GetTempPath(), "wte-readme-" + Guid.NewGuid().ToString("N"));
        var stage = src + "-stage";
        try
        {
            Directory.CreateDirectory(Path.Combine(src, "Themes", "POP"));
            File.WriteAllText(Path.Combine(src, "README-NIIVU-v1.6.txt"), Pop);
            File.WriteAllText(Path.Combine(src, "Themes", "POP.theme"), "[Theme]\nDisplayName=POP\n[VisualStyles]\nPath=%ResourceDir%\\Themes\\POP\\POP.msstyles\n");
            File.WriteAllText(Path.Combine(src, "Themes", "POP", "POP.msstyles"), "x");
            var staged = ThemePack.Stage(src, stage, WindowsRelease.ForName("25H2"));
            Assert.Contains("Posy's improved cursors", staged.Readme);
            Assert.False(File.Exists(Path.Combine(staged.Folder, "README-NIIVU-v1.6.txt"))); // read, never installed
        }
        finally
        {
            try { Directory.Delete(src, true); Directory.Delete(stage, true); } catch (Exception) { }
        }
    }

    const string Bouquet = """
        Bouquet 11 by niivu (DEC 16 2025)
        (https://www.deviantart.com/niivu)

        TOOLS (Windows 11 Explorer)

        -UltraUXThemePatcher, SecureUXTheme or Windhawk's UXTheme hook to be able to use custom themes.
        -StartAllBack or Explorer Patcher.
        -OldNewExplorer -  (optional)
        -MicaForEveryone - used for the title bars color.
        -Tacky-Borders - used to customize Windows borders.  Radius = 0 (Square) color is #1E2E36 border_width: 4 border_offset: -1
        -Windhawk - to change icon themes
        -Winaero Tweaker - Help to change sidebar icons

        CREDITS - https://www.reddit.com/r/unixporn/comments/7xahak/2bwm_bouquet/#lightbox

        -niivu
        """;

    [Fact]
    public void KnowsAlternativesAndTheAuthorsSettings()
    {
        var r = PackReadme.Read(Bouquet);
        Assert.Contains(r.Choices, g => g.SequenceEqual(["startallback", "explorerpatcher"]));
        Assert.Contains(r.Tools, t => t.Id == "tackyborders");
        Assert.Contains(r.Tools, t => t.Id == "winaerotweaker");
        Assert.Contains("Radius = 0", r.ToolNotes["tackyborders"]);
        Assert.Equal("used for the title bars color.", r.ToolNotes["micaforeveryone"].Split(" - ")[1]);
        Assert.Contains(r.Credits, c => c.Url!.StartsWith("https://www.reddit.com/r/unixporn") && c.What == "reddit.com");
    }

    [Fact]
    public void PrefersTheLinkedAuthorOverWordsAfterBy()
    {
        var r = PackReadme.Read("Credits:\nRainmeter: Clock + Media Player skins by the late adni18 https://www.deviantart.com/adni18\n");
        var c = Assert.Single(r.Credits);
        Assert.Equal(("Rainmeter", "adni18"), (c.Role, c.Author));
        var pop = PackReadme.Read(Pop).Credits;
        Assert.Contains(pop, x => x.What == "Wallpapers in the preview" && x.Role == "Credit");
        Assert.Contains(pop, x => x.Role == "Community Tools" && x.What.StartsWith("Special thanks"));
    }

    [Fact]
    public void OneCreditPerPersonAndWork()
    {
        var r = PackReadme.Read("Credits:\nby niivu https://www.deviantart.com/niivu\nniivu - https://www.deviantart.com/niivu/gallery\n");
        var c = Assert.Single(r.Credits);
        Assert.Equal(("", "niivu"), (c.What, c.Author));
    }
}