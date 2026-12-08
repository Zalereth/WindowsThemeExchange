using System.Collections.Concurrent;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WTE.Core;
using ActivityKind = WTE.Core.ActivityKind;

namespace WTE.App;

/// <summary>Small helpers for colors and brushes.</summary>
public static class Ui
{
    public static SolidColorBrush Brush(string hex)
    {
        try
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
            b.Freeze();
            return b;
        }
        catch (FormatException) { return Brushes.Gray; }
    }

    public static Color ColorOf(string hex)
    {
        try { return (Color)ColorConverter.ConvertFromString(hex); } catch (FormatException) { return Colors.Gray; }
    }

    /// <summary>A gradient from a color to a darker shade: the stand-in when a theme has no wallpaper.</summary>
    public static Brush Gradient(string hex)
    {
        var c = ColorOf(hex);
        var dark = Color.FromRgb((byte)(c.R * 0.25), (byte)(c.G * 0.25), (byte)(c.B * 0.25));
        var g = new LinearGradientBrush(c, dark, 45);
        g.Freeze();
        return g;
    }

    public static string Hex(Color c) => $"#{c.R:X2}{c.G:X2}{c.B:X2}";
}

/// <summary>Wallpaper thumbnails, decoded small and off the UI thread, kept once loaded.</summary>
public static class Thumbs
{
    static readonly ConcurrentDictionary<string, Task<ImageSource?>> cache = new(StringComparer.OrdinalIgnoreCase);

    public static Task<ImageSource?> LoadAsync(string? file, int width)
    {
        if (file is null) return Task.FromResult<ImageSource?>(null);
        return cache.GetOrAdd($"{width}|{file}", _ => Task.Run(() => Load(file, width)));
    }

    public static ImageSource? Load(string file, int width)
    {
        if (!File.Exists(file)) return null;
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.UriSource = new Uri(file);
            img.DecodePixelWidth = width;
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch (Exception) { return null; }
    }

    public static void Forget(string file)
    {
        foreach (var k in cache.Keys.Where(k => k.EndsWith("|" + file, StringComparison.OrdinalIgnoreCase))) cache.TryRemove(k, out _);
    }
}

/// <summary>Pictures from the web (search result previews), decoded small, kept once loaded.</summary>
public static class WebThumbs
{
    static readonly HttpClient http = ThemeSearchClient.CreateHttp();
    static readonly ConcurrentDictionary<string, Task<ImageSource?>> cache = new(StringComparer.OrdinalIgnoreCase);

    public static Task<ImageSource?> LoadAsync(string? url, int width)
    {
        if (!Credit.IsWebLink(url)) return Task.FromResult<ImageSource?>(null);
        var key = $"{width}|{url}";
        return cache.GetOrAdd(key, k => Task.Run(async () =>
        {
            var img = await Load(url!, width);
            if (img is null) cache.TryRemove(key, out _); // try again next time
            return img;
        }));
    }

    static readonly ConcurrentDictionary<string, Task<string?>> shots = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The first screenshot in a GitHub repository's README, or null.</summary>
    public static Task<string?> ReadmeShotAsync(string repo) => shots.GetOrAdd(repo, r => Task.Run(async () =>
    {
        foreach (var url in ReadmePicture.ReadmeUrls(r))
        {
            try
            {
                await gate.WaitAsync();
                string text;
                try
                {
                    using var res = await http.GetAsync(url);
                    if (!res.IsSuccessStatusCode) continue;
                    text = await res.Content.ReadAsStringAsync();
                }
                finally { gate.Release(); }
                return ReadmePicture.First(text, r);
            }
            catch (Exception) { return null; }
        }
        return null;
    }));

    // A few at a time: sites refuse many pictures at once (GitHub answers "too many requests").
    static readonly SemaphoreSlim gate = new(4);

    static async Task<ImageSource?> Load(string url, int width)
    {
        try
        {
            byte[] bytes;
            await gate.WaitAsync();
            try { bytes = await http.GetByteArrayAsync(url); }
            finally { gate.Release(); }
            var img = new BitmapImage();
            img.BeginInit();
            img.StreamSource = new MemoryStream(bytes);
            img.DecodePixelWidth = width;
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.CreateOptions = BitmapCreateOptions.IgnoreColorProfile;
            img.EndInit();
            img.Freeze();
            return img;
        }
        catch (Exception) { return null; }
    }
}

/// <summary>Applying themes and installing packs: the parts that touch Windows.</summary>
public static class ThemeActions
{
    /// <summary>Raised to show a web page in the app's own browser (nothing opens outside the app).</summary>
    public static event Action<string>? BrowseRequested;

    /// <summary>Shows what is happening during long steps (text), or nothing (null).</summary>
    public static event Action<string?>? Working;

    /// <summary>Raised when SecureUxTheme was installed, removed or changed.</summary>
    public static event Action? PatcherChanged;

    /// <summary>Raised after a theme was applied.</summary>
    public static event Action? Applied;

    /// <summary>
    /// Applies a theme. Aftermarket styles go through SecureUxTheme, set up here automatically when it is missing:
    /// SecureUxTheme 4 needs no configuration, Windows' own theme manager loads the style once it is installed and Windows
    /// has restarted. When a restart is still needed, the theme is queued and applies by itself after it.
    /// Returns a status line, or null when the user cancelled.
    /// </summary>
    public static async Task<string?> ApplyAsync(Window owner, ThemeFile t, ThemeApplyFlags keep = ThemeApplyFlags.None)
    {
        if (t.StyleMissing)
        {
            MessageBox.Show(owner, $"This theme uses a visual style that is not on this PC:\n\n{t.VisualStyle}\n\nImport its pack again to fix it.",
                "Can't apply", MessageBoxButton.OK, MessageBoxImage.Error);
            return null;
        }
        var fit = Compatibility.Check(t.MadeFor, App.Machine.Release);
        if (fit is Fit.Older or Fit.Newer)
        {
            var r = MessageBox.Show(owner,
                $"{t.Name} was made for Windows 11 {t.MadeFor!.Name}; this PC runs {App.Machine.Release?.Name}. Its visual style may look wrong here.\n\nApply it anyway?",
                "Made for another Windows release", MessageBoxButton.YesNo, MessageBoxImage.Warning);
            if (r != MessageBoxResult.Yes) return null;
        }

        if (t.IsAftermarket)
        {
            if (App.Settings.RestartPending)
            {
                QueueAfterRestart(t, keep);
                return AskRestart(owner, $"SecureUxTheme is installed and starts working after a restart. {t.Name} will apply by itself when Windows starts again.")
                    ?? $"{t.Name} will apply by itself after you restart Windows.";
            }
            if (App.Patcher.Kind == PatcherKind.SecureUxThemeLegacy)
            {
                // Version 3 still loads styles, but needs its old tool and breaks with Windows updates: move to version 4.
                var r = MessageBox.Show(owner,
                    "This PC has an old SecureUxTheme (version 3). Theme Exchange can upgrade it to version 4 now: Windows asks for " +
                    $"administrator permission once, then restart, and {t.Name} applies by itself.\n\n" +
                    "Yes: upgrade, then apply.   No: apply now with the old version.",
                    "Upgrade SecureUxTheme", MessageBoxButton.YesNoCancel, MessageBoxImage.Question);
                if (r == MessageBoxResult.Cancel) return null;
                if (r == MessageBoxResult.Yes)
                {
                    var setup = await SetupAndRecordAsync();
                    if (!setup.Ok) return setup.Message;
                    QueueAfterRestart(t, keep);
                    return AskRestart(owner, $"SecureUxTheme 4 is set up. Restart Windows to finish: {t.Name} applies by itself when Windows starts again.")
                        ?? $"SecureUxTheme 4 is set up. {t.Name} will apply by itself after you restart Windows.";
                }
            }
            else if (!App.Patcher.CanLoadAftermarket)
            {
                var r = MessageBox.Show(owner,
                    $"{t.Name} uses an aftermarket visual style. Windows loads these only with SecureUxTheme, a free, open-source helper by namazso.\n\n" +
                    "Theme Exchange will set it up for you now. Windows asks for administrator permission once; then restart, and " +
                    $"{t.Name} applies by itself.",
                    "Set up SecureUxTheme", MessageBoxButton.OKCancel, MessageBoxImage.Information);
                if (r != MessageBoxResult.OK) return null;
                var setup = await SetupAndRecordAsync();
                if (!setup.Ok) return setup.Message;
                QueueAfterRestart(t, keep);
                return AskRestart(owner, $"SecureUxTheme is set up. Restart Windows to finish: {t.Name} applies by itself when Windows starts again.")
                    ?? $"SecureUxTheme is set up. {t.Name} will apply by itself after you restart Windows.";
            }
        }
        return await ApplyNowAsync(t, keep);
    }

    /// <summary>Applies through Windows' theme manager, as Settings does it, but without opening Settings.</summary>
    /// <summary>Tells the window a theme was applied elsewhere (Restore), so the "In use" marks follow.</summary>
    public static void NotifyApplied() => Applied?.Invoke();

    public static async Task<string> ApplyNowAsync(ThemeFile t, ThemeApplyFlags keep = ThemeApplyFlags.None)
    {
        try
        {
            Working?.Invoke($"Applying {t.Name}…");
            var before = ThemeApplier.CurrentThemePath();
            // "Restore Windows default" can offer the theme from before Theme Exchange.
            InstallRecord.Current.RememberThemeBefore(before);
            await Task.Run(() => ThemeApplier.Apply(t.Path, keep));
            if (App.Settings.LockScreenFollows && !keep.HasFlag(ThemeApplyFlags.IgnoreBackground)) await LockScreenPicture.FollowWallpaperAsync();
            ActivityLog.Current.Add(ActivityKind.Applied, t.Name, KeptText(keep), t.Path, before);
            Applied?.Invoke();
            return $"Applied {t.Name}.";
        }
        catch (Exception ex) { return $"Windows could not apply {t.Name}: {ex.Message}"; }
        finally { Working?.Invoke(null); }
    }

    /// <summary>"Kept your wallpaper and pointers", for the activity list; null when the whole theme was applied.</summary>
    static string? KeptText(ThemeApplyFlags keep)
    {
        var kept = new List<string>();
        if (keep.HasFlag(ThemeApplyFlags.IgnoreBackground)) kept.Add("wallpaper");
        if (keep.HasFlag(ThemeApplyFlags.IgnoreColor)) kept.Add("accent color");
        if (keep.HasFlag(ThemeApplyFlags.IgnoreCursor)) kept.Add("pointers");
        if (keep.HasFlag(ThemeApplyFlags.IgnoreSound)) kept.Add("sounds");
        if (keep.HasFlag(ThemeApplyFlags.IgnoreDesktopIcons)) kept.Add("desktop icons");
        return kept.Count == 0 ? null
            : "Kept your " + (kept.Count == 1 ? kept[0] : string.Join(", ", kept.Take(kept.Count - 1)) + " and " + kept[^1]);
    }

    /// <summary>Installs SecureUxTheme 4 (removing version 3 first), records it, and recovers when it fails half way.</summary>
    public static async Task<SetupResult> SetupAndRecordAsync()
    {
        Working?.Invoke(App.Patcher.Kind == PatcherKind.SecureUxThemeLegacy
            ? "Removing SecureUxTheme 3 and installing version 4… This takes about a minute."
            : "Installing SecureUxTheme… This takes about a minute.");
        try
        {
            var result = await SetupPatcherAsync();
            if (result.Ok)
            {
                App.Settings.PatcherSetupAt = DateTime.UtcNow;
                App.Settings.Save();
                if (result.Installed) { InstallRecord.Current.Patcher = true; InstallRecord.Current.Save(); }
            }
            else if (result.RemovedOld)
            {
                // Version 3 is gone but 4 did not install: switch to Windows' own theme, so the next start is clean.
                try { await Task.Run(() => ThemeApplier.Apply(Patcher.SafeTheme())); } catch (Exception) { }
                result = result with { Message = result.Message + " Version 3 was removed, so Theme Exchange switched to a Windows theme for now. Try again." };
            }
            App.Patcher = Patcher.Detect();
            PatcherChanged?.Invoke();
            return result;
        }
        finally { Working?.Invoke(null); }
    }

    const string RunOnceKey = @"Software\Microsoft\Windows\CurrentVersion\RunOnce";
    const string RunOnceName = "WTE apply theme";

    /// <summary>Remembers a theme to apply once Windows restarts, and has Windows start this app hidden to apply it.</summary>
    public static void QueueAfterRestart(ThemeFile t, ThemeApplyFlags keep)
    {
        App.Settings.PendingTheme = t.Path;
        App.Settings.PendingKeep = (int)keep;
        App.Settings.Save();
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(RunOnceKey);
            k.SetValue(RunOnceName, $"\"{Environment.ProcessPath}\" --apply-pending");
        }
        catch (Exception) { } // the app also applies it the next time it starts
    }

    /// <summary>Applies the queued theme, once Windows has restarted since SecureUxTheme was set up. Returns a status line, or null.</summary>
    public static async Task<string?> ApplyPendingAsync()
    {
        if (App.Settings.PendingTheme is not { } path || App.Settings.RestartPending) return null;
        var keep = (ThemeApplyFlags)App.Settings.PendingKeep;
        App.Settings.PendingTheme = null;
        App.Settings.PendingKeep = 0;
        App.Settings.Save();
        try
        {
            using var k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(RunOnceKey, writable: true);
            k?.DeleteValue(RunOnceName, throwOnMissingValue: false);
        }
        catch (Exception) { }
        if (!File.Exists(path)) return null;
        return await ApplyNowAsync(ThemeFile.Load(path), keep);
    }

    /// <summary>Offers to restart Windows now. Returns a status line when restarting, else null.</summary>
    public static string? AskRestart(Window? owner, string why)
    {
        var r = owner is null
            ? MessageBox.Show(why + "\n\nRestart now? Save your work in other apps first.", "Restart to finish", MessageBoxButton.YesNo, MessageBoxImage.Question)
            : MessageBox.Show(owner, why + "\n\nRestart now? Save your work in other apps first.",
            "Restart to finish", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (r != MessageBoxResult.Yes) return null;
        return Restart();
    }

    /// <summary>Restarts Windows in a few seconds, without showing any window.</summary>
    public static string Restart()
    {
        try
        {
            Process.Start(new ProcessStartInfo("shutdown.exe", "/r /t 3") { CreateNoWindow = true, UseShellExecute = false });
            return "Restarting Windows…";
        }
        catch (Exception ex) { return $"Could not restart: {ex.Message}"; }
    }

    public static string StagingRoot =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "WTE", "Staging");

    /// <summary>
    /// Runs a hidden, elevated copy of this app with <paramref name="args"/>. Windows shows its administrator prompt;
    /// nothing else appears. Returns the exit code, or null when the user declined the prompt.
    /// </summary>
    public static async Task<int?> RunElevatedAsync(string args)
    {
        try
        {
            var psi = new ProcessStartInfo(Environment.ProcessPath!, args) { UseShellExecute = true, Verb = "runas", WindowStyle = ProcessWindowStyle.Hidden };
            using var p = Process.Start(psi)!;
            await p.WaitForExitAsync();
            return p.ExitCode;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return null; }
    }

    /// <summary>Copies a staged pack into Windows' themes folder from an elevated copy of this app.</summary>
    /// <returns>Null on success, else what went wrong.</returns>
    /// <param name="restorePoint">Make a Windows restore point first (the theme's instructions ask for one), in the same
    /// administrator step, so there is still only one prompt.</param>
    /// <param name="restoreResult">Null when the restore point was made, else why not (when one was asked for).</param>
    public static async Task<string?> InstallElevatedAsync(StagedPack staged, bool restorePoint = false, Action<string?>? restoreResult = null)
    {
        var err = staged.Folder + ".error.txt";
        var restore = staged.Folder + ".restore.txt";
        try
        {
            var code = await RunElevatedAsync($"--install \"{staged.Folder}\"{(restorePoint ? " --restore-point" : "")}");
            if (code is null) return "Cancelled: Windows needs administrator permission to add themes.";
            if (restorePoint && File.Exists(restore))
            {
                var r = File.ReadAllText(restore);
                restoreResult?.Invoke(r == "ok" ? null : r);
            }
            if (code == 0) return null;
            return File.Exists(err) ? File.ReadAllText(err) : $"The installer stopped with code {code}.";
        }
        catch (Exception ex) { return ex.Message; }
        finally
        {
            try { Directory.Delete(staged.Folder, true); File.Delete(err); File.Delete(restore); } catch (Exception) { }
        }
    }

    /// <summary>Removes SecureUxTheme 3 if present and installs version 4, from a hidden elevated copy of this app.</summary>
    public static async Task<SetupResult> SetupPatcherAsync()
    {
        var result = Path.Combine(Settings.Folder, $"setup-{Guid.NewGuid():N}.json");
        Directory.CreateDirectory(Settings.Folder);
        try
        {
            var code = await RunElevatedAsync($"--setup-patcher \"{result}\"");
            if (code is null) return new(false, "Cancelled: setting up SecureUxTheme needs administrator permission.", false, false);
            return SetupResult.Load(result) ?? new(false, $"The setup stopped with code {code}.", false, false);
        }
        catch (Exception ex) { return new(false, ex.Message, false, false); }
        finally { try { File.Delete(result); } catch (Exception) { } }
    }

    /// <summary>Shows a web page in the app's own browser.</summary>
    public static void OpenUrl(string url)
    {
        if (Credit.IsWebLink(url)) BrowseRequested?.Invoke(url);
    }
}
