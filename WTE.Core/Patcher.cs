using Microsoft.Win32;

namespace WTE.Core;

/// <summary>What lets Windows load aftermarket visual styles on this PC.</summary>
public enum PatcherKind
{
    /// <summary>Nothing found: Windows will refuse unsigned .msstyles and fall back to its default look.</summary>
    None,
    /// <summary>SecureUxTheme 4 or later (MSI install, no configuration).</summary>
    SecureUxTheme,
    /// <summary>SecureUxTheme 3 or earlier, installed with ThemeTool. Works, but v4 needs it removed first.</summary>
    SecureUxThemeLegacy,
    /// <summary>Another patcher, such as UltraUXThemePatcher.</summary>
    Other,
}

public sealed record PatcherStatus(PatcherKind Kind, string? Name, string? Version)
{
    public bool CanLoadAftermarket => Kind != PatcherKind.None;
}

/// <summary>
/// Finds a theme patcher. SecureUxTheme (https://github.com/namazso/SecureUxTheme) is the recommended one: it patches
/// in memory, works with Secure Boot and changes no system files.
/// </summary>
public static class Patcher
{
    public const string Repo = "https://github.com/namazso/SecureUxTheme";
    public const string Releases = Repo + "/releases/latest";
    public const string WingetId = "namazso.SecureUXTheme";

    /// <summary>The programs installed on this PC: display name and version, from the Uninstall registry keys.</summary>
    public static IEnumerable<(string Name, string? Version)> InstalledPrograms()
    {
        if (!OperatingSystem.IsWindows()) yield break;
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        foreach (var path in new[] { @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall", @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall" })
        {
            string[] names;
            RegistryKey? root;
            try { root = hive.OpenSubKey(path); names = root?.GetSubKeyNames() ?? []; } catch (Exception) { continue; }
            using (root)
            {
                foreach (var n in names)
                {
                    string? display = null, version = null;
                    try
                    {
                        using var k = root!.OpenSubKey(n);
                        display = k?.GetValue("DisplayName") as string;
                        version = k?.GetValue("DisplayVersion") as string;
                    }
                    catch (Exception) { }
                    if (!string.IsNullOrEmpty(display)) yield return (display, version);
                }
            }
        }
    }

    /// <summary>The Application Verifier DLLs registered for a program ("SecureUxTheme.dll" for winlogon.exe with v3).</summary>
    public static string? VerifierDlls(string exe)
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey($@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\{exe}");
            return k?.GetValue("VerifierDlls") as string;
        }
        catch (Exception) { return null; }
    }

    /// <summary>
    /// ThemeTool.exe from an old SecureUxTheme download (Downloads, Desktop or Documents, two levels deep), if one is there.
    /// Prefers the one from the same release as the installed DLL (it is the one that uninstalls it), then one in a
    /// SecureUxTheme folder.
    /// </summary>
    public static string? FindThemeTool()
    {
        var home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var found = new List<string>();
        foreach (var root in new[] { Path.Combine(home, "Downloads"), Path.Combine(home, "Desktop"), Path.Combine(home, "Documents") })
        {
            if (!Directory.Exists(root)) continue;
            try { found.AddRange(Directory.EnumerateDirectories(root, "*UxTheme*").Prepend(root).SelectMany(d => SafeFiles(d, "ThemeTool.exe"))); }
            catch (Exception) { }
        }
        if (found.Count == 0) return null;
        var installed = Hash(Path.Combine(Environment.SystemDirectory, "SecureUxTheme.dll"));
        return found.Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderByDescending(f => installed is not null && SafeFiles(Path.GetDirectoryName(f)!, "SecureUxTheme*.dll").Any(d => Hash(d) == installed))
            .ThenByDescending(f => Path.GetFileName(Path.GetDirectoryName(f))!.Contains("UxTheme", StringComparison.OrdinalIgnoreCase))
            .First();

        static string? Hash(string file)
        {
            try { using var s = File.OpenRead(file); return Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(s)); }
            catch (Exception) { return null; }
        }

        static IEnumerable<string> SafeFiles(string dir, string name)
        {
            try { return Directory.EnumerateFiles(dir, name, new EnumerationOptions { RecurseSubdirectories = true, MaxRecursionDepth = 1, IgnoreInaccessible = true }).ToList(); }
            catch (Exception) { return []; }
        }
    }

    /// <summary>
    /// When SecureUxTheme's hook for winlogon was last written (UTC), from the registry key's own timestamp. SecureUxTheme
    /// only loads into winlogon when Windows starts, so a hook written after the last start is not working yet.
    /// </summary>
    public static DateTime? HookWrittenAt()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            using var k = Registry.LocalMachine.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options\winlogon.exe");
            if (k is null || k.GetValue("VerifierDlls") is not string v || !v.Contains("SecureUxTheme", StringComparison.OrdinalIgnoreCase)) return null;
            if (RegQueryInfoKey(k.Handle, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero,
                    IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, out var ft) != 0) return null;
            return DateTime.FromFileTimeUtc(ft);
        }
        catch (Exception) { return null; }
    }

    /// <summary>When Windows last started (UTC).</summary>
    public static DateTime BootTime => DateTime.UtcNow - TimeSpan.FromMilliseconds(Environment.TickCount64);

    /// <summary>SecureUxTheme was installed or changed since Windows started: it works after the next restart.</summary>
    public static bool NeedsRestart(DateTime? hookWrittenAt, DateTime bootTime) =>
        hookWrittenAt is { } at && at > bootTime + TimeSpan.FromMinutes(1);

    [System.Runtime.InteropServices.DllImport("advapi32.dll")]
    static extern int RegQueryInfoKey(Microsoft.Win32.SafeHandles.SafeRegistryHandle hKey, IntPtr lpClass, IntPtr lpcClass, IntPtr lpReserved,
        IntPtr lpcSubKeys, IntPtr lpcMaxSubKeyLen, IntPtr lpcMaxClassLen, IntPtr lpcValues, IntPtr lpcMaxValueNameLen,
        IntPtr lpcMaxValueLen, IntPtr lpcbSecurityDescriptor, out long lpftLastWriteTime);

    /// <summary>Windows' own dark (or default) theme: the safe one to switch to before removing a patcher.</summary>
    public static string SafeTheme()
    {
        var dir = ThemeLibrary.SystemThemes;
        var dark = Path.Combine(dir, "dark.theme");
        return File.Exists(dark) ? dark : Path.Combine(dir, "aero.theme");
    }

    public static PatcherStatus Detect() => Detect(InstalledPrograms(), VerifierDlls("winlogon.exe"),
        File.Exists(Path.Combine(Environment.SystemDirectory, "SecureUxTheme.dll")));

    /// <summary>The decision, given what is on the PC (split out so it can be tested).</summary>
    public static PatcherStatus Detect(IEnumerable<(string Name, string? Version)> programs, string? winlogonVerifier, bool legacyDllPresent)
    {
        var list = programs.ToList();
        var sut = list.FirstOrDefault(p => p.Name.Contains("SecureUxTheme", StringComparison.OrdinalIgnoreCase));
        if (sut.Name is not null) return new(PatcherKind.SecureUxTheme, sut.Name, sut.Version);

        if (legacyDllPresent && winlogonVerifier?.Contains("SecureUxTheme", StringComparison.OrdinalIgnoreCase) == true)
            return new(PatcherKind.SecureUxThemeLegacy, "SecureUxTheme (ThemeTool)", null);

        var other = list.FirstOrDefault(p => p.Name.Contains("UXThemePatcher", StringComparison.OrdinalIgnoreCase)
                                            || p.Name.Contains("UxStyle", StringComparison.OrdinalIgnoreCase));
        if (other.Name is not null) return new(PatcherKind.Other, other.Name, other.Version);

        return new(PatcherKind.None, null, null);
    }
}
