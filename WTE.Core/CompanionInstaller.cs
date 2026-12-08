using System.Diagnostics;
using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WTE.Core;

/// <summary>
/// Installs what a theme's instructions recommend: companion programs (with Windows' package manager, or from the maker's
/// GitHub release) and fonts (for this user only, no administrator rights). Nothing is installed without the user choosing it.
/// </summary>
/// <param name="record">Where to note what was installed, for "Restore Windows default" (null: not noted, as in tests).</param>
public sealed class CompanionInstaller(HttpClient http, InstallRecord? record = null)
{
    public static string DownloadFolder => Path.Combine(Settings.Folder, "Downloads");
    /// <summary>Kept in a portable tool's folder: the release it was unpacked from, for update checks.</summary>
    public const string VersionFile = ".wte-version";

    // ---- Programs ----

    /// <summary>Whether a program is installed, from Windows' list of installed programs.</summary>
    public static bool IsInstalled(Companion c)
    {
        if (!OperatingSystem.IsWindows()) return false;
        if (c.Msix is { } msix) return MsixApps.Find(msix) is not null;
        foreach (var (hive, path) in new[]
        {
            (Registry.LocalMachine, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.LocalMachine, @"SOFTWARE\WOW6432Node\Microsoft\Windows\CurrentVersion\Uninstall"),
            (Registry.CurrentUser, @"SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall"),
        })
        {
            try
            {
                using var root = hive.OpenSubKey(path);
                if (root is null) continue;
                foreach (var name in root.GetSubKeyNames())
                {
                    using var k = root.OpenSubKey(name);
                    var display = Companions.Key((k?.GetValue("DisplayName") as string ?? "") + " " + name);
                    if (c.Aliases.Any(a => display.Contains(a))) return true;
                }
            }
            catch (Exception) { }
        }
        if (c.IsUnpacked) return Directory.Exists(PortableFolder(c)); // only where the app put it (its name is in other paths too)
        // Store-style (MSIX) installs are not in that list: look for their package folder.
        var packages = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages");
        try
        {
            if (Directory.Exists(packages) && Directory.EnumerateDirectories(packages)
                    .Any(d => c.Aliases.Any(a => Companions.Key(Path.GetFileName(d)).Contains(a)))) return true;
        }
        catch (Exception) { }
        return false;
    }

    /// <summary>Installs a program. Returns null when it worked, else what went wrong.</summary>
    /// <param name="silent">An update in the background: the maker's installer runs without its window.</param>
    public async Task<string?> InstallAsync(Companion c, IProgress<string>? progress, CancellationToken ct = default, bool silent = false)
    {
        // Only what Theme Exchange adds is noted: an app that was already there stays on "Restore Windows default".
        var had = IsInstalled(c);
        var error = await InstallCore(c, progress, ct, silent);
        if (error is null && !had) record?.AddTool(c.Id);
        return error;
    }

    async Task<string?> InstallCore(Companion c, IProgress<string>? progress, CancellationToken ct, bool silent)
    {
        switch (c.Way)
        {
            case InstallWay.Winget:
                progress?.Report($"Installing {c.Name}…");
                return await Winget(c.Package!, ct);
            case InstallWay.GitHubRelease:
                progress?.Report($"Finding {c.Name}'s latest release…");
                var (url, name, _) = await ReleaseAsset(c.Package!, c.Asset!, ct);
                Directory.CreateDirectory(DownloadFolder);
                var file = Path.Combine(DownloadFolder, name);
                await Download(url, file, p => progress?.Report($"Downloading {c.Name}… {p:0%}"), ct);
                progress?.Report($"Installing {c.Name}…");
                // "<name>-x64-Setup.exe" beside an .msix and a .zip is a Velopack (or Squirrel) installer: --silent hides it.
                using (var p = Process.Start(new ProcessStartInfo(file, silent ? "--silent" : "") { UseShellExecute = true })!)
                {
                    await p.WaitForExitAsync(ct);
                    if (p.ExitCode != 0) return $"{c.Name}'s installer stopped with code {p.ExitCode}.";
                }
                return null;
            case InstallWay.GitHubPortable or InstallWay.WebPortable:
                return await Portable(c, progress, ct);
            case InstallWay.GitHubSystem:
            {
                progress?.Report($"Finding {c.Name}'s latest release…");
                var (zipUrl, zipName, tag) = await ReleaseAsset(c.Package!, c.Asset!, ct);
                Directory.CreateDirectory(DownloadFolder);
                var zip = Path.Combine(DownloadFolder, zipName);
                await Download(zipUrl, zip, p => progress?.Report($"Downloading {c.Name}… {p:0%}"), ct);
                var staged = Path.Combine(DownloadFolder, c.Id + "-staged");
                await SystemTools.StageAsync(http, c, zip, staged, Toolkit.Clean(tag), progress, ct);
                progress?.Report($"Setting up {c.Name}… Windows asks for permission.");
                try { return await SystemTools.InstallElevatedAsync(c, staged); }
                finally { try { Directory.Delete(staged, true); } catch (Exception) { } }
            }
            default:
                return $"{c.Name} is installed by hand from its page.";
        }
    }

    /// <summary>Where portable apps are unpacked: the user's own programs folder, no administrator rights needed.</summary>
    public static string PortableFolder(Companion c) => c.Way == InstallWay.GitHubSystem ? SystemTools.Folder(c)
        : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Programs", c.Name);

    async Task<string?> Portable(Companion c, IProgress<string>? progress, CancellationToken ct)
    {
        progress?.Report($"Finding {c.Name}'s latest release…");
        // GitHub: the release's .zip. A maker's site: its .zip links in order (a full release, then updates on top).
        var downloads = new List<(string Url, string Name)>();
        string tag;
        if (c.Way == InstallWay.WebPortable)
        {
            foreach (var link in c.Asset!.Split(' ', StringSplitOptions.RemoveEmptyEntries)) downloads.Add((link, Path.GetFileName(new Uri(link).LocalPath)));
            tag = await LatestTag(c.Package!, ct) ?? "";
        }
        else
        {
            var (url, name, t) = await ReleaseAsset(c.Package!, c.Asset!, ct);
            downloads.Add((url, name));
            tag = t;
        }
        Directory.CreateDirectory(DownloadFolder);
        var files = new List<string>();
        foreach (var (url, name) in downloads)
        {
            var file = Path.Combine(DownloadFolder, name);
            await Download(url, file, p => progress?.Report($"Downloading {c.Name}… {p:0%}"), ct);
            files.Add(file);
        }
        progress?.Report($"Unpacking {c.Name}…");
        var dest = PortableFolder(c);
        StopRunning(dest);
        Directory.CreateDirectory(dest);
        var root = Path.GetFullPath(dest) + Path.DirectorySeparatorChar;
        foreach (var file in files)
            using (var zip = ZipFile.OpenRead(file))
                foreach (var e in zip.Entries.Where(e => e.Name.Length > 0))
                {
                    var target = Path.GetFullPath(Path.Combine(dest, e.FullName));
                    if (!target.StartsWith(root, StringComparison.OrdinalIgnoreCase)) continue; // nothing outside its folder
                    Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    e.ExtractToFile(target, overwrite: true);
                }
        var exe = Directory.EnumerateFiles(dest, "*.exe", SearchOption.AllDirectories)
            .OrderBy(p => Companions.Key(Path.GetFileNameWithoutExtension(p)) == c.Id ? 0 : 1).ThenBy(p => p.Length).FirstOrDefault();
        if (exe is null) return $"{c.Name}'s download has no program in it.";
        Shortcut(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), c.Name + ".lnk"), exe);
        File.WriteAllText(Path.Combine(dest, VersionFile), Toolkit.Clean(tag));
        return null;
    }

    /// <summary>Stops programs running from a folder (a running copy holds its files while they are replaced).</summary>
    public static void StopRunning(string folder)
    {
        var root = Path.GetFullPath(folder).TrimEnd('\\') + "\\";
        foreach (var p in Process.GetProcesses())
        {
            try
            {
                if (p.MainModule?.FileName is { } exe && exe.StartsWith(root, StringComparison.OrdinalIgnoreCase)) { p.Kill(); p.WaitForExit(3000); }
            }
            catch (Exception) { } // other users' or protected processes
        }
    }

    async Task<string?> LatestTag(string repo, CancellationToken ct)
    {
        try
        {
            using var doc = JsonDocument.Parse(await http.GetStringAsync($"https://api.github.com/repos/{repo}/releases/latest", ct));
            return doc.RootElement.GetProperty("tag_name").GetString();
        }
        catch (Exception) { return null; }
    }

    /// <summary>A Start menu shortcut, so a portable app can be started like any other.</summary>
    internal static void Shortcut(string lnk, string target)
    {
        try
        {
            var type = Type.GetTypeFromProgID("WScript.Shell");
            if (type is null) return;
            dynamic shell = Activator.CreateInstance(type)!;
            dynamic s = shell.CreateShortcut(lnk);
            s.TargetPath = target;
            s.WorkingDirectory = Path.GetDirectoryName(target);
            s.Save();
        }
        catch (Exception) { }
    }

    /// <summary>
    /// Runs "winget install" without a window. winget downloads the maker's installer, checks it against the hash in its
    /// catalog, and runs it silently; Windows asks for administrator permission when the installer needs it.
    /// </summary>
    static Task<string?> Winget(string id, CancellationToken ct) =>
        Toolkit.RunWinget($"install --id {id} --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", ct);

    async Task<(string Url, string Name, string Tag)> ReleaseAsset(string repo, string pattern, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var res = await http.SendAsync(req, ct);
        res.EnsureSuccessStatusCode();
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        foreach (var a in doc.RootElement.GetProperty("assets").EnumerateArray())
        {
            var name = a.GetProperty("name").GetString() ?? "";
            if (Regex.IsMatch(name, pattern, RegexOptions.IgnoreCase))
                return (a.GetProperty("browser_download_url").GetString()!, name, doc.RootElement.TryGetProperty("tag_name", out var tag) ? tag.GetString() ?? "" : "");
        }
        throw new InvalidOperationException($"The latest release of {repo} has no installer for this PC.");
    }

    async Task Download(string url, string file, Action<double>? progress, CancellationToken ct)
    {
        using var res = await http.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        res.EnsureSuccessStatusCode();
        var total = res.Content.Headers.ContentLength;
        await using var from = await res.Content.ReadAsStreamAsync(ct);
        await using var to = File.Create(file);
        var buffer = new byte[81920];
        long done = 0;
        int n;
        while ((n = await from.ReadAsync(buffer, ct)) > 0)
        {
            await to.WriteAsync(buffer.AsMemory(0, n), ct);
            done += n;
            if (total is > 0) progress?.Invoke((double)done / total.Value);
        }
    }

    // ---- Fonts ----

    static string UserFonts => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Microsoft", "Windows", "Fonts");
    const string FontsKey = @"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts";

    /// <summary>Whether a font family is installed, for everyone or for this user.</summary>
    public static bool IsFontInstalled(string family)
    {
        if (!OperatingSystem.IsWindows()) return false;
        var want = Companions.Key(family);
        foreach (var hive in new[] { Registry.LocalMachine, Registry.CurrentUser })
        {
            try
            {
                using var k = hive.OpenSubKey(FontsKey);
                if (k is null) continue;
                foreach (var name in k.GetValueNames())
                {
                    var flat = Companions.Key(Regex.Replace(name, @"\s*\((TrueType|OpenType)\)$", ""));
                    if (flat.StartsWith(want) && !(want == "geist" && flat.StartsWith("geistmono"))) return true;
                }
            }
            catch (Exception) { }
        }
        return false;
    }

    /// <summary>Downloads a font from its maker and installs it for this user. Returns null when it worked.</summary>
    public async Task<string?> InstallFontAsync(FontSource font, IProgress<string>? progress, CancellationToken ct = default)
    {
        progress?.Report($"Downloading {font.Name}…");
        var files = new List<(string Name, byte[] Data)>();
        if (font.FromRelease || font.IsZip)
        {
            var url = font.IsZip ? font.Source : (await ReleaseAsset(font.Source, @"\.zip$", ct)).Item1;
            byte[] data;
            try { data = await http.GetByteArrayAsync(url, ct); }
            catch (HttpRequestException) when (font.IsZip) { return $"{font.Name} was not found. Get it from {font.Page}."; }
            using var zip = new ZipArchive(new MemoryStream(data));
            var match = zip.Entries.Where(e => Regex.IsMatch(e.FullName, font.Files ?? @"\.(ttf|otf)$", RegexOptions.IgnoreCase)).ToList();
            // Prefer the separate weights over a variable font: every app on Windows understands those.
            var statics = match.Where(e => !e.FullName.Contains("variable", StringComparison.OrdinalIgnoreCase) && !e.Name.Contains('[')).ToList();
            foreach (var e in statics.Count > 0 ? statics : match)
            {
                using var s = e.Open();
                using var m = new MemoryStream();
                await s.CopyToAsync(m, ct);
                files.Add((e.Name, m.ToArray()));
            }
        }
        else
        {
            // Google Fonts' repository: the folder's file list, then its font files.
            using var req = new HttpRequestMessage(HttpMethod.Get, font.Source);
            req.Headers.Accept.ParseAdd("application/vnd.github+json");
            using var res = await http.SendAsync(req, ct);
            if (!res.IsSuccessStatusCode) return $"{font.Name} was not found in Google Fonts. Get it from its maker's page.";
            using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
            foreach (var f in doc.RootElement.EnumerateArray())
            {
                var name = f.GetProperty("name").GetString() ?? "";
                if (!Regex.IsMatch(name, @"\.(ttf|otf)$", RegexOptions.IgnoreCase) || f.GetProperty("download_url").GetString() is not { } dl) continue;
                files.Add((name, await http.GetByteArrayAsync(dl, ct)));
            }
        }
        if (files.Count == 0) return $"No font files were found for {font.Name}.";

        progress?.Report($"Installing {font.Name}…");
        await InstallFontFilesAsync(files, ct);
        return null;
    }

    /// <summary>Installs font files for this user (no administrator rights), noting each for "Restore Windows default".</summary>
    public async Task InstallFontFilesAsync(IEnumerable<(string Name, byte[] Data)> files, CancellationToken ct = default)
    {
        Directory.CreateDirectory(UserFonts);
        using var key = Registry.CurrentUser.CreateSubKey(FontsKey);
        foreach (var (name, data) in files)
        {
            var safe = Regex.Replace(name, @"[^A-Za-z0-9_\-.\[\], ]", "_");
            var path = Path.Combine(UserFonts, safe);
            await File.WriteAllBytesAsync(path, data, ct);
            var label = Regex.Replace(Path.GetFileNameWithoutExtension(safe), @"[\-_]", " ").Replace("[", " ").Replace("]", "").Trim();
            var value = $"{label} ({(safe.EndsWith(".otf", StringComparison.OrdinalIgnoreCase) ? "OpenType" : "TrueType")})";
            var existed = key.GetValue(value) is not null;
            key.SetValue(value, path);
            AddFontResourceW(path);
            if (!existed) record?.AddFont(new InstalledFont(path, value));
        }
        // Tell open apps the font list changed (without waiting on any of them).
        PostMessageW(0xFFFF, 0x001D, 0, 0);
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern int AddFontResourceW(string file);
    [DllImport("user32.dll")] static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
}

/// <summary>A Windows restore point, made before a theme changes system files when its instructions ask for one.</summary>
public static class RestorePoint
{
    /// <summary>Creates one (needs administrator rights). Null when it worked, else why not.</summary>
    /// <remarks>Windows makes at most one a day through this call and skips it quietly otherwise; that still counts.</remarks>
    public static string? Create(string description)
    {
        var info = new RESTOREPOINTINFO { dwEventType = 100 /* BEGIN_SYSTEM_CHANGE */, dwRestorePtType = 12 /* MODIFY_SETTINGS */, szDescription = description };
        try
        {
            if (!SRSetRestorePointW(ref info, out var status))
                return status.nStatus == 1058 ? "System Restore is turned off on this PC." : $"Windows could not make a restore point (error {status.nStatus}).";
            info.dwEventType = 101; // END_SYSTEM_CHANGE
            info.llSequenceNumber = status.llSequenceNumber;
            SRSetRestorePointW(ref info, out _);
            return null;
        }
        catch (Exception ex) { return ex.Message; }
    }

    // srrestoreptapi.h packs both structures to 1 byte.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode, Pack = 1)]
    struct RESTOREPOINTINFO
    {
        public int dwEventType;
        public int dwRestorePtType;
        public long llSequenceNumber;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 256)] public string szDescription;
    }

    [StructLayout(LayoutKind.Sequential, Pack = 1)]
    struct STATEMGRSTATUS { public int nStatus; public long llSequenceNumber; }

    [DllImport("srclient.dll", CharSet = CharSet.Unicode)]
    static extern bool SRSetRestorePointW(ref RESTOREPOINTINFO info, out STATEMGRSTATUS status);
}
