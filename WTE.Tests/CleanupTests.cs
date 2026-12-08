using System.Runtime.InteropServices;
using WTE.Core;

namespace WTE.Tests;

public class CleanupTests
{
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    static extern bool CreateHardLinkW(string newFile, string existing, nint security);

    /// <summary>A themes folder like Windows': its own themes and aero folder, two added themes, and a stray theme file.</summary>
    static string Folder(out string store)
    {
        var root = Path.Combine(Path.GetTempPath(), "wte-clean-" + Guid.NewGuid().ToString("N")[..8]);
        var themes = Path.Combine(root, "Themes");
        store = Path.Combine(root, "store");
        Directory.CreateDirectory(Path.Combine(themes, "aero"));
        Directory.CreateDirectory(store);
        foreach (var n in new[] { "aero", "aerolite", "dark", "spotlight", "themeA", "themeB", "themeC", "themeD" })
            File.WriteAllText(Path.Combine(themes, n + ".theme"), "[Theme]\nDisplayName=" + n);
        File.WriteAllText(Path.Combine(themes, "aero", "aero.msstyles"), "style");

        Directory.CreateDirectory(Path.Combine(themes, "Delta"));
        File.WriteAllText(Path.Combine(themes, "Delta", "Delta.msstyles"), new string('x', 2048));
        foreach (var v in new[] { "Delta - Dark", "Delta - Day" })
            File.WriteAllText(Path.Combine(themes, v + ".theme"),
                $"[Theme]\nDisplayName={v}\n[VisualStyles]\nPath=%SystemRoot%\\resources\\Themes\\Delta\\Delta.msstyles\n".Replace("%SystemRoot%\\resources\\Themes", themes));
        Directory.CreateDirectory(Path.Combine(themes, "Nano"));
        File.WriteAllText(Path.Combine(themes, "Nano", "nano.msstyles"), "x");
        File.WriteAllText(Path.Combine(themes, "rioo Dark NA.theme"), "[Theme]\nDisplayName=rioo");
        File.WriteAllText(Path.Combine(themes, "rioo.theme"), "[Theme]\nDisplayName=rioo");

        // A Windows theme under a name this app does not know: kept because the component store has a second link to it.
        File.WriteAllText(Path.Combine(store, "future.theme"), "[Theme]");
        CreateHardLinkW(Path.Combine(themes, "future.theme"), Path.Combine(store, "future.theme"), 0);
        return themes;
    }

    [Fact]
    public void ListsAddedThemesByFolderAndKeepsWindowsOwn()
    {
        var themes = Folder(out _);
        try
        {
            var items = ThemeCleanup.Find(themes, Path.Combine(themes, "Delta - Dark.theme"));
            Assert.Equal(["Delta", "Nano", "rioo"], items.Select(i => i.Name));
            var delta = items[0];
            Assert.Equal(2, delta.Themes);
            Assert.True(delta.InUse);
            Assert.Equal([Path.Combine(themes, "Delta")], delta.Folders);
            Assert.Equal(0, items[1].Themes);   // a folder no theme uses
            Assert.Equal(2, items[2].Themes);   // theme files without a folder, grouped by name
            Assert.DoesNotContain(items.SelectMany(i => i.Files), f => Path.GetFileName(f) is "aero.theme" or "dark.theme" or "future.theme");
        }
        finally { Directory.Delete(Path.GetDirectoryName(themes)!, true); }
    }

    [Fact]
    public void RemovesAllButWindowsOwnAndNothingElsewhere()
    {
        var themes = Folder(out var store);
        try
        {
            var outside = Path.Combine(store, "mine.theme");
            File.WriteAllText(outside, "[Theme]");
            var items = ThemeCleanup.Find(themes, null);
            // A plan that also names Windows' own files and a file outside the folder: those are refused.
            var plan = new RemovalPlan(
                items.SelectMany(i => i.Files).Concat([Path.Combine(themes, "aero.theme"), Path.Combine(themes, "future.theme"), outside]).ToList(),
                items.SelectMany(i => i.Folders).Concat([Path.Combine(themes, "aero")]).ToList());
            ThemeCleanup.Execute(plan, themes);

            var left = Directory.EnumerateFileSystemEntries(themes).Select(Path.GetFileName).Order().ToList();
            Assert.Equal(["aero", "aero.theme", "aerolite.theme", "dark.theme", "future.theme", "spotlight.theme", "themeA.theme", "themeB.theme", "themeC.theme", "themeD.theme"], left);
            Assert.True(File.Exists(outside));
            Assert.Empty(ThemeCleanup.Find(themes, null));
        }
        finally { Directory.Delete(Path.GetDirectoryName(themes)!, true); }
    }
}
