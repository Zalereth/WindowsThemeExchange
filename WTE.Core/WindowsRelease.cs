using Microsoft.Win32;
using System.Text.RegularExpressions;

namespace WTE.Core;

/// <summary>A Windows 11 release ("24H2") and the build number it shipped as.</summary>
/// <param name="Family">Releases with the same family share a code base (22H2/23H2, 24H2/25H2), so a visual style made
/// for one works on the other. Aftermarket .msstyles files usually break across families.</param>
public sealed record WindowsRelease(string Name, int Build, int Family)
{
    /// <summary>The major Windows 11 releases, oldest first.</summary>
    public static readonly IReadOnlyList<WindowsRelease> All =
    [
        new("21H2", 22000, 1),
        new("22H2", 22621, 2),
        new("23H2", 22631, 2),
        new("24H2", 26100, 3),
        new("25H2", 26200, 3),
        new("26H2", 26300, 4),
    ];

    /// <summary>The release a build belongs to: the newest one whose build is not above it. Null before Windows 11.</summary>
    public static WindowsRelease? ForBuild(int build) =>
        build < 22000 ? null : All.Last(r => r.Build <= build);

    public static WindowsRelease? ForName(string name) =>
        All.FirstOrDefault(r => r.Name.Equals(name, StringComparison.OrdinalIgnoreCase));

    /// <summary>Finds a release named in some text, such as a folder in a theme pack ("Windows 11 24H2", "22621+").</summary>
    public static WindowsRelease? FindIn(string text)
    {
        var name = Regex.Match(text, @"(?<![0-9A-Za-z])(2[0-9]H[12])(?![0-9A-Za-z])", RegexOptions.IgnoreCase);
        if (name.Success && ForName(name.Groups[1].Value) is { } r) return r;
        var build = Regex.Match(text, @"(?<![0-9])(2[2-9][0-9]{3})(?![0-9])");
        return build.Success ? ForBuild(int.Parse(build.Groups[1].Value)) : null;
    }

    /// <summary>The Windows this app runs on.</summary>
    public static SystemInfo Current()
    {
        var build = Environment.OSVersion.Version.Build;
        string? display = null;
        int ubr = 0;
        if (OperatingSystem.IsWindows())
        {
            try
            {
                using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion");
                display = k?.GetValue("DisplayVersion") as string;
                ubr = k?.GetValue("UBR") is int u ? u : 0;
            }
            catch (Exception) { }
        }
        return new SystemInfo(build, ubr, display, ForBuild(build));
    }
}

/// <summary>The running Windows: build, update revision, Windows' own name for the release, and the release.</summary>
public sealed record SystemInfo(int Build, int Revision, string? DisplayVersion, WindowsRelease? Release)
{
    public bool IsWindows11 => Build >= 22000;
    /// <summary>Newer than every release this app knows (an Insider build).</summary>
    public bool IsNewerThanKnown => Build > WindowsRelease.All[^1].Build;
    public string Describe() =>
        IsWindows11 ? $"Windows 11 {DisplayVersion ?? Release?.Name} · build {Build}.{Revision}" : $"Windows build {Build} (not Windows 11)";
}

/// <summary>Whether something made for one Windows release will work on another.</summary>
public enum Fit { Same, SameFamily, Unknown, Older, Newer }

public static class Compatibility
{
    public static Fit Check(WindowsRelease? madeFor, WindowsRelease? running) =>
        madeFor is null || running is null ? Fit.Unknown
        : madeFor.Name == running.Name ? Fit.Same
        : madeFor.Family == running.Family ? Fit.SameFamily
        : madeFor.Build < running.Build ? Fit.Older
        : Fit.Newer;

    public static string Describe(Fit fit, WindowsRelease? madeFor) => fit switch
    {
        Fit.Same => $"Made for {madeFor!.Name}: matches this PC",
        Fit.SameFamily => $"Made for {madeFor!.Name}: should work here",
        Fit.Older => $"Made for {madeFor!.Name}: may look broken on this Windows",
        Fit.Newer => $"Made for {madeFor!.Name}: newer than this Windows",
        _ => "Check that it supports your Windows release",
    };
}
