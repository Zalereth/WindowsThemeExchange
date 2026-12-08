using System.Diagnostics;
using System.IO.Compression;
using System.Reflection.PortableExecutable;
using System.Runtime.InteropServices;
using System.Security;
using System.Text.Json;
using Microsoft.Win32;

namespace WTE.Core;

/// <summary>The work for the elevated copy of the app ("--system-tool plan.json"): install or remove one tool in Program Files.</summary>
public sealed class SystemToolPlan
{
    public required string Id { get; set; }
    /// <summary>The unpacked release to copy in; null to remove the tool.</summary>
    public string? From { get; set; }
    /// <summary>The signed-in user's SID: DWMBlurGlass' logon task runs for them (the elevated copy may run as another account).</summary>
    public string? UserSid { get; set; } = System.Security.Principal.WindowsIdentity.GetCurrent().User?.Value;
    public List<string> Problems { get; set; } = [];

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true };
    public void Save(string path) => File.WriteAllText(path, JsonSerializer.Serialize(this, Json));
    public static SystemToolPlan Load(string path) => JsonSerializer.Deserialize<SystemToolPlan>(File.ReadAllText(path), Json)!;
}

/// <summary>
/// Tools that live in Program Files and hook into Windows itself, set up the way their own installers do:
/// DWMBlurGlass (Maplespe): its logon task "DWMBlurGlass_Extend" runs "DWMBlurGlass.exe runhost" with highest rights, which
/// loads its effects into the window manager; it needs Microsoft's public symbols for this PC's dwmcore.dll and uDWM.dll.
/// ExplorerBlurMica (Maplespe): ExplorerBlurMica.dll registered with regsvr32, loaded by File Explorer.
/// Both keep their settings in config.ini in their folder, which a theme pack can replace.
/// </summary>
public static class SystemTools
{
    public const string DwmBlurGlass = "dwmblurglass", ExplorerBlurMica = "explorerblurmica";
    public const string DwmTask = "DWMBlurGlass_Extend";
    const string SymbolServer = "https://msdl.microsoft.com/download/symbols";

    /// <summary>Runs an elevated copy of the app with these arguments (set by the app): its exit code, or null when cancelled.</summary>
    public static Func<string, Task<int?>>? Elevate { get; set; }

    public static string Folder(Companion c) => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), c.Name);

    /// <summary>Where the tool's settings are: data\config.ini for DWMBlurGlass, config.ini for ExplorerBlurMica.</summary>
    public static string ConfigFile(Companion c) =>
        c.Id == DwmBlurGlass ? Path.Combine(Folder(c), "data", "config.ini") : Path.Combine(Folder(c), "config.ini");

    // ---- Unprivileged part: download, unpack, symbols ----

    /// <summary>
    /// Unpacks the release's "Release\" folder into <paramref name="staged"/> (emptied first). For DWMBlurGlass, also the
    /// symbols it needs for this PC's window manager, from Microsoft's symbol server, laid out as its symbol store expects.
    /// </summary>
    public static async Task StageAsync(HttpClient http, Companion c, string zip, string staged, string version, IProgress<string>? progress, CancellationToken ct)
    {
        if (Directory.Exists(staged)) Directory.Delete(staged, true);
        Directory.CreateDirectory(staged);
        var root = Path.GetFullPath(staged) + Path.DirectorySeparatorChar;
        using (var archive = ZipFile.OpenRead(zip))
            foreach (var e in archive.Entries.Where(e => e.Name.Length > 0))
            {
                // Both releases hold their program in "Release/"; the readme beside it is not needed.
                var rel = e.FullName.Replace('\\', '/');
                var i = rel.IndexOf("Release/", StringComparison.OrdinalIgnoreCase);
                if (i < 0) continue;
                var target = Path.GetFullPath(Path.Combine(staged, rel[(i + "Release/".Length)..]));
                if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue;
                Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                e.ExtractToFile(target, overwrite: true);
            }
        if (c.Id == DwmBlurGlass)
        {
            progress?.Report("Downloading Windows' symbols for DWMBlurGlass…");
            await DownloadSymbolsAsync(http, Path.Combine(staged, "data", "symbols"), ct);
        }
        File.WriteAllText(Path.Combine(staged, CompanionInstaller.VersionFile), version);
    }

    /// <summary>The symbol files (name, id) for this PC's dwmcore.dll and uDWM.dll: "uDWM.pdb", "2B75…1".</summary>
    public static List<(string Pdb, string Id)> NeededSymbols()
    {
        var list = new List<(string, string)>();
        foreach (var dll in new[] { "dwmcore.dll", "uDWM.dll" })
        {
            using var pe = new PEReader(File.OpenRead(Path.Combine(Environment.SystemDirectory, dll)));
            var cv = pe.ReadDebugDirectory().First(e => e.Type == DebugDirectoryEntryType.CodeView);
            var data = pe.ReadCodeViewDebugDirectoryData(cv);
            list.Add((Path.GetFileName(data.Path), data.Guid.ToString("N").ToUpperInvariant() + data.Age.ToString("X")));
        }
        return list;
    }

    /// <summary>Whether DWMBlurGlass has the symbols for this Windows build (a Windows update changes them).</summary>
    public static bool HasSymbols(string symbols)
    {
        try { return NeededSymbols().All(s => File.Exists(Path.Combine(symbols, s.Pdb, s.Id, s.Pdb))); }
        catch (Exception) { return true; } // can't tell: don't nag
    }

    static async Task DownloadSymbolsAsync(HttpClient http, string symbols, CancellationToken ct)
    {
        foreach (var (pdb, id) in NeededSymbols())
        {
            var dest = Path.Combine(symbols, pdb, id, pdb);
            if (File.Exists(dest)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(dest)!);
            var bytes = await http.GetByteArrayAsync($"{SymbolServer}/{pdb}/{id}/{pdb}", ct);
            await File.WriteAllBytesAsync(dest, bytes, ct);
        }
    }

    // ---- Elevated part ----

    /// <summary>Runs in the elevated copy: stops the tool, then installs (copies, registers, starts) or removes it.</summary>
    public static void Run(SystemToolPlan plan)
    {
        if (Companions.ById(plan.Id) is not { } c) { plan.Problems.Add($"Unknown tool {plan.Id}."); return; }
        var folder = Folder(c);
        try
        {
            if (c.Id == DwmBlurGlass) StopDwmBlurGlass(folder);
            else Regsvr32(Path.Combine(folder, "ExplorerBlurMica.dll"), unregister: true);
            if (c.Id == ExplorerBlurMica) StopExplorer(); // it holds the DLL; Windows starts Explorer again by itself

            if (plan.From is null)
            {
                if (c.Id == DwmBlurGlass) Schtasks($"/delete /tn \"{DwmTask}\" /f");
                DeleteFolder(folder);
                return;
            }

            // A newer release over an older one: the user's (or a theme's) settings are kept.
            CopyFolder(plan.From, folder, keep: ConfigFile(c));
            if (c.Id == DwmBlurGlass)
            {
                var xml = Path.Combine(Path.GetTempPath(), $"wte-dwmblurglass-{Guid.NewGuid():N}.xml");
                File.WriteAllText(xml, TaskXml(Path.Combine(folder, "DWMBlurGlass.exe"), plan.UserSid), System.Text.Encoding.Unicode);
                try { if (Schtasks($"/create /tn \"{DwmTask}\" /xml \"{xml}\" /f") is { } err) plan.Problems.Add(err); }
                finally { File.Delete(xml); }
                if (Schtasks($"/run /tn \"{DwmTask}\"") is { } runErr) plan.Problems.Add(runErr);
            }
            else if (Regsvr32(Path.Combine(folder, "ExplorerBlurMica.dll"), unregister: false) is { } regErr) plan.Problems.Add(regErr);
        }
        catch (Exception ex) { plan.Problems.Add(ex.Message); }
    }

    /// <summary>
    /// DWMBlurGlass' own task, as its Install button makes it: at logon, for the signed-in user, with highest rights,
    /// "DWMBlurGlass.exe runhost"; on battery too.
    /// </summary>
    public static string TaskXml(string exe, string? userSid)
    {
        var user = userSid is null ? "" : $"<UserId>{SecurityElement.Escape(userSid)}</UserId>";
        return $"""
            <?xml version="1.0" encoding="UTF-16"?>
            <Task version="1.2" xmlns="http://schemas.microsoft.com/windows/2004/02/mit/task">
              <RegistrationInfo><Author>DWMBlurGlass</Author></RegistrationInfo>
              <Triggers><LogonTrigger><Enabled>true</Enabled>{user}</LogonTrigger></Triggers>
              <Principals><Principal id="Author">{user}<LogonType>InteractiveToken</LogonType><RunLevel>HighestAvailable</RunLevel></Principal></Principals>
              <Settings>
                <MultipleInstancesPolicy>Parallel</MultipleInstancesPolicy>
                <DisallowStartIfOnBatteries>false</DisallowStartIfOnBatteries>
                <StopIfGoingOnBatteries>false</StopIfGoingOnBatteries>
                <AllowStartOnDemand>true</AllowStartOnDemand>
                <ExecutionTimeLimit>PT0S</ExecutionTimeLimit>
              </Settings>
              <Actions Context="Author"><Exec><Command>{SecurityElement.Escape(exe)}</Command><Arguments>runhost</Arguments></Exec></Actions>
            </Task>
            """;
    }

    /// <summary>As its own Uninstall button does: asks its host to take the effects out of the window manager, then ends it.</summary>
    static void StopDwmBlurGlass(string folder)
    {
        var host = FindWindowExW(HWND_MESSAGE, IntPtr.Zero, "MDWMBlurGlassHostNotify", null);
        if (host != IntPtr.Zero) SendMessageTimeoutW(host, WM_APP + 20, 1 /* Shutdown */, IntPtr.Zero, 2 /* SMTO_ABORTIFHUNG */, 8000, out _);
        CompanionInstaller.StopRunning(folder);
    }

    /// <summary>Tells DWMBlurGlass' effects in the window manager to read config.ini again (its Save button does the same).</summary>
    public static void RefreshDwmBlurGlass()
    {
        var dwm = Process.GetProcessesByName("dwm").Select(p => { using (p) return (uint)p.Id; }).ToHashSet();
        for (var w = FindWindowExW(HWND_MESSAGE, IntPtr.Zero, "MDWMBlurGlassExtNotify", null); w != IntPtr.Zero;
             w = FindWindowExW(HWND_MESSAGE, w, "MDWMBlurGlassExtNotify", null))
        {
            GetWindowThreadProcessId(w, out var pid);
            if (dwm.Contains(pid)) SendMessageTimeoutW(w, WM_APP + 20, 0 /* Refresh */, IntPtr.Zero, 2, 5000, out _);
        }
    }

    static void StopExplorer()
    {
        foreach (var p in Process.GetProcessesByName("explorer")) using (p) try { p.Kill(); p.WaitForExit(3000); } catch (Exception) { }
    }

    static void CopyFolder(string from, string to, string keep)
    {
        foreach (var f in Directory.EnumerateFiles(from, "*", SearchOption.AllDirectories))
        {
            var target = Path.Combine(to, Path.GetRelativePath(from, f));
            if (target.Equals(keep, StringComparison.OrdinalIgnoreCase) && File.Exists(target)) continue;
            Directory.CreateDirectory(Path.GetDirectoryName(target)!);
            Retry(() => File.Copy(f, target, overwrite: true));
        }
    }

    static void DeleteFolder(string folder)
    {
        if (!Directory.Exists(folder)) return;
        Retry(() => Directory.Delete(folder, true));
    }

    /// <summary>A file a stopped process held may stay locked for a moment.</summary>
    static void Retry(Action a)
    {
        for (int i = 0; ; i++)
        {
            try { a(); return; }
            catch (Exception) when (i < 20) { Thread.Sleep(500); }
        }
    }

    static string? Regsvr32(string dll, bool unregister)
    {
        if (!File.Exists(dll)) return unregister ? null : $"{Path.GetFileName(dll)} is missing.";
        var code = Run(Path.Combine(Environment.SystemDirectory, "regsvr32.exe"), $"/s {(unregister ? "/u " : "")}\"{dll}\"");
        return code == 0 || unregister ? null : $"regsvr32 stopped with code {code}.";
    }

    static string? Schtasks(string args)
    {
        var code = Run(Path.Combine(Environment.SystemDirectory, "schtasks.exe"), args);
        return code == 0 ? null : $"schtasks {args.Split(' ')[0]} stopped with code {code}.";
    }

    static int Run(string exe, string args)
    {
        using var p = Process.Start(new ProcessStartInfo(exe, args) { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true })!;
        p.StandardOutput.ReadToEnd();
        p.WaitForExit(60000);
        return p.ExitCode;
    }

    // ---- Install and remove, from the app ----

    /// <summary>Copies the staged release into Program Files and sets it up, in one administrator step. Null when it worked.</summary>
    public static async Task<string?> InstallElevatedAsync(Companion c, string? staged)
    {
        if (Elevate is null) return "Theme Exchange can't ask Windows for permission here.";
        var file = Path.Combine(Path.GetTempPath(), $"wte-tool-{Guid.NewGuid():N}.json");
        new SystemToolPlan { Id = c.Id, From = staged }.Save(file);
        try
        {
            var code = await Elevate($"--system-tool \"{file}\"");
            if (code is null) return $"Cancelled: Windows' permission is needed to {(staged is null ? "remove" : "set up")} {c.Name} in Program Files.";
            if (File.Exists(file + ".error.txt")) return File.ReadAllText(file + ".error.txt");
            var done = SystemToolPlan.Load(file);
            if (c.Id == ExplorerBlurMica) await Shell.RestartExplorerAsync(); // Explorer loads it when it starts
            return done.Problems.Count == 0 ? null : string.Join(" ", done.Problems);
        }
        finally { try { File.Delete(file); File.Delete(file + ".error.txt"); } catch (Exception) { } }
    }

    const uint WM_APP = 0x8000;
    static readonly IntPtr HWND_MESSAGE = new(-3);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern IntPtr FindWindowExW(IntPtr parent, IntPtr after, string cls, string? title);
    [DllImport("user32.dll")] static extern IntPtr SendMessageTimeoutW(IntPtr h, uint msg, nint w, IntPtr l, uint flags, uint timeout, out IntPtr result);
    [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
}
