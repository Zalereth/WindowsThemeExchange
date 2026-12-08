using WTE.Core;

namespace WTE.Tests;

public class ToolkitTests
{
    [Fact]
    public void ReadsWingetsTable()
    {
        var output = string.Join("\n",
            "   - \\ ",
            "Name                 Id                               Version    Available  Source",
            "---------------------------------------------------------------------------------",
            "Mica For Everyone    MicaForEveryone.MicaForEveryone  2.0.6.0               winget",
            "Winaero Tweaker      winaero.tweaker                  1.64.2.0   1.65.0.0   winget",
            "Some App With Spaces ARP\\Machine\\X64\\{GUID}         1.0",
            "");
        var rows = Toolkit.ParseWingetList(output).ToDictionary(r => r.Id);
        Assert.Equal(("2.0.6.0", (string?)null), (rows["MicaForEveryone.MicaForEveryone"].Version, rows["MicaForEveryone.MicaForEveryone"].Available));
        Assert.Equal(("1.64.2.0", "1.65.0.0"), (rows["winaero.tweaker"].Version, rows["winaero.tweaker"].Available));
    }

    [Fact]
    public void ComparesVersions()
    {
        Assert.True(Toolkit.IsNewer("v1.6.1", "1.6.0"));
        Assert.True(Toolkit.IsNewer("1.10", "1.9.9"));
        Assert.False(Toolkit.IsNewer("v1.6.0", "1.6"));
        Assert.Equal("1.6.0", Toolkit.Clean("v1.6.0"));
    }

    [Fact]
    public void ReadsBorderSettingsFromTheAuthorsNote()
    {
        var s = ToolSettings.TackyFrom("Tacky-Borders - used to customize Windows borders.  Radius = 0 (Square) color is #1E2E36 border_width: 4 border_offset: -1");
        Assert.Equal("4", s["border_width"]);
        Assert.Equal("-1", s["border_offset"]);
        Assert.Equal("Square", s["border_radius"]);
        Assert.Equal("\"#1E2E36\"", s["active_color"]);
        Assert.Empty(ToolSettings.TackyFrom("Tacky-Borders - for borders"));
    }

    [Fact]
    public void WritesOnlyThoseSettingsAndKeepsTheRest()
    {
        var file = Path.Combine(Path.GetTempPath(), $"tacky-{Guid.NewGuid():N}.yaml");
        try
        {
            File.WriteAllText(file, string.Join("\n",
                "watch_config_changes: True",
                "global:",
                "  # border_width: Width",
                "  border_width: 3",
                "  border_radius: Auto",
                "  active_color:",
                "    colors: [\"#6274e7\", \"#8752a3\"]",
                "  inactive_color:",
                "    colors: [\"#30304f\", \"#363c69\"]",
                "window_rules:",
                "  - match: Class",
                ""));
            ToolSettings.ApplyTacky(new() { ["border_width"] = "4", ["border_radius"] = "Square", ["active_color"] = "\"#1E2E36\"" }, file);
            var text = File.ReadAllText(file);
            Assert.Contains("  border_width: 4", text);
            Assert.Contains("  border_radius: Square", text);
            Assert.Contains("  active_color: \"#1E2E36\"", text);
            Assert.DoesNotContain("#6274e7", text); // the old gradient went with its key
            Assert.Contains("#30304f", text);       // other keys stay
            Assert.Contains("window_rules:", text);
            Assert.True(File.Exists(file + ".before-theme-exchange"));
        }
        finally { File.Delete(file); File.Delete(file + ".before-theme-exchange"); }
    }

    [Fact]
    public void ReadsSystemFileCheckerResult()
    {
        Assert.Equal(SfcOutcome.Clean, SystemCheck.Outcome("Verification 100% complete.\r\n\r\nWindows Resource Protection did not find any integrity violations.", 0));
        Assert.Equal(SfcOutcome.Repaired, SystemCheck.Outcome("Windows Resource Protection found corrupt files and successfully repaired them.", 0));
        Assert.Equal(SfcOutcome.NotRepaired, SystemCheck.Outcome("Windows Resource Protection found corrupt files but was unable to fix some of them.", 0));
        Assert.Equal(SfcOutcome.Failed, SystemCheck.Outcome("Windows Resource Protection could not perform the requested operation.", 1));
        Assert.Equal(SfcOutcome.Failed, SystemCheck.Outcome("", 5));
    }
}