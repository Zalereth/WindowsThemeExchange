using WTE.Core;

namespace WTE.Tests;

/// <summary>niivu's packs, as laid out in his downloads: the names and formats his tools' settings come in.</summary>
public class NiivuTests
{
    static PackKit Kit(params (string Rel, string Text)[] files)
    {
        var kit = new PackKit { Root = "" };
        foreach (var (rel, text) in files) kit.Add(rel, @"C:\k\" + rel, () => text);
        return kit;
    }

    const string FlatJson = """
        ; Copyright © NIIVU (https://www.deviantart.com/niivu) 2025.
        {
          "theme": "DRK - (by niivu)",
          "controlStyles[0].target": "Rectangle#BackgroundFill",
          "controlStyles[0].styles[0]": "Fill=#191919",
          "controlStyles[15].styles[0]": "Background:=<ImageBrush Stretch=\"Uniform\" ImageSource=\"C:\\Windhawk\\StartOrbs\\DRK 25.png\" />"
        }
        """;

    [Fact]
    public void FindsModsInEveryFolderNameHeUses()
    {
        var kit = Kit(
            (@"Windhwak mods\Windows 11 Taskbar Styler.txt", "theme: Delta\n"),             // the typo
            (@"Windhwak mods\README.txt", "To use the included start icon place the Windhawk folder …"),
            (@"Windhawk Taskbar\Taskbar height and icon size.json", "{\n  \"IconSize\": 16\n}"),
            (@"Windhawk Taskbar\README (niivu).txt", "**Requirements**"),
            (@"Windhawk Mods for Taskbar\Nano Dark - Windows 11 Taskbar Styler.txt", "theme: x\n"),
            (@"Windhawk Windows 11 Taskbar Styler Mods\Windows 11 Taskbar Styler - Dark Mode (dock style).txt", "theme: x\n"),
            (@"Windows 11 Start Menu Styler Mods\Windows 12 Dark Start Menu by niivu.txt", "theme: x\n"),
            (@"Windhawk taskbars\Work Taskbar v2\windows-11-taskbar-styler.txt", "theme: x\n"));
        Assert.Equal(
            ["Windows 11 Taskbar Styler|", "Taskbar height and icon size|", "Windows 11 Taskbar Styler|Nano Dark",
             "Windows 11 Taskbar Styler|Dark Mode (dock style)", "Windows 11 Start Menu Styler|Dark", "windows-11-taskbar-styler|Work Taskbar v2"],
            kit.Mods.Select(m => $"{m.Name}|{m.Variant}"));
        Assert.All(kit.Mods, m => Assert.True(m.HasSettings));
        Assert.True(PackKit.IsKitPath(@"Windhwak mods\Windows 11 Taskbar Styler.txt"));
        Assert.True(PackKit.IsKitPath(@"Windows 11 Start Menu Styler Mods\Windows 12 Dark Start Menu by niivu.txt"));
    }

    [Theory]
    [InlineData("Windows 11 Taskbar Styler (Blue)", "", "Windows 11 Taskbar Styler", "Blue")]
    [InlineData("Windows 11 Taskbar Styler(DARK)", "", "Windows 11 Taskbar Styler", "DARK")]
    [InlineData("Windows 11 Taskbar Styler (with system tray) - Copy", "", "Windows 11 Taskbar Styler", "with system tray")]
    [InlineData("Windows 11 Taskbar Styler - Light Mode", "", "Windows 11 Taskbar Styler", "Light Mode")]
    [InlineData("Taskbar height and icon size", "Windhawk Windows 11 Taskbar Styler Mods", "Taskbar height and icon size", null)]
    [InlineData("Windows 12 Light Start Menu by niivu", "Windows 11 Start Menu Styler Mods", "Windows 11 Start Menu Styler", "Light")]
    public void ReadsTheModAndVariantFromTheName(string file, string folder, string mod, string? variant) =>
        Assert.Equal((mod, variant), PackKit.ParseMod(file, folder));

    [Fact]
    public void PicksTheMatchingVariantForEachMod()
    {
        var kit = Kit(
            (@"Windhawk Windows 11 Taskbar Styler Mods\Windows 11 Taskbar Styler - Dark Mode.txt", "theme: d\n"),
            (@"Windhawk Windows 11 Taskbar Styler Mods\Windows 11 Taskbar Styler - Light Mode.txt", "theme: l\n"),
            (@"Windows 11 Start Menu Styler Mods\Windows 12 Dark Start Menu by niivu.txt", "theme: d\n"),
            (@"Windows 11 Start Menu Styler Mods\Windows 12 Light Start Menu by niivu.txt", "theme: l\n"));
        Assert.Equal("Dark Mode", kit.VariantFor(light: false));
        Assert.Equal("Light Mode", kit.VariantFor(light: true));
        // "Dark Mode" picked: the Start menu's "Dark" goes with it.
        Assert.All(kit.ModsFor("Dark Mode"), m => Assert.Contains("Dark", m.File));
        Assert.All(kit.ModsFor("Light Mode"), m => Assert.Contains("Light", m.File));
        // A light theme with only a DARK variant keeps the standard one.
        Assert.Null(Kit((@"Windhawk Taskbar\Windows 11 Taskbar Styler (DARK).txt", "a: 1\n"), (@"Windhawk Taskbar\Windows 11 Taskbar Styler.txt", "a: 1\n")).VariantFor(light: true));
    }

    [Fact]
    public void ReadsHisJsonSettingsWithTheCopyrightLine()
    {
        var flat = Windhawk.Flatten(FlatJson);
        Assert.Equal("DRK - (by niivu)", flat["theme"]);
        Assert.Equal("Fill=#191919", flat["controlStyles[0].styles[0]"]);
        Assert.Contains(@"C:\Windhawk\StartOrbs\DRK 25.png", flat["controlStyles[15].styles[0]"]);
        Assert.Equal("16", Windhawk.Flatten("{\n  \"IconSize\": 16\n}")["IconSize"]);
    }

    [Fact]
    public void PointsTheStartButtonAtTheKeptPicturesInsteadOfTheRootOfC()
    {
        var orbs = Path.Combine(Path.GetTempPath(), $"orbs-{Guid.NewGuid():N}");
        Directory.CreateDirectory(orbs);
        File.WriteAllText(Path.Combine(orbs, "DRK 25.png"), "x");
        try
        {
            var pack = KitInstaller.PointAtOrbs(Windhawk.Flatten(FlatJson), orbs);
            Assert.Contains($"ImageSource=\"{Path.Combine(orbs, "DRK 25.png")}\"", pack["controlStyles[15].styles[0]"]);
            Assert.Equal("Fill=#191919", pack["controlStyles[0].styles[0]"]);
            // A picture the pack does not have: left as the author wrote it.
            var other = KitInstaller.PointAtOrbs(new() { ["a"] = @"C:\Windhawk\StartOrbs\Other.png" }, orbs);
            Assert.Equal(@"C:\Windhawk\StartOrbs\Other.png", other["a"]);
        }
        finally { Directory.Delete(orbs, true); }

        var kit = Kit((@"Windhawk Taskbar\StartOrbs\DRK 25.png", ""), (@"Windhwak mods\Windhawk\StartOrbs\Delta.png", ""));
        Assert.Equal(@"C:\k\Windhawk Taskbar\StartOrbs", kit.StartOrbs);
        Assert.Empty(kit.SabOrbs);
    }

    [Fact]
    public void PicksTheIconThemeForLightOrDark()
    {
        const string ini = "[redirections]\n";
        var kit = Kit((@"Windhawk Resource Redirect Mod\Windows-12-Dark-Mode\theme.ini", ini), (@"Windhawk Resource Redirect Mod\Windows-12-Light-Mode\theme.ini", ini));
        Assert.EndsWith("Windows-12-Dark-Mode", kit.IconThemeFor(light: false));
        Assert.EndsWith("Windows-12-Light-Mode", kit.IconThemeFor(light: true));
        // DRK's folder has the typo too.
        Assert.EndsWith("DRK 25", Kit((@"Windhwak Resource Redirect\DRK 25\theme.ini", ini)).IconThemeFor(light: true));
    }

    [Fact]
    public void FindsStartAllBackOrbsUnderEveryName()
    {
        var kit = Kit((@"SAB Orbs\cakeOS 2.0 Start Orb - Dark.svg", ""), (@"SAB Orbs\cakeOS 2.0 Start Orb - Light.svg", ""),
            (@"StartAllBack_Orbs\a.png", ""), (@"StartAllBack Orb\b.png", ""), (@"StartAllBack\Orbs\c.svg", ""), (@"Wallpapers\d.png", ""));
        Assert.Equal(5, kit.SabOrbs.Count);
        Assert.EndsWith("Light.svg", kit.SabOrbFor(light: true));
        Assert.EndsWith("Dark.svg", kit.SabOrbFor(light: false));
        Assert.True(PackKit.IsKitPath(@"SAB Orbs\cakeOS 2.0 Start Orb - Dark.svg"));
    }

    [Fact]
    public void FindsTackyBordersConfigsAndPicksLightOrDark()
    {
        var kit = Kit((@"Tacky-borders configs\config - midnight.yaml", "global:\n  border_width: 5\n"),
            (@"Tacky-borders configs\config - sunrise.yaml", "global:\n  border_width: 5\n"));
        Assert.EndsWith("midnight.yaml", kit.BorderConfigFor(light: false));
        Assert.EndsWith("sunrise.yaml", kit.BorderConfigFor(light: true));
        Assert.Contains("tackyborders", kit.ToolIds());

        var japan = Kit((@"Settings\tacky-borders\config.yaml", ""), (@"Settings\tacky-borderS-DARK\config.yaml", ""));
        Assert.Contains("DARK", japan.BorderConfigFor(light: false));
        Assert.DoesNotContain("DARK", japan.BorderConfigFor(light: true));

        var spectrum = Kit((@"settings\Tacky-Borders (dark config).txt", ""), (@"settings\Tacky-Borders (light config).txt", ""));
        Assert.EndsWith("(light config).txt", spectrum.BorderConfigFor(light: true));
        Assert.True(PackKit.IsKitPath(@"settings\Tacky-Borders (dark config).txt"));
        Assert.True(PackKit.IsKitPath(@"Settings\tacky-borders\config.yaml"));
    }

    [Fact]
    public void WritesAWholeBordersConfigOrJustTheNotedSettings()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"tacky-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var config = Path.Combine(dir, "config.yaml");
            File.WriteAllText(config, "watch_config_changes: True\nglobal:\n  border_width: 9\n  border_offset: 0\n");
            var whole = Path.Combine(dir, "config - midnight.yaml");
            File.WriteAllText(whole, "watch_config_changes: True\nglobal:\n  border_width: 5\n  active_color:\n    colors: [\"#000000\"]\n");
            var record = InstallRecord.Load(Path.Combine(dir, "record.json")); // never the real record
            var installer = new KitInstaller(new HttpClient(), record);

            var k1 = new PackKit { Root = dir };
            k1.BorderConfigs.Add(whole);
            Assert.Equal("config - midnight", installer.SetUpBorders(k1, light: false, config));
            Assert.Equal(File.ReadAllText(whole), File.ReadAllText(config));
            Assert.Contains("border_width: 9", File.ReadAllText(config + ".before-theme-exchange"));

            // Kripton's notes: "border_width: 2  border_offset: -1  border_radius: Round  border color : #171A1F".
            var notes = Path.Combine(dir, "Tacky Borders config settings.txt");
            File.WriteAllText(notes, "***Example Config settings for Tacky Borders***\n\nborder_width: 2  \nborder_offset: -1\nborder_radius: Round\n\nborder color : #171A1F\n");
            var k2 = new PackKit { Root = dir };
            k2.BorderConfigs.Add(notes);
            installer.SetUpBorders(k2, light: false, config);
            var text = File.ReadAllText(config);
            Assert.Contains("  border_width: 2", text);
            Assert.Contains("  border_radius: Round", text);
            Assert.Contains("\"#171A1F\"", text);
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void FindsHisGlassConfigsForMaplespesTools()
    {
        const string ini = "[config]\napplyglobal=true\n";
        var kit = Kit((@"Settings\DWMBlurGlass Config.ini", ini), (@"Settings\DWMBlurGlass Config (Dark Mode).ini", ini),
            (@"Settings\ExplorerBlurMica Config (ooptional)\config.ini", "[config]\neffect=1\n"),
            (@"Settings\ExplorerBlurMica Config (ooptional)\README (niivu).txt", "Requirements"),
            (@"Settings\Other.ini", ini));
        Assert.EndsWith("(Dark Mode).ini", kit.BlurConfigFor(light: false));
        Assert.EndsWith("DWMBlurGlass Config.ini", kit.BlurConfigFor(light: true));
        Assert.Single(kit.ExplorerBlurConfigs);
        Assert.Contains(SystemTools.DwmBlurGlass, kit.ToolIds());
        Assert.Contains(SystemTools.ExplorerBlurMica, kit.ToolIds());
        // Tahoe: "DWMBlurGlass\config.ini"; a theme.ini of Resource Redirect is not one.
        Assert.Single(Kit((@"DWMBlurGlass\config.ini", ini)).BlurConfigs);
        Assert.Empty(Kit((@"DWMBlurGlass\config.ini", "[redirections]\n")).BlurConfigs);
        Assert.True(PackKit.IsKitPath(@"Settings\DWMBlurGlass Config (Dark Mode).ini"));
        Assert.True(PackKit.IsKitPath(@"Configs\ExplorerBlurMica\config.ini"));
        Assert.False(PackKit.IsKitPath(@"Settings\Other.ini"));
    }

    [Fact]
    public void SetsUpMaplespesToolsAsTheirOwnInstallersDo()
    {
        var dbg = Companions.ById(SystemTools.DwmBlurGlass)!;
        var ebm = Companions.ById(SystemTools.ExplorerBlurMica)!;
        Assert.Equal(InstallWay.GitHubSystem, dbg.Way);
        Assert.True(dbg.IsOptional && ebm.IsOptional && dbg.IsUnpacked && !dbg.IsPortable);
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "DWMBlurGlass", "data", "config.ini"), SystemTools.ConfigFile(dbg));
        Assert.Equal(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "ExplorerBlurMica", "config.ini"), SystemTools.ConfigFile(ebm));
        Assert.Matches(dbg.Asset!, "DWMBlurGlass_2.3.1_x64.zip");
        Assert.DoesNotMatch(dbg.Asset!, "DWMBlurGlass_2.3.1_pdb.zip");
        Assert.Equal(ToolKind.InWindows, ToolControl.KindOf(dbg));
        Assert.Equal(ToolKind.InExplorer, ToolControl.KindOf(ebm));

        // Its logon task: the user's, highest rights, "runhost"; it parses as XML.
        var xml = SystemTools.TaskXml(@"C:\Program Files\DWMBlurGlass\DWMBlurGlass.exe", "S-1-5-21-1-2-3-1001");
        var doc = System.Xml.Linq.XDocument.Parse(xml);
        System.Xml.Linq.XNamespace t = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        Assert.Equal("runhost", doc.Descendants(t + "Arguments").Single().Value);
        Assert.Equal("HighestAvailable", doc.Descendants(t + "RunLevel").Single().Value);
        Assert.Equal(["S-1-5-21-1-2-3-1001", "S-1-5-21-1-2-3-1001"], doc.Descendants(t + "UserId").Select(u => u.Value));
        Assert.NotEmpty(doc.Descendants(t + "LogonTrigger"));

        // The symbols it needs for this PC's window manager, named as a symbol store names them.
        var symbols = SystemTools.NeededSymbols();
        Assert.Equal(["dwmcore.pdb", "udwm.pdb"], symbols.Select(s => s.Pdb.ToLowerInvariant()));
        Assert.All(symbols, s => Assert.Matches("^[0-9A-F]{33,40}$", s.Id));
    }

    [Fact]
    public async Task UnpacksOnlyTheReleaseFolder()
    {
        var dir = Path.Combine(Path.GetTempPath(), $"stage-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        try
        {
            var zip = Path.Combine(dir, "Release_x64.zip");
            using (var z = System.IO.Compression.ZipFile.Open(zip, System.IO.Compression.ZipArchiveMode.Create))
            {
                foreach (var name in new[] { "ReadMe.txt", "Release/config.ini", "Release/ExplorerBlurMica.dll", "Release/register.cmd", "../evil.dll" })
                    using (var w = new StreamWriter(z.CreateEntry(name).Open())) w.Write("x");
            }
            var staged = Path.Combine(dir, "staged");
            await SystemTools.StageAsync(new HttpClient(), Companions.ById(SystemTools.ExplorerBlurMica)!, zip, staged, "2.1.0", null, default);
            Assert.Equal(new[] { ".wte-version", "config.ini", "ExplorerBlurMica.dll", "register.cmd" },
                Directory.EnumerateFiles(staged).Select(Path.GetFileName).OrderBy(n => n, StringComparer.OrdinalIgnoreCase));
            Assert.Equal("2.1.0", File.ReadAllText(Path.Combine(staged, CompanionInstaller.VersionFile)));
            Assert.False(File.Exists(Path.Combine(dir, "evil.dll")));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void ReadsAllHisHelpFilesMainOneFirst()
    {
        var files = PackInspector.HelpFiles([
            @"Delta\README (ICONS) - niivu.txt",
            @"Delta\DELTA for Windows 11 by niivu.txt",
            @"Delta\Windhwak mods\README.txt",
            @"Delta\Windhwak mods\Windows 11 Taskbar Styler.txt",
            @"Delta\ICONS\How to change the sidebar icons.txt",
            @"Delta\LICENSE.txt",
        ]);
        Assert.Equal(@"Delta\DELTA for Windows 11 by niivu.txt", files[0]);
        Assert.Contains(@"Delta\ICONS\How to change the sidebar icons.txt", files);
        Assert.Contains(@"Delta\Windhwak mods\README.txt", files);
        Assert.DoesNotContain(@"Delta\Windhwak mods\Windows 11 Taskbar Styler.txt", files);
        Assert.DoesNotContain(@"Delta\LICENSE.txt", files);

        Assert.Equal(@"DRK\README (niivu).txt", PackInspector.HelpFiles([@"DRK\Windhawk Taskbar\README (niivu).txt", @"DRK\README (niivu).txt"])[0]);
    }

    [Fact]
    public void ReadsTheFontsHisNotesName()
    {
        var kripton = PackReadme.Read("SCREENSHOT CREDITS - Rainmeter for the top bar. Thick borders are courtesy of Tacky-borders. Font is JetBrains Mono.  Start Menu and taskbar are StartAllBack.");
        Assert.Equal(["JetBrains Mono"], kripton.Fonts);
        var drk = PackReadme.Read("**Requirements**\n\n-Install JetBrainsMono Nerd Font - https://www.nerdfonts.com/font-downloads\n");
        Assert.Equal(["JetBrainsMono Nerd Font"], drk.Fonts);

        var nerd = Companions.FontFor("JetBrainsMono Nerd Font");
        Assert.True(nerd.IsZip);
        Assert.Equal("https://github.com/ryanoasis/nerd-fonts/releases/latest/download/JetBrainsMono.zip", nerd.Source);
        Assert.Matches(nerd.Files!, "JetBrainsMonoNerdFont-Regular.ttf");
        Assert.DoesNotMatch(nerd.Files!, "JetBrainsMonoNerdFontMono-Regular.ttf");
    }
}
