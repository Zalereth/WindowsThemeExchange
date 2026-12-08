using WTE.Core;

namespace WTE.Tests;

public class KitTests
{
    static string Pack()
    {
        var root = Path.Combine(Path.GetTempPath(), $"kit-{Guid.NewGuid():N}");
        void Put(string rel, string text = "x") { var p = Path.Combine(root, rel); Directory.CreateDirectory(Path.GetDirectoryName(p)!); File.WriteAllText(p, text); }
        Put(@"StartAllBack\Styles\POP SAB Black.msstyles");
        Put(@"StartAllBack\Styles\POP SAB White.msstyles");
        Put(@"StartAllBack\Orbs\POP.svg");
        Put(@"Windhawk Mods\Windows 11 Taskbar Styler.txt", "theme: POP\nstyleConstants:\n  - A=1\n");
        Put(@"Windhawk Mods\Windows 11 Taskbar Styler (Blue).txt", "theme: POP Blue\n");
        Put(@"Windhawk Mods\Remove UWP titlebars.txt", "Download from store.  No settings required.");
        Put(@"Windhawk Mods\(NEW) Experimental mods\thing.wh.cpp");
        Put(@"Windhawk Resource Redirect Mod\kuyen POP\theme.ini", "[redirections]\n%SystemRoot%\\System32\\imageres.dll=.\\x.dll\n");
        Put(@"xoblite\xoblite.rc");
        Put(@"xoblite\styles\pop black.style");
        Put(@"POP! Blue_1.6.rmskin");
        Put(@"POP!_1.6.rmskin");
        Put(@"Fonts\GeistMono-VariableFont_wght.ttf");
        Put(@"Windows 11 Themes\POP - Dark.theme");
        Put(@"setup.exe");
        return root;
    }

    [Fact]
    public void FindsEveryToolPartOfAPack()
    {
        var root = Pack();
        try
        {
            var kit = PackKit.Scan(root);
            Assert.Equal(2, kit.SabStyles.Count);
            Assert.Single(kit.SabOrbs);
            Assert.Equal(3, kit.Mods.Count);
            Assert.False(kit.Mods.Single(m => m.Name == "Remove UWP titlebars").HasSettings);
            Assert.Single(kit.CustomMods);
            Assert.EndsWith("kuyen POP", kit.IconTheme);
            Assert.EndsWith("xoblite", kit.Xoblite);
            Assert.Equal(["Blue"], kit.Variants);
            Assert.Equal(["startallback", "windhawk", "xoblite", "rainmeter"], kit.ToolIds());

            Assert.Equal("POP SAB White.msstyles", Path.GetFileName(kit.SabStyleFor(light: true)));
            Assert.Equal("POP SAB Black.msstyles", Path.GetFileName(kit.SabStyleFor(light: false)));
            Assert.Equal("POP!_1.6.rmskin", Path.GetFileName(kit.SkinFor(null)));
            Assert.Equal("POP! Blue_1.6.rmskin", Path.GetFileName(kit.SkinFor("Blue")));
            Assert.Equal("Windows 11 Taskbar Styler (Blue).txt", Path.GetFileName(kit.ModsFor("Blue").Single(m => m.Name.Contains("Taskbar")).File));
            Assert.Equal("Windows 11 Taskbar Styler.txt", Path.GetFileName(kit.ModsFor(null).Single(m => m.Name.Contains("Taskbar")).File));

            // Programs in a pack are never kept; theme files are not part of the kit.
            Assert.False(PackKit.IsKitPath(@"xoblite\setup.exe"));
            Assert.False(PackKit.IsKitPath(@"Windows 11 Themes\POP - Dark.theme"));
            Assert.True(PackKit.IsKitPath(@"Windhawk Mods\Windows 11 Taskbar Styler.txt"));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void FlattensModSettingsLikeWindhawk()
    {
        var s = Windhawk.Flatten("""
            theme: POP
            styleConstants:
              - // a comment line
              - DockBackground=<SolidColorBrush Color="{ThemeResource PopTaskbarSurface}" />
            controlStyles:
              - target: SystemTray.Stack#NonActivatableStack
                styles:
                  - Visibility=Collapsed
                  - Width=0
            excludedPrograms:
              - ''
            """);
        Assert.Equal("POP", s["theme"]);
        Assert.Equal("// a comment line", s["styleConstants[0]"]);
        Assert.Equal("DockBackground=<SolidColorBrush Color=\"{ThemeResource PopTaskbarSurface}\" />", s["styleConstants[1]"]);
        Assert.Equal("SystemTray.Stack#NonActivatableStack", s["controlStyles[0].target"]);
        Assert.Equal("Width=0", s["controlStyles[0].styles[1]"]);
        Assert.Equal("", s["excludedPrograms[0]"]);
    }

    [Fact]
    public void MergesPackSettingsOverTheModsDefaults()
    {
        var defaults = Windhawk.Defaults("""
            // ==WindhawkModSettings==
            /*
            - radius: 8
              $name: Radius
            - perCornerRadius: ""
            - enabled: true
            - controlStyles:
              - - target: ""
                - styles: [""]
            - xamlDiagnosticsHandling: alert
            */
            // ==/WindhawkModSettings==
            """);
        Assert.True(defaults["radius"].Number);
        Assert.Equal(new ModSetting("1", true), defaults["enabled"]);
        Assert.False(defaults["perCornerRadius"].Number);
        Assert.Contains("controlStyles[0].target", defaults.Keys);   // Windhawk's names, as in its registry
        Assert.Contains("controlStyles[0].styles[0]", defaults.Keys);

        var merged = Windhawk.Merge(defaults, new() { ["radius"] = "10", ["perCornerRadius"] = "10,10,10,10", ["controlStyles[0].target"] = "Taskbar" });
        Assert.Equal(new ModSetting("10", true), merged["radius"]);
        Assert.Equal(new ModSetting("10,10,10,10", false), merged["perCornerRadius"]);
        Assert.Equal("alert", merged["xamlDiagnosticsHandling"].Value);   // defaults the pack leaves out stay
        Assert.Equal("Taskbar", merged["controlStyles[0].target"].Value);
        Assert.DoesNotContain(merged.Keys, k => k.StartsWith("controlStyles") && k != "controlStyles[0].target"); // lists replaced whole
    }

    // The rules below are Windhawk's own (windhawk-core: settings/transform.rs, settings/flatten.rs).
    [Fact]
    public void ReadsModSettingsTheWayWindhawkDoes()
    {
        var d = Windhawk.Defaults("""
            // ==WindhawkModSettings==
            /*
            - corners:
              - topLeft: 8
              - topRight: 0x10
              $name: An object, not a list
            - opacity: 0.85
              $float: true
            - wholeFloat: 1
              $float: true
            - shown: True
            - hidden: FALSE
            - quoted: "12"
            - big: 4294967295
            - ids: [1, 2]
            - rows:
              - - name: a
                - inner:
                  - x: 1
            - empty: []
            */
            // ==/WindhawkModSettings==
            """);
        Assert.Equal(new ModSetting("8", true), d["corners.topLeft"]);       // object fields: "key.field", no index
        Assert.Equal(new ModSetting("16", true), d["corners.topRight"]);     // hex is a number
        Assert.Equal(new ModSetting("0.85", false), d["opacity"]);          // $float: kept as text
        Assert.Equal(new ModSetting("1", false), d["wholeFloat"]);
        Assert.Equal(new ModSetting("1", true), d["shown"]);                // True/FALSE are yes/no
        Assert.Equal(new ModSetting("0", true), d["hidden"]);
        Assert.Equal(new ModSetting("12", false), d["quoted"]);             // quoted: text
        Assert.False(d["big"].Number);                                      // past 32 bits: not a DWORD
        Assert.Equal(new ModSetting("2", true), d["ids[1]"]);
        Assert.Equal(new ModSetting("a", false), d["rows[0].name"]);
        Assert.Equal(new ModSetting("1", true), d["rows[0].inner.x"]);      // an object inside a list item
        Assert.DoesNotContain(d.Keys, k => k.StartsWith("empty"));
    }

    [Fact]
    public void MergesObjectsFieldByFieldAndDropsSettingsTheModDoesNotHave()
    {
        var d = Windhawk.Defaults("""
            // ==WindhawkModSettings==
            /*
            - corners:
              - topLeft: 8
              - topRight: 8
            - enabled: true
            - opacity: "0.5"
              $float: true
            */
            // ==/WindhawkModSettings==
            """);
        var merged = Windhawk.Merge(d, new() { ["corners.topLeft"] = "4", ["enabled"] = "False", ["opacity"] = "0.9", ["notASetting"] = "x" });
        Assert.Equal(new ModSetting("4", true), merged["corners.topLeft"]);
        Assert.Equal(new ModSetting("8", true), merged["corners.topRight"]); // the field the pack left out stays
        Assert.Equal(new ModSetting("0", true), merged["enabled"]);
        Assert.Equal(new ModSetting("0.9", false), merged["opacity"]);
        Assert.False(merged.ContainsKey("notASetting"));
    }

    [Fact]
    public void ListsRainmeterSkinsAndWhichAreShown()
    {
        var root = Path.Combine(Path.GetTempPath(), $"rm-{Guid.NewGuid():N}");
        try
        {
            foreach (var rel in new[] { @"Skins\POP\Clock\Clock.ini", @"Skins\POP\@Resources\Vars.ini", @"Skins\POP\Weather\Weather.ini", @"Skins\illustro\Disk\Disk.ini" })
            {
                var p = Path.Combine(root, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                File.WriteAllText(p, "[Rainmeter]");
            }
            var ini = Path.Combine(root, "Rainmeter.ini");
            File.WriteAllText(ini, "[Rainmeter]\nActive=1\n[POP\\Clock]\nActive=1\n[POP\\Weather]\nActive=0\n[illustro\\Disk]\nWindowX=4\n");
            var skins = ToolControl.RainmeterSkins(Path.Combine(root, "Skins"), ini);
            Assert.Equal([@"illustro\Disk", @"POP\Clock", @"POP\Weather"], skins.Select(s => s.Config));
            Assert.Equal([false, true, false], skins.Select(s => s.Active));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void KnowsWhichPartsAPackTurnedOn()
    {
        var r = new InstallRecord
        {
            Mods =
            [
                new ModBefore { Id = "installed-by-app", WasInstalled = false },
                new ModBefore { Id = "was-off", WasInstalled = true, WasDisabled = true },
                new ModBefore { Id = "users-own", WasInstalled = true, WasDisabled = false },
            ],
            Skins = [@"C:\x\Skins\POP"],
        };
        Assert.Equal(["installed-by-app", "was-off"], ThemeSwitch.PackMods(r));   // a mod the user had on stays theirs

        var root = Path.Combine(Path.GetTempPath(), $"rm-{Guid.NewGuid():N}");
        try
        {
            foreach (var rel in new[] { @"POP\Clock\Clock.ini", @"Mine\Notes\Notes.ini" })
            {
                var p = Path.Combine(root, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(p)!);
                File.WriteAllText(p, "[Rainmeter]");
            }
            var ini = Path.Combine(root, "Rainmeter.ini");
            File.WriteAllText(ini, "[POP\\Clock]\nActive=1\n[Mine\\Notes]\nActive=1\n");
            Assert.Equal([@"POP\Clock"], ThemeSwitch.PackSkinsShown(r, root, ini));  // the user's own skin stays
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void CreditsOnlyTheThemeThatWasOpened()
    {
        Assert.False(Credit.SameWork("Vibranium11", ["POP", "POP - Dark", "pop_for_windows_11_by_niivu"]));
        Assert.True(Credit.SameWork("POP! For Windows 11", ["POP", "pop_for_windows_11_by_niivu"]));
        Assert.Equal(("NIIVU", "https://www.deviantart.com/niivu"), Credit.SplitAuthor("NIIVU (https://www.deviantart.com/niivu)"));
        Assert.Equal(("NIIVU DESIGNS", (string?)null), Credit.SplitAuthor("NIIVU DESIGNS"));
    }

    [Fact]
    public void KnowsHowEachToolIsControlled()
    {
        Assert.Equal(ToolKind.Mods, ToolControl.KindOf(Companions.ById("windhawk")!));
        Assert.Equal(ToolKind.InExplorer, ToolControl.KindOf(Companions.ById("startallback")!));
        Assert.Equal(ToolKind.Background, ToolControl.KindOf(Companions.ById("rainmeter")!));
        Assert.Equal(ToolKind.Background, ToolControl.KindOf(Companions.ById("xoblite")!));
        Assert.Null(ToolControl.Startup(Companions.ById("windhawk")!));
    }

    [Fact]
    public void LeavesAPacksStartAllBackStyleOnlyWhenItCameFromAPack()
    {
        var kits = Path.Combine(Path.GetTempPath(), $"kits-{Guid.NewGuid():N}");
        var style = Path.Combine(kits, "style_X", "StartAllBack", "Styles", "X SAB.msstyles");
        Directory.CreateDirectory(Path.GetDirectoryName(style)!);
        File.WriteAllText(style, "x");
        using var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(StartAllBack.Key);
        var before = new[] { "TaskbarStyle", "AlterStyle", "OrbBitmap" }.ToDictionary(n => n, n => key.GetValue(n));
        try
        {
            key.SetValue("TaskbarStyle", "Mine.msstyles");
            key.DeleteValue("AlterStyle", false);
            key.DeleteValue("OrbBitmap", false);
            Assert.False(StartAllBack.ClearPackStyle(kits, null));   // a style from elsewhere stays
            Assert.Equal("Mine.msstyles", key.GetValue("TaskbarStyle"));

            key.SetValue("TaskbarStyle", "X SAB.msstyles");
            key.SetValue("AlterStyle", "X SAB.msstyles");
            Assert.True(StartAllBack.ClearPackStyle(kits, null));
            Assert.Null(key.GetValue("TaskbarStyle"));
            Assert.Null(key.GetValue("AlterStyle"));
        }
        finally
        {
            foreach (var (n, v) in before)
                if (v is null) key.DeleteValue(n, false); else key.SetValue(n, v);
            Directory.Delete(kits, true);
        }
    }

    [Fact]
    public void PicksTheStartButtonForTheLook()
    {
        var kit = new PackKit { Root = "" };
        foreach (var size in new[] { "Large", "Medium", "Small" })
            kit.Add($@"StartAllBack\Orbs\DRK 25 - {size}.svg", $@"C:\k\StartAllBack\Orbs\DRK 25 - {size}.svg", () => "");
        Assert.Equal("DRK 25 - Medium.svg", Path.GetFileName(kit.SabOrbFor(light: false)));
    }

    [Fact]
    public void UpdatesOnlyCatalogModsWithANewerVersion()
    {
        var catalog = new Dictionary<string, WindhawkMod>(StringComparer.OrdinalIgnoreCase)
        {
            ["icon-resource-redirect"] = new("icon-resource-redirect", "Resource Redirect", "1.2.0", [], [], []),
            ["Resource Redirect"] = new("icon-resource-redirect", "Resource Redirect", "1.2.0", [], [], []),
            ["windows-11-taskbar-styler"] = new("windows-11-taskbar-styler", "Windows 11 Taskbar Styler", "1.5", [], [], []),
        };
        var installed = new Dictionary<string, string>
        {
            ["icon-resource-redirect"] = "1.1.9",       // older: updated
            ["windows-11-taskbar-styler"] = "1.5",      // same: left
            ["local@my-own-mod"] = "0.1",               // the user's own build: left
            ["not-in-catalog"] = "1.0",                 // unknown: left
            ["Resource Redirect"] = "0.1",              // a name, not an id: left
        };
        var outdated = Windhawk.Outdated(installed, catalog);
        Assert.Equal([("icon-resource-redirect", "1.1.9")], outdated.Select(o => (o.Mod.Id, o.Installed)));
    }

    [Fact]
    public void UpdatesByThemselvesOnceADayUnlessTurnedOff()
    {
        var now = new DateTime(2026, 12, 7, 12, 0, 0, DateTimeKind.Utc);
        Assert.True(new Settings().AutoUpdateDue(now));
        Assert.False(new Settings { LastAutoUpdate = now.AddHours(-3) }.AutoUpdateDue(now));
        Assert.True(new Settings { LastAutoUpdate = now.AddDays(-1) }.AutoUpdateDue(now));
        Assert.False(new Settings { AutoUpdate = false }.AutoUpdateDue(now));
    }
}
