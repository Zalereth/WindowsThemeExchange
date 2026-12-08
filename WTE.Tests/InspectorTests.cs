using System.IO.Compression;
using WTE.Core;

namespace WTE.Tests;

public class InspectorTests
{
    static string Zip(string name, params string[] files)
    {
        var dir = Path.Combine(Path.GetTempPath(), $"insp-{Guid.NewGuid():N}");
        Directory.CreateDirectory(dir);
        var path = Path.Combine(dir, name);
        using var z = ZipFile.Open(path, ZipArchiveMode.Create);
        foreach (var f in files)
        {
            var (rel, text) = f.Split('|') is [var r, var t] ? (r, t) : (f, "x");
            using var w = new StreamWriter(z.CreateEntry(rel.Replace('\\', '/')).Open());
            w.Write(text);
        }
        return path;
    }

    static void Gone(string zip) { try { Directory.Delete(Path.GetDirectoryName(zip)!, true); } catch (Exception) { } }

    [Fact]
    public void ReadsACompletePackWithoutExtractingIt()
    {
        var zip = Zip("pop_for_windows_11_by_niivu_dndxrw8.zip",
            @"POP\Themes\POP Dark.theme|[Theme]\nDisplayName=POP Dark\n",
            @"POP\Themes\POP Light.theme",
            @"POP\Themes\POP\POP.msstyles",
            @"POP\StartAllBack\POP SAB Black.msstyles",
            @"POP\Windhawk Mods\Windows 11 Taskbar Styler.txt|theme: POP\n",
            @"POP\xoblite\xoblite.rc",
            @"POP\Fonts\Geist.ttf",
            @"POP\Wallpapers\mountain.jpg",
            @"POP\Wallpapers\preview.jpg",
            @"POP\install.exe",
            @"..\evil.txt");
        try
        {
            var c = PackInspector.Inspect(zip, null);
            Assert.Equal(2, c.Themes.Count);
            Assert.Single(c.Kit.SabStyles);
            Assert.Single(c.Kit.Mods);
            Assert.NotNull(c.Kit.Xoblite);
            Assert.Single(c.Kit.Fonts);
            Assert.Equal([@"POP\Wallpapers\mountain.jpg"], c.Wallpapers);
            Assert.Equal([@"POP\install.exe"], c.Programs);
            Assert.Equal("Complete theme pack", c.Kind);
            Assert.Equal("niivu", c.Author);
            Assert.StartsWith("Pop for windows 11 by niivu", c.Title);
        }
        finally { Gone(zip); }
    }

    [Fact]
    public void KnowsAnIconPackIsOnlyAnIconPack()
    {
        var files = new List<string> { @"Kuyen Icons\computer.ico", @"Kuyen Icons\user-trash.ico", @"Kuyen Icons\user-trash-full.ico", @"Kuyen Icons\network.ico", @"Kuyen Icons\user-home.ico" };
        for (int i = 0; i < 10; i++) files.Add($@"Kuyen Icons\Apps\app{i}.ico");
        var zip = Zip("kuyen_icons.zip", [.. files]);
        try
        {
            var c = PackInspector.Inspect(zip, null);
            Assert.Equal("Icon pack", c.Kind);
            var set = Assert.Single(c.IconSets);
            Assert.Equal(15, set.Count);
            Assert.Equal(@"Kuyen Icons\computer.ico", set.Desktop[DesktopIcon.ThisPC]);
            Assert.Equal(@"Kuyen Icons\user-trash-full.ico", set.Desktop[DesktopIcon.RecycleBinFull]);
            Assert.Equal(@"Kuyen Icons\user-trash.ico", set.Desktop[DesktopIcon.RecycleBinEmpty]);
            Assert.Equal(@"Kuyen Icons\user-home.ico", set.Desktop[DesktopIcon.UserFiles]);
            Assert.Empty(c.Themes);
        }
        finally { Gone(zip); }
    }

    [Fact]
    public void MapsPointersFromTheInstallFileOrTheirNames()
    {
        var inf = "[Scheme.Reg]\nHKCU,\"Control Panel\\Cursors\\Schemes\",\"%SCHEME_NAME%\",,\"%10%\\%CUR_DIR%\\%pointer%,%10%\\%CUR_DIR%\\%help%,%10%\\%CUR_DIR%\\%work%,%10%\\%CUR_DIR%\\%busy%,%10%\\%CUR_DIR%\\%cross%,%10%\\%CUR_DIR%\\%text%\"\n" +
                  "[Strings]\nSCHEME_NAME = \"Volantes\"\npointer = \"a.cur\"\nhelp = \"b.cur\"\nwork = \"c.ani\"\nbusy = \"d.ani\"\ncross = \"e.cur\"\ntext = \"f.cur\"\n";
        var byInf = CursorSchemes.Map([@"V\a.cur", @"V\b.cur", @"V\c.ani", @"V\d.ani", @"V\e.cur", @"V\f.cur"], inf);
        Assert.Equal(@"V\a.cur", byInf["Arrow"]);
        Assert.Equal(@"V\d.ani", byInf["Wait"]);
        Assert.Equal(@"V\f.cur", byInf["IBeam"]);

        var byName = CursorSchemes.Map([@"x\Normal.cur", @"x\Busy.ani", @"x\Text.cur", @"x\Link.cur", @"x\Unavailable.cur"], null);
        Assert.Equal(5, byName.Count);
        Assert.Equal(@"x\Link.cur", byName["Hand"]);
        Assert.Equal(@"x\Unavailable.cur", byName["No"]);
    }

    [Fact]
    public void ListsADownloadOnceWhenItWasAlsoExtracted()
    {
        var zip = Zip("cursors_pack.zip", @"Set\Normal.cur", @"Set\Busy.ani", @"Set\Text.cur", @"Set\Link.cur", @"Set\Unavailable.cur", @"Set\Help.cur");
        var dir = Path.GetDirectoryName(zip)!;
        try
        {
            ZipFile.ExtractToDirectory(zip, Path.Combine(dir, "cursors_pack"));
            Directory.CreateDirectory(Path.Combine(dir, "Some App"));
            foreach (var n in new[] { "a.exe", "b.exe", "c.dll", "d.exe" }) File.WriteAllText(Path.Combine(dir, "Some App", n), "x");
            File.WriteAllText(Path.Combine(dir, "Some App", "banner.png"), "x");
            var found = PackInspector.Find(dir, null);
            var c = Assert.Single(found);
            Assert.Equal(zip, c.Source);
            Assert.Equal("Cursor pack", c.Kind);
        }
        finally { Gone(zip); }
    }
}
