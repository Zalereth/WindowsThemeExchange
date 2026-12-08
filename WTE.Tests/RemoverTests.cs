using WTE.Core;

namespace WTE.Tests;

public class RemoverTests : IDisposable
{
    readonly string root = Path.Combine(Path.GetTempPath(), "wte-rm-" + Guid.NewGuid().ToString("N"));
    string Sys => Path.Combine(root, "Resources", "Themes");
    string User => Path.Combine(root, "User", "Themes");

    public RemoverTests()
    {
        Directory.CreateDirectory(Path.Combine(Sys, "aero"));
        Directory.CreateDirectory(Path.Combine(Sys, "Delta", "Wallpapers"));
        Directory.CreateDirectory(Path.Combine(Sys, "Shared"));
        Directory.CreateDirectory(Path.Combine(User, "WTE", "Mine"));
        File.WriteAllText(Path.Combine(Sys, "aero", "aero.msstyles"), "x");
        File.WriteAllText(Path.Combine(Sys, "Delta", "Delta.msstyles"), "x");
        File.WriteAllText(Path.Combine(Sys, "Delta", "Wallpapers", "a.jpg"), "x");
        File.WriteAllText(Path.Combine(Sys, "Shared", "Shared.msstyles"), "x");
        File.WriteAllText(Path.Combine(User, "WTE", "Mine", "pic.jpg"), "x");
    }

    public void Dispose() => Directory.Delete(root, true);

    ThemeFile Theme(string dir, string name, string? style, string? wall)
    {
        var path = Path.Combine(dir, name + ".theme");
        File.WriteAllText(path, $"[Theme]\nDisplayName={name}\n[VisualStyles]\n{(style is null ? "" : "Path=" + style)}\n[Control Panel\\Desktop]\n{(wall is null ? "" : "Wallpaper=" + wall)}\n");
        return ThemeFile.Load(path);
    }

    [Fact]
    public void RemovesAnAftermarketFamilyAndItsFolder()
    {
        var dark = Theme(Sys, "Delta - Dark", Path.Combine(Sys, "Delta", "Delta.msstyles"), Path.Combine(Sys, "Delta", "Wallpapers", "a.jpg"));
        var day = Theme(Sys, "Delta - Day", Path.Combine(Sys, "Delta", "Delta.msstyles"), null);
        var aero = Theme(Sys, "aero", Path.Combine(Sys, "aero", "aero.msstyles"), null);
        var fam = new ThemeFamily("Delta", ThemeSource.Aftermarket, [dark, day]);

        var plan = ThemeRemover.Plan(fam, [dark, day, aero], Sys, User);
        Assert.Equal(2, plan.Files.Count);
        Assert.Equal([Path.Combine(Sys, "Delta")], plan.Folders);
        Assert.True(plan.NeedsAdmin(Sys));

        Assert.Equal(3, ThemeRemover.Execute(plan, Sys, User));
        Assert.False(Directory.Exists(Path.Combine(Sys, "Delta")));
        Assert.True(File.Exists(aero.Path));
        Assert.True(Directory.Exists(Path.Combine(Sys, "aero")));
    }

    [Fact]
    public void KeepsAFolderAnotherThemeUses()
    {
        var a = Theme(Sys, "A", Path.Combine(Sys, "Shared", "Shared.msstyles"), null);
        var b = Theme(User, "B", Path.Combine(Sys, "Shared", "Shared.msstyles"), null);
        var plan = ThemeRemover.Plan(new ThemeFamily("Shared", ThemeSource.Aftermarket, [a]), [a, b], Sys, User);
        Assert.Empty(plan.Folders);
    }

    [Fact]
    public void RemovesMyThemeAndOnlyItsAssets()
    {
        var mine = Theme(User, "Mine", null, Path.Combine(User, "WTE", "Mine", "pic.jpg"));
        var plan = ThemeRemover.Plan(new ThemeFamily("Mine", ThemeSource.Mine, [mine]), [mine], Sys, User);
        Assert.Equal([Path.Combine(User, "WTE", "Mine")], plan.Folders);
        Assert.False(plan.NeedsAdmin(Sys));
        ThemeRemover.Execute(plan, Sys, User);
        Assert.True(Directory.Exists(Path.Combine(User, "WTE")));
        Assert.False(File.Exists(mine.Path));
    }

    [Fact]
    public void NeverRemovesWindowsThemesOrOutsideFolders()
    {
        var aero = Theme(Sys, "aero", Path.Combine(Sys, "aero", "aero.msstyles"), null);
        Assert.Empty(ThemeRemover.Plan(new ThemeFamily("aero", ThemeSource.Windows, [aero]), [aero], Sys, User).Files);
        var outside = Path.Combine(root, "elsewhere");
        Directory.CreateDirectory(outside);
        ThemeRemover.Execute(new RemovalPlan([], [outside, Path.Combine(Sys, "aero")]), Sys, User);
        Assert.True(Directory.Exists(outside));
        Assert.True(Directory.Exists(Path.Combine(Sys, "aero")));
    }
}
