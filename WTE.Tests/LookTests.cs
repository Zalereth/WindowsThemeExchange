using System.Xml.Linq;
using WTE.Core;

namespace WTE.Tests;

public class LookTests
{
    [Theory]
    [InlineData("07:00", "19:00", "06:59", false)]
    [InlineData("07:00", "19:00", "07:00", true)]
    [InlineData("07:00", "19:00", "18:59", true)]
    [InlineData("07:00", "19:00", "19:00", false)]
    // Night shift: "day" from 22:00 to 06:00.
    [InlineData("22:00", "06:00", "23:30", true)]
    [InlineData("22:00", "06:00", "03:00", true)]
    [InlineData("22:00", "06:00", "12:00", false)]
    public void TellsDayFromNight(string day, string night, string now, bool isDay) =>
        Assert.Equal(isDay, DayNight.IsDay(TimeOnly.Parse(now), TimeOnly.Parse(day), TimeOnly.Parse(night)));

    [Fact]
    public void PicksTheThemeForTheTimeOrJustTheMode()
    {
        var s = new Settings { DayAt = "08:00", NightAt = "20:00", DayTheme = @"C:\t\Day.theme", NightTheme = null };
        Assert.Equal((true, @"C:\t\Day.theme"), DayNight.Due(s, new TimeOnly(12, 0)));
        Assert.Equal((false, (string?)null), DayNight.Due(s, new TimeOnly(21, 0)));
        // A time that does not read falls back to 07:00 and 19:00.
        s.DayAt = "soon";
        Assert.True(DayNight.Due(s, new TimeOnly(7, 30)).Day);
    }

    [Fact]
    public void SchedulesBothTimesAndSignIn()
    {
        var xml = DayNight.TaskXml(@"C:\Apps\Theme Exchange\ThemeExchange.exe", new(7, 0), new(19, 30), @"PC\Someone & Co", new DateTime(2026, 12, 7));
        var doc = XDocument.Parse(xml);
        XNamespace ns = "http://schemas.microsoft.com/windows/2004/02/mit/task";
        var starts = doc.Descendants(ns + "CalendarTrigger").Select(t => t.Element(ns + "StartBoundary")!.Value).ToList();
        Assert.Equal(["2026-12-07T07:00:00", "2026-12-07T19:30:00"], starts);
        Assert.Equal(@"PC\Someone & Co", doc.Descendants(ns + "LogonTrigger").Single().Element(ns + "UserId")!.Value);
        Assert.Equal("--switch-mode", doc.Descendants(ns + "Arguments").Single().Value);
        Assert.Equal("true", doc.Descendants(ns + "StartWhenAvailable").Single().Value);
    }

    [Fact]
    public void FindsDriveIconsInIconPacks()
    {
        var found = DesktopIcons.Match([@"x\computer.ico", @"x\drive-harddisk.ico", @"x\folder.ico", @"x\user-trash.ico"]);
        Assert.Equal(@"x\drive-harddisk.ico", found[DesktopIcon.Drives]);
        Assert.Equal(@"x\computer.ico", found[DesktopIcon.ThisPC]);
        Assert.Equal("drives", DesktopIcons.Label(DesktopIcon.Drives));
    }

    [Fact]
    public void NewToolsAreKnownByTheirNames()
    {
        var readme = PackReadme.Read("Get Lively Wallpaper for the animated background, TranslucentTB for the taskbar and Nilesoft Shell for the menu.");
        Assert.Equal(["lively", "translucenttb", "nilesoftshell"], readme.Tools.Select(t => t.Id));
        Assert.True(Companions.ById("nilesoftshell")!.IsOptional);
        Assert.Equal("CharlesMilette.TranslucentTB", Companions.ById("translucenttb")!.Msix);
        // "lively colors" in a description is not the wallpaper app.
        Assert.Empty(PackReadme.Read("Lively colors for a calm desktop.").Tools);
    }
}
