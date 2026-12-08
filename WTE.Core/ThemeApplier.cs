// The theme manager interface below is Windows' own (themeui.dll), undocumented. Its layout follows ThemeToolSharp by
// namazso (https://github.com/namazso/ThemeToolSharp, LGPL-2.1).

using System.Runtime.InteropServices;
using Microsoft.Win32;

namespace WTE.Core;

[Flags]
public enum ThemeApplyFlags
{
    None = 0,
    IgnoreBackground = 1 << 0,
    IgnoreCursor = 1 << 1,
    IgnoreDesktopIcons = 1 << 2,
    IgnoreColor = 1 << 3,
    IgnoreSound = 1 << 4,
    IgnoreScreensaver = 1 << 5,
    NoHourglass = 1 << 8,
}

[Flags]
public enum ThemePackFlags
{
    None = 0,
    /// <summary>Hides Windows' own dialogs and sounds.</summary>
    Silent = 1 << 2,
}

[ComImport, Guid("26e4185f-0528-475f-acaf-abe89ba6017d"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface ITheme
{
    string DisplayName { [return: MarshalAs(UnmanagedType.BStr)] get; [param: MarshalAs(UnmanagedType.BStr)] set; }
}

[ComImport, Guid("c1e8c83e-845d-4d95-81db-e283fdffc000"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
interface IThemeManager2
{
    void Init(int initFlags);
    void InitAsync(IntPtr hwnd, int unk1);
    void Refresh();
    void RefreshAsync(IntPtr hwnd, int unk1);
    void RefreshComplete();
    void GetThemeCount(out int count);
    void GetTheme(int index, out ITheme theme);
    void IsThemeDisabled(int index, out int disabled);
    void GetCurrentTheme(out int index);
    void SetCurrentTheme(IntPtr parent, int themeIndex, int applyNow, ThemeApplyFlags applyFlags, ThemePackFlags packFlags);
    void GetCustomTheme(out int index);
    void GetDefaultTheme(out int index);
    void CreateThemePack(IntPtr hwnd, [MarshalAs(UnmanagedType.BStr)] string unk1, ThemePackFlags packFlags);
    void CloneAndSetCurrentTheme(IntPtr hwnd, [MarshalAs(UnmanagedType.BStr)] string unk1, [MarshalAs(UnmanagedType.BStr)] out string unk2);
    void InstallThemePack(IntPtr hwnd, [MarshalAs(UnmanagedType.LPWStr)] string path, int unk2, ThemePackFlags packFlags,
        out IntPtr unk3, out IntPtr unk4);
    void DeleteTheme([MarshalAs(UnmanagedType.BStr)] string unk1);
    void OpenTheme(IntPtr hwnd, [MarshalAs(UnmanagedType.BStr)] string path, ThemePackFlags packFlags);
    void AddAndSelectTheme(IntPtr hwnd, [MarshalAs(UnmanagedType.BStr)] string path, ThemeApplyFlags applyFlags, ThemePackFlags packFlags);
    void SQMCurrentTheme();
    void ExportRoamingThemeToStream(IntPtr stream, int unk1);
    void ImportRoamingThemeFromStream(IntPtr stream, int unk1);
    void UpdateColorSettingsForLogonUI();
    void GetDefaultThemeId(out Guid guid);
}

/// <summary>Applies themes through Windows' theme manager, the way Settings does, without opening any window.</summary>
public static class ThemeApplier
{
    static readonly Guid ClsidThemeManager2 = new("9324da94-50ec-4a14-a770-e90ca03e7c8f");

    /// <summary>The .theme file Windows says is current.</summary>
    public static string? CurrentThemePath()
    {
        if (!OperatingSystem.IsWindows()) return null;
        return Registry.GetValue(@"HKEY_CURRENT_USER\Software\Microsoft\Windows\CurrentVersion\Themes", "CurrentTheme", null) as string;
    }

    /// <summary>
    /// The visual style (.msstyles) Windows is drawing with right now, or null when visual styles are off. When this is an
    /// aftermarket style, the patcher is working: Windows refuses unsigned styles without one.
    /// </summary>
    public static string? LoadedStyle()
    {
        if (!OperatingSystem.IsWindows()) return null;
        try
        {
            var file = new System.Text.StringBuilder(520);
            return GetCurrentThemeName(file, file.Capacity, null, 0, null, 0) == 0 && file.Length > 0 ? file.ToString() : null;
        }
        catch (Exception) { return null; }
    }

    [DllImport("uxtheme.dll", CharSet = CharSet.Unicode)]
    static extern int GetCurrentThemeName(System.Text.StringBuilder file, int fileLen, System.Text.StringBuilder? color, int colorLen,
        System.Text.StringBuilder? size, int sizeLen);

    /// <summary>
    /// Applies a .theme file silently. Runs on its own STA thread (the theme manager is apartment-threaded) and waits.
    /// Throws when Windows refuses it.
    /// </summary>
    public static void Apply(string themePath, ThemeApplyFlags keep = ThemeApplyFlags.None, IntPtr owner = default)
    {
        Exception? error = null;
        var t = new Thread(() =>
        {
            try { ApplyOnThisThread(themePath, keep, owner); }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        if (!t.Join(TimeSpan.FromSeconds(60))) throw new TimeoutException("Windows did not finish applying the theme.");
        if (error is not null) throw error;
    }

    /// <summary>Installs a Windows theme pack (.themepack / .deskthemepack) silently. Returns what Windows reports back.</summary>
    public static string? InstallPack(string packPath, IntPtr owner = default) => RunSta(mgr =>
    {
        mgr.InstallThemePack(owner, packPath, 0, ThemePackFlags.Silent, out var name, out var theme);
        // What these return is undocumented: read the name if it looks like a string, and release nothing else.
        string? result = null;
        if (name != IntPtr.Zero) { try { result = Marshal.PtrToStringBSTR(name); Marshal.FreeBSTR(name); } catch (Exception) { } }
        if (theme != IntPtr.Zero) { try { Marshal.Release(theme); } catch (Exception) { } }
        return result;
    });

    /// <summary>Saves the current theme as a .deskthemepack (Windows' own format).</summary>
    public static void ExportCurrent(string packPath, IntPtr owner = default) =>
        RunSta<object?>(mgr => { mgr.CreateThemePack(owner, packPath, ThemePackFlags.Silent); return null; });

    static T RunSta<T>(Func<IThemeManager2, T> work)
    {
        T result = default!;
        Exception? error = null;
        var t = new Thread(() =>
        {
            try
            {
                var mgr = (IThemeManager2)Activator.CreateInstance(Type.GetTypeFromCLSID(ClsidThemeManager2, throwOnError: true)!)!;
                try { mgr.Init(0); result = work(mgr); }
                finally { Marshal.FinalReleaseComObject(mgr); }
            }
            catch (Exception ex) { error = ex; }
        });
        t.SetApartmentState(ApartmentState.STA);
        t.IsBackground = true;
        t.Start();
        if (!t.Join(TimeSpan.FromSeconds(120))) throw new TimeoutException("Windows did not finish.");
        if (error is not null) throw error;
        return result;
    }

    static void ApplyOnThisThread(string themePath, ThemeApplyFlags keep, IntPtr owner)
    {
        var type = Type.GetTypeFromCLSID(ClsidThemeManager2, throwOnError: true)!;
        var mgr = (IThemeManager2)Activator.CreateInstance(type)!;
        try
        {
            mgr.Init(0);
            // Adds the file to Windows' list if needed, selects and applies it.
            // "keep" holds the Ignore* flags: the parts of the current look to leave as they are.
            mgr.AddAndSelectTheme(owner, themePath, keep | ThemeApplyFlags.NoHourglass, ThemePackFlags.Silent);
            try { mgr.UpdateColorSettingsForLogonUI(); } catch (Exception) { }
        }
        finally { Marshal.FinalReleaseComObject(mgr); }

    }

    /// <summary>Whether <paramref name="themePath"/> is the theme Windows has applied now.</summary>
    public static bool IsCurrent(string themePath, string? current) => current is not null && SamePath(current, themePath);

    static bool SamePath(string a, string b)
    {
        try { return string.Equals(Path.GetFullPath(Environment.ExpandEnvironmentVariables(a)), Path.GetFullPath(b), StringComparison.OrdinalIgnoreCase); }
        catch (Exception) { return false; }
    }
}
