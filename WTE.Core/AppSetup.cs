using System.Diagnostics;
using Microsoft.Win32;

namespace WTE.Core;

/// <summary>
/// Installs Theme Exchange itself for the current user, so no administrator permission is needed:
/// its files go to %LocalAppData%\Programs\Theme Exchange, with a Start menu shortcut and an entry in
/// Settings › Apps whose Uninstall button starts "ThemeExchange.exe --uninstall".
/// </summary>
public static class AppSetup
{
    public const string Name = "Theme Exchange";
    const string UninstallKey = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\WTE.ThemeExchange";

    public static string Folder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", Name);

    public static string Shortcut =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), Name + ".lnk");

    /// <summary>The folder this copy runs from.</summary>
    public static string RunningFrom => Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory);

    /// <summary>This copy is the installed one.</summary>
    public static bool RunningInstalled => Same(RunningFrom, Folder);

    /// <summary>Theme Exchange is installed (this copy or another).</summary>
    public static bool IsInstalled => Registry.CurrentUser.OpenSubKey(UninstallKey) is { } k && k.GetValue("InstallLocation") is string where
        && Directory.Exists(where);

    static bool Same(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Copies this copy's files into the install folder (replacing an older install) and registers it.
    /// Returns the installed exe.
    /// </summary>
    public static string Install(string exeName, string version)
    {
        var from = RunningFrom;
        var to = Folder;
        if (!Same(from, to))
        {
            Directory.CreateDirectory(to);
            foreach (var file in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(from, file);
                // Debug leftovers and logs are not part of the app.
                if (rel.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)) continue;
                var dest = Path.Combine(to, rel);
                Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
                File.Copy(file, dest, overwrite: true);
            }
        }
        var exe = Path.Combine(to, exeName);
        CompanionInstaller.Shortcut(Shortcut, exe);

        using var key = Registry.CurrentUser.CreateSubKey(UninstallKey);
        key.SetValue("DisplayName", "Windows " + Name);
        key.SetValue("DisplayIcon", exe);
        key.SetValue("DisplayVersion", version);
        key.SetValue("Publisher", "Windows Theme Exchange");
        key.SetValue("InstallLocation", to);
        key.SetValue("UninstallString", $"\"{exe}\" --uninstall");
        key.SetValue("QuietUninstallString", $"\"{exe}\" --uninstall");
        key.SetValue("NoModify", 1, RegistryValueKind.DWord);
        key.SetValue("NoRepair", 1, RegistryValueKind.DWord);
        key.SetValue("InstallDate", DateTime.Now.ToString("yyyyMMdd"));
        key.SetValue("EstimatedSize", (int)(FolderSize(to) / 1024), RegistryValueKind.DWord);
        return exe;
    }

    static long FolderSize(string folder)
    {
        try { return Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories).Sum(f => new FileInfo(f).Length); }
        catch (Exception) { return 0; }
    }

    /// <summary>
    /// Removes the shortcut, the Settings › Apps entry and the app's own data, and deletes the install folder a few
    /// seconds after this copy exits (a running exe cannot delete itself). No window is shown.
    /// </summary>
    public static void Uninstall()
    {
        try { File.Delete(Shortcut); } catch (Exception) { }
        DayNight.Unschedule(); // the day and night task would start an app that is gone
        string? where = null;
        try
        {
            where = Registry.CurrentUser.OpenSubKey(UninstallKey)?.GetValue("InstallLocation") as string;
            Registry.CurrentUser.DeleteSubKeyTree(UninstallKey, throwOnMissingSubKey: false);
        }
        catch (Exception) { }

        var folders = new List<string> { Settings.Folder };
        if (where is not null && Same(where, Folder)) folders.Add(where);   // only ever the folder this app installed to
        else if (RunningInstalled) folders.Add(Folder);

        var commands = string.Join(" & ", folders.Select(f => $"rmdir /s /q \"{f}\""));
        try
        {
            Process.Start(new ProcessStartInfo("cmd.exe", $"/d /c ping 127.0.0.1 -n 4 >nul & {commands}")
            {
                CreateNoWindow = true, UseShellExecute = false, WorkingDirectory = Path.GetTempPath(),
            });
        }
        catch (Exception) { }
    }
}
