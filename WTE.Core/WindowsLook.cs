using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Security;
using System.Text;
using Microsoft.Win32;

namespace WTE.Core;

/// <summary>
/// Windows' own look switches, the ones Settings › Personalization has: light or dark, accent color on Start and the
/// taskbar and on title bars, transparency, and where the taskbar icons sit. All per user, applied at once.
/// </summary>
public static class WindowsLook
{
    const string Personalize = @"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize";
    const string Dwm = @"Software\Microsoft\Windows\DWM";
    const string Advanced = @"Software\Microsoft\Windows\CurrentVersion\Explorer\Advanced";

    static int Read(string key, string name, int fallback)
    {
        try
        {
            using var k = Registry.CurrentUser.OpenSubKey(key);
            return k?.GetValue(name) is int v ? v : fallback;
        }
        catch (Exception) { return fallback; }
    }

    static void Write(string key, string name, int value)
    {
        using var k = Registry.CurrentUser.CreateSubKey(key);
        k.SetValue(name, value, RegistryValueKind.DWord);
    }

    public static bool AppsLight { get => Read(Personalize, "AppsUseLightTheme", 1) != 0; set { Write(Personalize, "AppsUseLightTheme", value ? 1 : 0); Tell("ImmersiveColorSet"); } }
    public static bool WindowsLight { get => Read(Personalize, "SystemUsesLightTheme", 0) != 0; set { Write(Personalize, "SystemUsesLightTheme", value ? 1 : 0); Tell("ImmersiveColorSet"); } }

    /// <summary>The accent color on Start, the taskbar and the action center. Windows only shows it in dark mode.</summary>
    public static bool AccentOnTaskbar { get => Read(Personalize, "ColorPrevalence", 0) != 0; set { Write(Personalize, "ColorPrevalence", value ? 1 : 0); Tell("ImmersiveColorSet"); } }

    /// <summary>The accent color on title bars and window borders.</summary>
    public static bool AccentOnTitleBars { get => Read(Dwm, "ColorPrevalence", 0) != 0; set { Write(Dwm, "ColorPrevalence", value ? 1 : 0); Tell("ImmersiveColorSet"); } }

    /// <summary>See-through taskbar, Start and windows (Settings › Personalization › Colors › Transparency effects).</summary>
    public static bool Transparency { get => Read(Personalize, "EnableTransparency", 1) != 0; set { Write(Personalize, "EnableTransparency", value ? 1 : 0); Tell("ImmersiveColorSet"); } }

    /// <summary>Taskbar icons on the left, the way Windows 10 had them, instead of centered.</summary>
    public static bool TaskbarLeft { get => Read(Advanced, "TaskbarAl", 1) == 0; set { Write(Advanced, "TaskbarAl", value ? 0 : 1); Tell("TraySettings"); } }

    /// <summary>Home in File Explorer's sidebar (theme authors hide it, with Gallery, for a cleaner sidebar).</summary>
    public static bool SidebarHome { get => Pinned(HomeId); set => Pin(HomeId, value); }
    /// <summary>Gallery in File Explorer's sidebar.</summary>
    public static bool SidebarGallery { get => Pinned(GalleryId); set => Pin(GalleryId, value); }

    public const string HomeId = "{f874310e-b6b7-47dc-bc84-b9e6b38f5903}", GalleryId = "{e88865ea-0e1c-4e20-9aa6-edcd0212c87c}";
    const string PinnedValue = "System.IsPinnedToNameSpaceTree";

    /// <summary>Shown unless this user's copy of the item says otherwise (HKCU\Software\Classes\CLSID\{id}).</summary>
    static bool Pinned(string id) => Read($@"Software\Classes\CLSID\{id}", PinnedValue, 1) != 0;

    /// <summary>Hiding writes 0 for this user only; showing removes it again, back to Windows' own.</summary>
    static void Pin(string id, bool show)
    {
        var path = $@"Software\Classes\CLSID\{id}";
        if (!show) Write(path, PinnedValue, 0);
        else
        {
            using (var k = Registry.CurrentUser.OpenSubKey(path, writable: true)) k?.DeleteValue(PinnedValue, false);
            using var left = Registry.CurrentUser.OpenSubKey(path);
            if (left is { ValueCount: 0, SubKeyCount: 0 }) { left.Dispose(); Registry.CurrentUser.DeleteSubKey(path, false); }
        }
        SHChangeNotify(0x08000000, 0, IntPtr.Zero, IntPtr.Zero); // SHCNE_ASSOCCHANGED: Explorer reads its sidebar again
    }

    [DllImport("shell32.dll")] static extern void SHChangeNotify(int eventId, uint flags, IntPtr item1, IntPtr item2);

    /// <summary>Light or dark for both apps and Windows, as one switch.</summary>
    public static void SetMode(bool light)
    {
        Write(Personalize, "AppsUseLightTheme", light ? 1 : 0);
        Write(Personalize, "SystemUsesLightTheme", light ? 1 : 0);
        Tell("ImmersiveColorSet");
    }

    /// <summary>Tells open windows and the taskbar a setting changed (in the background: a hung window would hold it up).</summary>
    static void Tell(string what) => Task.Run(() =>
    {
        var text = Marshal.StringToHGlobalUni(what);
        try { SendMessageTimeoutW(0xFFFF, 0x001A, 0, text, 0x0002, 2000, out _); } // HWND_BROADCAST, WM_SETTINGCHANGE, SMTO_ABORTIFHUNG
        finally { Marshal.FreeHGlobal(text); }
    });

    [DllImport("user32.dll")]
    static extern nint SendMessageTimeoutW(nint hwnd, uint msg, nint wParam, nint lParam, uint flags, uint timeout, out nint result);
}

/// <summary>The lock screen picture, set the way Settings › Personalization › Lock screen does (per user).</summary>
public static class LockScreenPicture
{
    static string Folder => Path.Combine(Settings.Folder, "LockScreen");

    /// <summary>The desktop picture now: the file Windows was given, or its own copy of it.</summary>
    public static string? CurrentWallpaper()
    {
        var buffer = new StringBuilder(1024);
        if (SystemParametersInfoW(0x0073, (uint)buffer.Capacity, buffer, 0) && buffer.Length > 0 && File.Exists(buffer.ToString()))
            return buffer.ToString(); // SPI_GETDESKWALLPAPER
        var transcoded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"Microsoft\Windows\Themes\TranscodedWallpaper");
        return File.Exists(transcoded) ? transcoded : null;
    }

    /// <summary>Puts the current desktop picture on the lock screen too. Null when it worked.</summary>
    public static Task<string?> FollowWallpaperAsync() =>
        CurrentWallpaper() is { } wall ? SetAsync(wall) : Task.FromResult<string?>("There is no desktop picture to use (a solid color or a slideshow of none).");

    /// <summary>Sets a picture as the lock screen. A copy is used, so the original can move. Null when it worked.</summary>
    public static async Task<string?> SetAsync(string picture)
    {
        try
        {
            Directory.CreateDirectory(Folder);
            var ext = Path.GetExtension(picture) is { Length: > 1 } e ? e : ".jpg";
            // A new name each time: Windows keeps showing the old picture for a file name it has seen.
            var copy = Path.Combine(Folder, $"lock-{DateTime.UtcNow.Ticks}{ext}");
            File.Copy(picture, copy, overwrite: true);
            foreach (var old in Directory.EnumerateFiles(Folder).Where(f => !f.Equals(copy, StringComparison.OrdinalIgnoreCase)))
                try { File.Delete(old); } catch (Exception) { }
            var file = await Windows.Storage.StorageFile.GetFileFromPathAsync(copy);
            await Windows.System.UserProfile.LockScreen.SetImageFileAsync(file);
            return null;
        }
        catch (Exception ex) { return $"Windows did not take the lock screen picture: {ex.Message}"; }
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    static extern bool SystemParametersInfoW(uint action, uint param, StringBuilder pv, uint winIni);
}

/// <summary>
/// Light by day, dark by night: at two times of day Windows switches to the day or the night look (a theme from the
/// library, or Windows' light or dark mode). A task in Windows' Task Scheduler starts this app with "--switch-mode" at
/// those times and when the user signs in; it changes the look without opening a window.
/// </summary>
public static class DayNight
{
    public const string TaskName = "Theme Exchange - day and night";

    /// <summary>Whether <paramref name="now"/> falls in the day (from <paramref name="day"/> to <paramref name="night"/>).</summary>
    public static bool IsDay(TimeOnly now, TimeOnly day, TimeOnly night) =>
        day == night || (day < night ? now >= day && now < night : now >= day || now < night);

    public static TimeOnly Parse(string? s, TimeOnly fallback) => TimeOnly.TryParse(s, out var t) ? t : fallback;

    /// <summary>What is due now: day or night, and the theme for it (null: Windows' light or dark mode only).</summary>
    public static (bool Day, string? Theme) Due(Settings s, TimeOnly now)
    {
        var day = IsDay(now, Parse(s.DayAt, new(7, 0)), Parse(s.NightAt, new(19, 0)));
        var theme = day ? s.DayTheme : s.NightTheme;
        return (day, string.IsNullOrEmpty(theme) ? null : theme);
    }

    /// <summary>Switches to what is due now, if Windows isn't there already. Returns what it did, or null when nothing changed.</summary>
    public static async Task<string?> SwitchNowAsync(Settings s)
    {
        var (day, theme) = Due(s, TimeOnly.FromDateTime(DateTime.Now));
        string? did = null;
        if (theme is not null && File.Exists(theme))
        {
            if (!ThemeApplier.IsCurrent(theme, ThemeApplier.CurrentThemePath()))
            {
                await Task.Run(() => ThemeApplier.Apply(theme));
                did = $"Switched to the {(day ? "day" : "night")} theme.";
            }
        }
        else if (WindowsLook.AppsLight != day || WindowsLook.WindowsLight != day)
        {
            WindowsLook.SetMode(light: day);
            did = $"Switched to {(day ? "light" : "dark")} mode.";
        }
        if (did is not null && s.LockScreenFollows) await LockScreenPicture.FollowWallpaperAsync();
        return did;
    }

    /// <summary>The Task Scheduler task: daily at both times, and at sign-in (switches missed while the PC was off are caught up).</summary>
    public static string TaskXml(string exe, TimeOnly day, TimeOnly night, string user, DateTime today)
    {
        string Daily(TimeOnly t) => $"""
                <CalendarTrigger>
                  <StartBoundary>{today:yyyy-MM-dd}T{t:HH:mm}:00</StartBoundary>
                  <Enabled>true</Enabled>
                  <ScheduleByDay><DaysInterval>1</DaysInterval></ScheduleByDay>
                </CalendarTrigger>
            """;
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo>
                <Author>Theme Exchange</Author>
                <Description>Switches between your day and night look.</Description>
              </RegistrationInfo>
              <Triggers>
            {Daily(day)}
            {Daily(night)}
                <LogonTrigger>
                  <Enabled>true</Enabled>
                  <UserId>{SecurityElement.Escape(user)}</UserId>
                  <Delay>PT20S</Delay>
                </LogonTrigger>
              </Triggers>
              <Principals>
                <Principal id="Author">
                  <UserId>{SecurityElement.Escape(user)}</UserId>
                  <LogonType>InteractiveToken</LogonType>
                  <RunLevel>LeastPrivilege</RunLevel>
                </Principal>
              </Principals>
              <Settings>
                <MultipleInstancesPolicy>IgnoreNew</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <StartWhenAvailable>true</StartWhenAvailable>
                <ExecutionTimeLimit>PT5M</ExecutionTimeLimit>
                <Enabled>true</Enabled>
              </Settings>
              <Actions Context="Author">
                <Exec>
                  <Command>{SecurityElement.Escape(exe)}</Command>
                  <Arguments>--switch-mode</Arguments>
                </Exec>
              </Actions>
            </Task>
            """;
    }

    /// <summary>Adds or replaces the task (for this user; no administrator needed). Null when it worked.</summary>
    public static string? Schedule(Settings s, string exe)
    {
        var xml = Path.Combine(Settings.Folder, "daynight-task.xml");
        try
        {
            Directory.CreateDirectory(Settings.Folder);
            File.WriteAllText(xml, TaskXml(exe, Parse(s.DayAt, new(7, 0)), Parse(s.NightAt, new(19, 0)),
                System.Security.Principal.WindowsIdentity.GetCurrent().Name, DateTime.Today), Encoding.Unicode);
            return Schtasks($"/create /tn \"{TaskName}\" /xml \"{xml}\" /f");
        }
        catch (Exception ex) { return ex.Message; }
        finally { try { File.Delete(xml); } catch (Exception) { } }
    }

    /// <summary>Removes the task. Null when it worked or there was none.</summary>
    public static string? Unschedule() => Schtasks($"/delete /tn \"{TaskName}\" /f") is { } err && IsScheduled() ? err : null;

    public static bool IsScheduled() => Schtasks($"/query /tn \"{TaskName}\"") is null;

    static string? Schtasks(string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("schtasks.exe", args)
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardError = true, RedirectStandardOutput = true })!;
            var err = p.StandardError.ReadToEnd();
            p.StandardOutput.ReadToEnd();
            p.WaitForExit(15000);
            return p.ExitCode == 0 ? null : (err.Trim() is { Length: > 0 } e ? e.Replace("ERROR: ", "") : $"Task Scheduler said no ({p.ExitCode}).");
        }
        catch (Exception ex) { return ex.Message; }
    }
}

/// <summary>Apps installed as a Windows package (MSIX, like Store apps): found in Windows' package list for this user.</summary>
public static class MsixApps
{
    const string Packages = @"Software\Classes\Local Settings\Software\Microsoft\Windows\CurrentVersion\AppModel\Repository\Packages";

    /// <summary>The installed package's folder, for a package name such as "CharlesMilette.TranslucentTB".</summary>
    public static (string FullName, string Folder)? Find(string name)
    {
        try
        {
            using var root = Registry.CurrentUser.OpenSubKey(Packages);
            foreach (var full in root?.GetSubKeyNames() ?? [])
            {
                // "28017CharlesMilette.TranslucentTB_2026.4.0.0_x64__v826wp6bftszj": the name may carry a Store prefix.
                var head = full.Split('_')[0];
                if (!head.EndsWith(name, StringComparison.OrdinalIgnoreCase)) continue;
                using var k = root!.OpenSubKey(full);
                if (k?.GetValue("PackageRootFolder") is string folder && Directory.Exists(folder)) return (full, folder);
            }
        }
        catch (Exception) { }
        return null;
    }

    /// <summary>The app's exe inside the package (for its icon and to see whether it runs).</summary>
    public static string? Program(string name)
    {
        if (Find(name) is not { } p) return null;
        var manifest = Path.Combine(p.Folder, "AppxManifest.xml");
        try
        {
            var exe = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(manifest), @"<Application[^>]*\bExecutable=""([^""]+)""").Groups[1].Value;
            if (exe.Length > 0 && File.Exists(Path.Combine(p.Folder, exe))) return Path.Combine(p.Folder, exe);
        }
        catch (Exception) { }
        return Directory.EnumerateFiles(p.Folder, "*.exe").FirstOrDefault();
    }

    /// <summary>"Family!AppId", what Windows starts a packaged app by.</summary>
    public static string? AppUserModelId(string name)
    {
        if (Find(name) is not { } p) return null;
        var parts = p.FullName.Split('_');
        var family = parts[0] + "_" + parts[^1];
        try
        {
            var id = System.Text.RegularExpressions.Regex.Match(File.ReadAllText(Path.Combine(p.Folder, "AppxManifest.xml")), @"<Application[^>]*\bId=""([^""]+)""").Groups[1].Value;
            return id.Length > 0 ? $"{family}!{id}" : null;
        }
        catch (Exception) { return null; }
    }

    /// <summary>Starts the packaged app the way the Start menu does (no window of Explorer's opens). Null when it started.</summary>
    public static string? Start(string name)
    {
        if (AppUserModelId(name) is not { } aumid) return "It is not installed.";
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", @$"shell:AppsFolder\{aumid}") { UseShellExecute = false })?.Dispose();
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }
}
