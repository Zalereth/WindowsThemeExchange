using System.Text.Json;
using System.Text.Json.Serialization;

namespace WTE.Core;

/// <summary>The app's settings, kept in %LocalAppData%\WTE\settings.json.</summary>
public sealed class Settings
{
    public static string Folder => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WTE");
    public static string DefaultPath => Path.Combine(Folder, "settings.json");

    /// <summary>When SecureUxTheme was last set up (UTC): it takes effect after the next restart.</summary>
    public DateTime? PatcherSetupAt { get; set; }

    /// <summary>A patcher setup is waiting for a restart (Windows has not started since).</summary>
    [JsonIgnore]
    public bool RestartPending => PatcherSetupAt is { } at && DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64) < at;

    /// <summary>A theme to apply by itself after the restart that finishes the patcher setup.</summary>
    public string? PendingTheme { get; set; }

    /// <summary>The parts of the pending theme to keep as they are (ThemeApplyFlags).</summary>
    public int PendingKeep { get; set; }

    /// <summary>
    /// The app's DeviantArt API key (from deviantart.com/developers), so DeviantArt results show in Discover's own results.
    /// Without it Discover shows DeviantArt in its browser.
    /// </summary>
    public string? DeviantArtClientId { get; set; }
    public string? DeviantArtClientSecret { get; set; }

    /// <summary>Where the window was when it was last closed: left, top, width, height (device-independent pixels).</summary>
    public double[]? WindowBounds { get; set; }
    public bool WindowMaximized { get; set; }

    /// <summary>The page the app was on when it was closed ("Library", "Discover", "Toolkit", "Look", "Create").</summary>
    public string? LastPage { get; set; }

    /// <summary>Look for a new Theme Exchange on GitHub once a day.</summary>
    public bool CheckAppUpdates { get; set; } = true;

    /// <summary>When GitHub was last asked for a new Theme Exchange (UTC).</summary>
    public DateTime? LastAppUpdateCheck { get; set; }

    /// <summary>Open on the page the app was left on (true), or always on Library (false).</summary>
    public bool ReopenLastPage { get; set; } = true;

    /// <summary>At start, look in Downloads for the rest of themes' packs (their tool parts and instructions).</summary>
    public bool ScanDownloadsAtStart { get; set; } = true;

    /// <summary>Pages ease in (also off when Windows is set to show fewer animations).</summary>
    public bool Animations { get; set; } = true;

    /// <summary>Messages show as a notice on pages without a status line.</summary>
    public bool Notices { get; set; } = true;

    /// <summary>The first-run walkthrough was finished (or skipped).</summary>
    public bool WelcomeDone { get; set; }

    /// <summary>When a theme recommends free apps and fonts, set them up without asking (chosen in the walkthrough).</summary>
    public bool AutoSetup { get; set; } = true;

    /// <summary>The theme whose pack parts (StartAllBack style, Windhawk mods, skins…) are set into the tools now.</summary>
    public string? ActiveKit { get; set; }

    /// <summary>Update the tools and Windhawk mods by themselves, once a day, in the background.</summary>
    public bool AutoUpdate { get; set; } = true;

    /// <summary>When the tools were last checked for updates by themselves (UTC).</summary>
    public DateTime? LastAutoUpdate { get; set; }

    /// <summary>Whether the daily update is due: on, and not run in the last 20 hours.</summary>
    public bool AutoUpdateDue(DateTime nowUtc) => AutoUpdate && (LastAutoUpdate is not { } at || nowUtc - at >= TimeSpan.FromHours(20));

    /// <summary>Switch between a day and a night look by the clock (see DayNight).</summary>
    public bool DayNightOn { get; set; }

    /// <summary>When day and night start ("07:00", "19:00").</summary>
    public string DayAt { get; set; } = "07:00";
    public string NightAt { get; set; } = "19:00";

    /// <summary>The .theme for each, or null for Windows' light or dark mode only.</summary>
    public string? DayTheme { get; set; }
    public string? NightTheme { get; set; }

    /// <summary>The folder Scan a folder looked in last (Downloads when never chosen).</summary>
    public string? LastScanFolder { get; set; }

    /// <summary>Put the desktop picture on the lock screen too, whenever a theme is applied.</summary>
    public bool LockScreenFollows { get; set; }

    [JsonIgnore] public string FilePath { get; private set; } = DefaultPath;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public static Settings Load(string? path = null)
    {
        path ??= DefaultPath;
        Settings s;
        try { s = File.Exists(path) ? JsonSerializer.Deserialize<Settings>(File.ReadAllText(path), Json) ?? new() : new(); }
        catch (Exception) { s = new(); }
        s.FilePath = path;
        return s;
    }

    public void Save()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
        File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
    }
}
