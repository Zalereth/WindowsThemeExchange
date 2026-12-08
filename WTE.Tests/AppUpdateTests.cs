using System.Security.Cryptography;
using System.Text;
using WTE.Core;

namespace WTE.Tests;

public class AppUpdateTests
{
    static string Release(string tag, string asset = "ThemeExchange-win-x64.exe", bool prerelease = false, string? digest = "sha256:ABCDEF", string? url = null) => $$"""
        {
          "tag_name": "{{tag}}", "draft": false, "prerelease": {{(prerelease ? "true" : "false")}},
          "html_url": "https://github.com/Zalereth/WindowsThemeExchange/releases/tag/{{tag}}",
          "body": "What changed",
          "assets": [
            { "name": "ThemeExchange-win-arm64.exe", "size": 10,
              "browser_download_url": "https://github.com/Zalereth/WindowsThemeExchange/releases/download/{{tag}}/ThemeExchange-win-arm64.exe" },
            { "name": "{{asset}}", "size": 1234, {{(digest is null ? "" : $"\"digest\": \"{digest}\",")}}
              "browser_download_url": "{{url ?? $"https://github.com/Zalereth/WindowsThemeExchange/releases/download/{tag}/{asset}"}}" }
          ]
        }
        """;

    [Theory]
    [InlineData("v1.2.0", "1.2.0")]
    [InlineData("1.2", "1.2.0")]
    [InlineData("V2.0.1-beta", "2.0.1")]
    [InlineData("v3", "3.0.0")]
    [InlineData("latest", null)]
    [InlineData("", null)]
    public void Reads_version_tags(string tag, string? expected) => Assert.Equal(expected, AppUpdate.ParseTag(tag)?.ToString());

    [Fact]
    public void Finds_a_newer_release_for_this_processor()
    {
        var r = AppUpdate.Read(Release("v1.1.0"), new Version(1, 0, 0), "win-x64");
        Assert.NotNull(r);
        Assert.Equal(new Version(1, 1, 0), r!.Version);
        Assert.Equal("ThemeExchange-win-x64.exe", r.AssetName);
        Assert.Equal("abcdef", r.Sha256);
        Assert.Equal(1234, r.Size);
        Assert.EndsWith("/v1.1.0/ThemeExchange-win-x64.exe", r.DownloadUrl);
    }

    [Fact]
    public void Nothing_when_not_newer_a_prerelease_or_no_file_for_this_PC()
    {
        Assert.Null(AppUpdate.Read(Release("v1.0.0"), new Version(1, 0, 0), "win-x64"));
        Assert.Null(AppUpdate.Read(Release("v0.9.0"), new Version(1, 0, 0), "win-x64"));
        Assert.Null(AppUpdate.Read(Release("v2.0.0", prerelease: true), new Version(1, 0, 0), "win-x64"));
        Assert.Null(AppUpdate.Read(Release("v2.0.0", asset: "Something.zip"), new Version(1, 0, 0), "win-x64"));
    }

    [Fact]
    public void Only_downloads_from_this_apps_own_releases()
    {
        Assert.Null(AppUpdate.Read(Release("v2.0.0", url: "https://example.com/ThemeExchange-win-x64.exe"), new Version(1, 0, 0), "win-x64"));
        Assert.Null(AppUpdate.Read(Release("v2.0.0", url: "https://github.com/someone-else/WindowsThemeExchange/releases/download/v2.0.0/ThemeExchange-win-x64.exe"),
            new Version(1, 0, 0), "win-x64"));
    }

    [Fact]
    public void Without_GitHubs_digest_the_checksum_is_left_to_find()
    {
        var r = AppUpdate.Read(Release("v1.1.0", digest: null), new Version(1, 0, 0), "win-x64");
        Assert.NotNull(r);
        Assert.Null(r!.Sha256);
    }

    [Fact]
    public void Checks_files_and_swaps_the_running_exe_aside()
    {
        var dir = Directory.CreateTempSubdirectory("wte-update-").FullName;
        try
        {
            var exe = Path.Combine(dir, "ThemeExchange.exe");
            var fresh = Path.Combine(dir, "new.exe");
            File.WriteAllText(exe, "old");
            File.WriteAllText(fresh, "new");
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes("new")));
            Assert.True(AppUpdate.Matches(fresh, hash.ToLowerInvariant()));
            Assert.False(AppUpdate.Matches(exe, hash));

            AppUpdate.Swap(fresh, exe);
            Assert.Equal("new", File.ReadAllText(exe));
            Assert.Equal("old", File.ReadAllText(exe + ".old"));
            Assert.False(File.Exists(fresh));

            AppUpdate.CleanUp(exe);
            Assert.False(File.Exists(exe + ".old"));
        }
        finally { Directory.Delete(dir, true); }
    }

    [Fact]
    public void A_failed_swap_puts_the_old_exe_back()
    {
        var dir = Directory.CreateTempSubdirectory("wte-update-").FullName;
        try
        {
            var exe = Path.Combine(dir, "ThemeExchange.exe");
            File.WriteAllText(exe, "old");
            Assert.ThrowsAny<IOException>(() => AppUpdate.Swap(Path.Combine(dir, "missing.exe"), exe));
            Assert.Equal("old", File.ReadAllText(exe));
            Assert.False(File.Exists(exe + ".old"));
        }
        finally { Directory.Delete(dir, true); }
    }
}
