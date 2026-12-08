using WTE.Core;

namespace WTE.Tests;

public class ActivityLogTests
{
    static string TempFile() => Path.Combine(Path.GetTempPath(), $"wte-activity-{Guid.NewGuid():N}.json");

    [Fact]
    public void Adds_newest_first_and_keeps_only_the_limit()
    {
        var file = TempFile();
        try
        {
            var log = ActivityLog.Load(file);
            for (var i = 0; i < ActivityLog.Limit + 5; i++) log.Add(ActivityKind.Tool, $"Tool {i}");
            Assert.Equal(ActivityLog.Limit, log.Entries.Count);
            Assert.Equal($"Tool {ActivityLog.Limit + 4}", log.Entries[0].Title);

            var again = ActivityLog.Load(file);
            Assert.Equal(ActivityLog.Limit, again.Entries.Count);
            Assert.Equal(log.Entries[0].Title, again.Entries[0].Title);
            Assert.Equal(ActivityKind.Tool, again.Entries[0].Kind);
        }
        finally { File.Delete(file); }
    }

    [Fact]
    public void A_missing_or_broken_file_is_an_empty_log()
    {
        var file = TempFile();
        Assert.Empty(ActivityLog.Load(file).Entries);
        File.WriteAllText(file, "{ not json");
        try { Assert.Empty(ActivityLog.Load(file).Entries); }
        finally { File.Delete(file); }
    }

    [Fact]
    public void Undo_needs_the_theme_before_it_still_on_this_PC()
    {
        var before = Path.GetTempFileName();
        try
        {
            Assert.True(new ActivityEntry(DateTime.Now, ActivityKind.Applied, "A", Theme: "a.theme", Previous: before).CanUndo);
            Assert.False(new ActivityEntry(DateTime.Now, ActivityKind.Applied, "A", Theme: "a.theme", Previous: before + ".gone").CanUndo);
            Assert.False(new ActivityEntry(DateTime.Now, ActivityKind.Applied, "A", Theme: before, Previous: before).CanUndo);
            Assert.False(new ActivityEntry(DateTime.Now, ActivityKind.Installed, "A", Theme: "a.theme", Previous: before).CanUndo);
        }
        finally { File.Delete(before); }
    }

    [Fact]
    public void Days_read_like_a_person_would_say_them()
    {
        var now = new DateTime(2026, 12, 8, 15, 0, 0);
        Assert.Equal("Today", ActivityLog.DayOf(now.AddHours(-3), now));
        Assert.Equal("Yesterday", ActivityLog.DayOf(now.AddDays(-1), now));
        Assert.Equal(now.AddDays(-3).ToString("dddd"), ActivityLog.DayOf(now.AddDays(-3), now));
        Assert.Equal(new DateTime(2026, 11, 2).ToString("MMMM d"), ActivityLog.DayOf(new DateTime(2026, 11, 2), now));
        Assert.Equal(new DateTime(2025, 11, 2).ToString("MMMM d, yyyy"), ActivityLog.DayOf(new DateTime(2025, 11, 2), now));
    }
}

public class ReadmePictureTests
{
    const string Repo = "someone/aero-theme";

    [Fact]
    public void Skips_badges_and_svgs_for_the_first_screenshot()
    {
        var md = """
            # Aero
            [![Release](https://img.shields.io/github/v/release/someone/aero-theme)](x)
            ![logo](docs/logo.svg)
            ![Build](https://github.com/someone/aero-theme/actions/workflows/build.yml/badge.svg)
            ![Screenshot](images/desktop%20dark.png)
            ![Second](images/two.png)
            """;
        Assert.Equal("https://raw.githubusercontent.com/someone/aero-theme/HEAD/images/desktop%20dark.png", ReadmePicture.First(md, Repo));
    }

    [Theory]
    [InlineData("<p align=\"center\"><img width=\"800\" src=\"./assets/preview.jpg\"></p>", "https://raw.githubusercontent.com/someone/aero-theme/HEAD/assets/preview.jpg")]
    [InlineData("![x](.github/shot.png)", "https://raw.githubusercontent.com/someone/aero-theme/HEAD/.github/shot.png")]
    [InlineData("![x](/shots/a.webp)", "https://raw.githubusercontent.com/someone/aero-theme/HEAD/shots/a.webp")]
    [InlineData("![x](https://github.com/someone/aero-theme/blob/main/shots/a.png?raw=true)", "https://raw.githubusercontent.com/someone/aero-theme/main/shots/a.png")]
    [InlineData("<img src=\"https://github.com/user-attachments/assets/3f2a-11\" />", "https://github.com/user-attachments/assets/3f2a-11")]
    [InlineData("![x](https://i.imgur.com/abc.jpeg \"title\")", "https://i.imgur.com/abc.jpeg")]
    public void Reads_markdown_and_html_pictures(string md, string expected) =>
        Assert.Equal(expected, ReadmePicture.First(md, Repo));

    [Theory]
    [InlineData("No pictures here.")]
    [InlineData("![ko-fi](https://ko-fi.com/img/githubbutton_sm.svg)")]
    [InlineData("![chart](https://api.star-history.com/svg?repos=someone/aero-theme)")]
    [InlineData("[a link](images/shot.png)")]
    public void Nothing_when_there_is_no_screenshot(string md) => Assert.Null(ReadmePicture.First(md, Repo));
}
