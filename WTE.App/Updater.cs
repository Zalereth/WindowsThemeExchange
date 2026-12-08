using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using WTE.Core;
using ActivityKind = WTE.Core.ActivityKind;

namespace WTE.App;

/// <summary>
/// The app's own updates: asks GitHub once a day (or when asked), says when a new version is ready, and on the user's
/// word downloads it, checks it, puts it in place and starts it.
/// </summary>
public static class Updater
{
    static readonly HttpClient http = AppUpdate.CreateHttp();

    /// <summary>A newer version, once found.</summary>
    public static AppRelease? Available { get; private set; }

    /// <summary>Raised (on the UI thread) when <see cref="Available"/> changes.</summary>
    public static event Action? Changed;

    /// <summary>This start is the first after an update.</summary>
    public static bool JustUpdated { get; private set; }

    /// <summary>The version updated from, when known.</summary>
    public static string? UpdatedFrom { get; private set; }

    /// <summary>At start: tidy up after an update, and keep Settings › Apps › Installed apps showing the right version.</summary>
    public static void AfterStart()
    {
        var exe = Environment.ProcessPath;
        if (exe is not null && File.Exists(exe + ".old"))
        {
            JustUpdated = true;
            try { UpdatedFrom = FileVersionInfo.GetVersionInfo(exe + ".old").ProductVersion?.Split('+')[0]; } catch (Exception) { }
            if (AppSetup.RunningInstalled)
                try { AppSetup.Install(Path.GetFileName(exe), AppUpdate.Current.ToString()); } catch (Exception) { }
            ActivityLog.Current.Add(ActivityKind.Tool, "Theme Exchange",
                $"Updated{(UpdatedFrom is { } from ? $" from {from}" : "")} to {AppUpdate.Current}");
        }
        _ = AppUpdate.CleanUpAsync(exe);
    }

    /// <summary>The daily check, quietly. Returns a line to show when there is something new.</summary>
    public static async Task<string?> DailyAsync()
    {
        var s = App.Settings;
        if (!s.CheckAppUpdates || (s.LastAppUpdateCheck is { } at && DateTime.UtcNow - at < TimeSpan.FromHours(20))) return null;
        try { await CheckAsync(); }
        catch (Exception) { return null; } // offline: next time
        return Available is { } r ? $"Theme Exchange {r.Version} is ready. Update from the button at the top." : null;
    }

    /// <summary>Asks GitHub now. Returns what to tell the user.</summary>
    public static async Task<string> CheckAsync()
    {
        var found = await AppUpdate.CheckAsync(http);
        App.Settings.LastAppUpdateCheck = DateTime.UtcNow;
        App.Settings.Save();
        Available = found;
        Changed?.Invoke();
        return found is null ? $"Theme Exchange {AppUpdate.Current} is the latest version." : $"Theme Exchange {found.Version} is ready to install.";
    }

    /// <summary>
    /// Downloads and installs <see cref="Available"/>, then starts the new version and closes this one.
    /// Returns a problem to show, or null when the app is restarting.
    /// </summary>
    public static async Task<string?> InstallAsync(Window owner, Action<string> status)
    {
        if (Available is not { } release) return "There is no update to install.";
        if (!AppUpdate.CanSelfUpdate(out var why))
        {
            if (MessageBox.Show(owner, why + "\n\nOpen the releases page?", "Update Theme Exchange", MessageBoxButton.YesNo, MessageBoxImage.Information) == MessageBoxResult.Yes)
                ThemeActions.OpenUrl(release.Page);
            return null;
        }
        if (MessageBox.Show(owner, $"Update Theme Exchange to {release.Version}?\n\nIt downloads ({release.Size / 1048576.0:0} MB), checks the file, and opens again where you are. Your themes and settings stay.",
                "Update Theme Exchange", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return null;
        string file;
        try
        {
            file = await AppUpdate.DownloadAsync(http, release, new Progress<double>(p => status($"Downloading Theme Exchange {release.Version}… {p:0%}")));
        }
        catch (Exception ex) { return $"The update could not be downloaded: {ex.Message}"; }
        var exe = Environment.ProcessPath!;
        try
        {
            status("Installing the update…");
            AppUpdate.Swap(file, exe);
        }
        catch (Exception ex) { return $"The update could not be put in place: {ex.Message}"; }
        try
        {
            Process.Start(new ProcessStartInfo(exe) { UseShellExecute = false, WorkingDirectory = Path.GetDirectoryName(exe)! })?.Dispose();
        }
        catch (Exception ex) { return $"Updated, but the new version did not start ({ex.Message}). Open Theme Exchange again."; }
        Application.Current.Shutdown();
        return null;
    }
}
