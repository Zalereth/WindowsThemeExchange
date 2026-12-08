using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text.Json;
using Microsoft.Win32;

namespace WTE.Core;

/// <summary>What <see cref="PatcherSetup.Run"/> did.</summary>
public sealed record SetupResult(bool Ok, string Message, bool RemovedOld, bool Installed)
{
    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this));
    public static SetupResult? Load(string path)
    {
        try { return JsonSerializer.Deserialize<SetupResult>(File.ReadAllText(path)); } catch (Exception) { return null; }
    }
}

/// <summary>What removing the old SecureUxTheme did.</summary>
public sealed record LegacyRemoval(int HooksRemoved, bool DllMoved, string? Error);

/// <summary>
/// Sets up SecureUxTheme 4 in one go, so the user never has to run another tool: removes version 3 the way its own
/// ThemeTool does, then installs version 4 silently. Needs administrator rights (run from an elevated copy of the app).
/// A restart finishes it.
/// </summary>
public static class PatcherSetup
{
    const int FlgApplicationVerifier = 0x100;
    public const string OldDll = "SecureUxTheme.dll";

    /// <summary>The programs version 3 could hook (its uninstall clears them all).</summary>
    public static readonly string[] HookedPrograms = ["winlogon.exe", "explorer.exe", "SystemSettings.exe", "LogonUI.exe", "dwm.exe"];

    public const string IfeoPath = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Image File Execution Options";

    /// <summary>Whether any trace of version 3 is left: its DLL, or a program still set to load it.</summary>
    public static bool HasLegacy(RegistryKey ifeo, string systemDir) =>
        File.Exists(Path.Combine(systemDir, OldDll)) || HookedPrograms.Any(p => LoadsOldDll(ifeo, p));

    static bool LoadsOldDll(RegistryKey ifeo, string exe)
    {
        using var k = ifeo.OpenSubKey(exe);
        return k?.GetValue("VerifierDlls") is string v && v.Trim().Equals(OldDll, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Removes version 3 exactly as its uninstaller does: for each hooked program, clear the Application Verifier flag and
    /// then the VerifierDlls value; only when no program still loads the DLL, move the DLL aside and delete it at the
    /// next restart (it stays loaded until then). The order matters: a program set to load a DLL that is gone can stop
    /// Windows from signing in.
    /// </summary>
    /// <param name="ifeo">HKLM\...\Image File Execution Options, writable.</param>
    public static LegacyRemoval RemoveLegacy(RegistryKey ifeo, string systemDir)
    {
        int removed = 0;
        foreach (var exe in HookedPrograms)
        {
            using var k = ifeo.OpenSubKey(exe, writable: true);
            if (k?.GetValue("VerifierDlls") is not string v || !v.Trim().Equals(OldDll, StringComparison.OrdinalIgnoreCase)) continue;

            var flag = k.GetValue("GlobalFlag") is int g ? g : 0;
            var rest = flag & ~FlgApplicationVerifier;
            if (rest == 0) k.DeleteValue("GlobalFlag", throwOnMissingValue: false);
            else k.SetValue("GlobalFlag", rest, RegistryValueKind.DWord);

            // Read it again: only remove the DLL entry once the flag is really gone.
            var now = k.GetValue("GlobalFlag") is int g2 ? g2 : 0;
            if ((now & FlgApplicationVerifier) != 0) return new(removed, false, $"Could not clear the verifier flag for {exe}.");
            k.DeleteValue("VerifierDlls", throwOnMissingValue: false);
            removed++;
        }

        var still = HookedPrograms.FirstOrDefault(p => LoadsOldDll(ifeo, p));
        if (still is not null) return new(removed, false, $"{still} is still set to load the old DLL, so it was left in place.");

        var dll = Path.Combine(systemDir, OldDll);
        if (!File.Exists(dll)) return new(removed, false, null);
        try
        {
            File.Delete(dll); // works when nothing has it loaded
            return new(removed, true, null);
        }
        catch (Exception) when (File.Exists(dll))
        {
            // Loaded by the sign-in process: rename it (allowed while loaded), and delete it at the next restart.
            var aside = Path.Combine(systemDir, $"{OldDll}.old-{Guid.NewGuid().ToString("N")[..8]}");
            try { File.Move(dll, aside); }
            catch (Exception ex) { return new(removed, false, $"Could not move the old DLL aside: {ex.Message}"); }
            if (OperatingSystem.IsWindows()) MoveFileEx(aside, null, MoveFileDelayUntilReboot);
            return new(removed, true, null);
        }
    }

    const int MoveFileDelayUntilReboot = 0x4;

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    static extern bool MoveFileEx(string existing, string? replacement, int flags);

    /// <summary>Removes version 3 if present, then installs version 4 if it is not installed. Needs administrator rights.</summary>
    public static SetupResult Run(Action<string> log)
    {
        if (!OperatingSystem.IsWindows()) return new(false, "Windows only.", false, false);
        bool removedOld = false;

        using (var hklm = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (var ifeo = hklm.OpenSubKey(IfeoPath, writable: true))
        {
            if (ifeo is null) return new(false, "Could not open the Windows registry for writing. Run as administrator.", false, false);
            if (HasLegacy(ifeo, Environment.SystemDirectory))
            {
                log("Removing SecureUxTheme 3…");
                var r = RemoveLegacy(ifeo, Environment.SystemDirectory);
                log($"Removed {r.HooksRemoved} hook(s); DLL moved: {r.DllMoved}; {r.Error ?? "ok"}");
                if (r.Error is not null) return new(false, "Could not remove the old version: " + r.Error, false, false);
                removedOld = true;
            }
        }

        if (Patcher.Detect().Kind == PatcherKind.SecureUxTheme)
            return new(true, "SecureUxTheme 4 is installed.", removedOld, false);

        log("Installing SecureUxTheme 4 with winget…");
        var logDir = Path.Combine(Settings.Folder, "logs");
        Directory.CreateDirectory(logDir);
        var (code, output) = RunProcess("winget",
            $"install --id {Patcher.WingetId} -e --silent --accept-package-agreements --accept-source-agreements --disable-interactivity --log \"{Path.Combine(logDir, "secureuxtheme-install.log")}\"");
        log($"winget exit code {code}");
        log(output);

        if (Patcher.Detect().Kind == PatcherKind.SecureUxTheme)
            return new(true, "SecureUxTheme 4 is installed.", removedOld, true);

        var why = code == int.MinValue ? "winget is not available on this PC" : $"the installer stopped with code {code}";
        return new(false, $"Could not install SecureUxTheme 4: {why}. The log is in {logDir}.", removedOld, false);
    }

    static (int Code, string Output) RunProcess(string file, string args)
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo(file, args)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            })!;
            var output = p.StandardOutput.ReadToEndAsync();
            var error = p.StandardError.ReadToEndAsync();
            if (!p.WaitForExit(TimeSpan.FromMinutes(10))) { try { p.Kill(true); } catch (Exception) { } return (-1, "Timed out."); }
            return (p.ExitCode, output.Result + error.Result);
        }
        catch (System.ComponentModel.Win32Exception) { return (int.MinValue, ""); }
    }
}
