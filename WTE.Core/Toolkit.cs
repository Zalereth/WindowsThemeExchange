using System.Diagnostics;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.Win32;

namespace WTE.Core;

/// <summary>What is known about one companion program on this PC.</summary>
/// <param name="Version">The installed version, null when not installed or unknown.</param>
/// <param name="Latest">A newer version that can be installed, null when it is up to date or that is unknown.</param>
public sealed record ToolState(Companion Tool, bool Installed, string? Version, string? Latest, string? Program)
{
    public bool HasUpdate => Installed && Latest is not null;
}

/// <summary>
/// The companion programs as one toolkit: what is installed, which versions, and which have updates. Programs installed
/// with winget are checked with one "winget list" (it already knows newer versions); GitHub ones against their latest
/// release.
/// </summary>
public sealed class Toolkit(HttpClient http)
{
    /// <summary>Reads every tool's state. Slow (a few seconds): call it off the UI thread.</summary>
    public async Task<IReadOnlyList<ToolState>> CheckAsync(CancellationToken ct = default)
    {
        var winget = await WingetListAsync(ct);
        var states = new List<ToolState>();
        foreach (var c in Companions.All)
        {
            var installed = CompanionInstaller.IsInstalled(c);
            string? version = null, latest = null;
            if (c.Way == InstallWay.Winget && c.Package is { } id && winget.TryGetValue(id, out var w))
            {
                installed = true;
                (version, latest) = w;
            }
            else if (installed) version = InstalledVersion(c);
            if (installed && c.Way is InstallWay.GitHubRelease or InstallWay.GitHubPortable or InstallWay.WebPortable or InstallWay.GitHubSystem && c.Package is { } repo)
            {
                try
                {
                    var tag = await LatestTagAsync(repo, ct);
                    if (tag is not null && version is not null && IsNewer(tag, version)) latest = Clean(tag);
                }
                catch (Exception) { } // offline or rate-limited: no update shown
            }
            // A Windows update changed the window manager: DWMBlurGlass needs its symbols again, which an update fetches.
            if (installed && c.Id == SystemTools.DwmBlurGlass && latest is null
                && !SystemTools.HasSymbols(Path.Combine(CompanionInstaller.PortableFolder(c), "data", "symbols")))
                latest = version ?? "latest";
            states.Add(new ToolState(c, installed, version, latest, installed ? ProgramOf(c) : null));
        }
        return states;
    }

    /// <summary>Updates a tool to its latest version. Null when it worked.</summary>
    /// <param name="silent">In the background: no installer window.</param>
    public async Task<string?> UpdateAsync(ToolState s, CompanionInstaller installer, IProgress<string>? progress, CancellationToken ct = default, bool silent = false)
    {
        if (s.Tool.Way != InstallWay.Winget) return await installer.InstallAsync(s.Tool, progress, ct, silent); // a newer release, same steps
        progress?.Report($"Updating {s.Tool.Name}…");
        return await RunWinget($"upgrade --id {s.Tool.Package} --exact --silent --accept-package-agreements --accept-source-agreements --disable-interactivity", ct);
    }

    /// <summary>Removes a tool. Null when it worked.</summary>
    public static async Task<string?> RemoveAsync(Companion c, CancellationToken ct = default)
    {
        switch (c.Way)
        {
            case InstallWay.Winget:
                return await RunWinget($"uninstall --id {c.Package} --exact --silent --accept-source-agreements --disable-interactivity", ct);
            case InstallWay.GitHubPortable or InstallWay.WebPortable:
                CompanionInstaller.StopRunning(CompanionInstaller.PortableFolder(c));
                try
                {
                    Directory.Delete(CompanionInstaller.PortableFolder(c), true);
                    File.Delete(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Programs), c.Name + ".lnk"));
                    return null;
                }
                catch (Exception ex) { return ex.Message; }
            case InstallWay.GitHubSystem:
                return await SystemTools.InstallElevatedAsync(c, staged: null);
            default:
                return $"Remove {c.Name} from Windows' Installed apps.";
        }
    }

    /// <summary>The installed versions winget knows, by package id, with a newer version when there is one.</summary>
    public static async Task<Dictionary<string, (string? Version, string? Available)>> WingetListAsync(CancellationToken ct = default)
    {
        var map = new Dictionary<string, (string?, string?)>(StringComparer.OrdinalIgnoreCase);
        string output;
        try
        {
            var psi = new ProcessStartInfo("winget", "list --accept-source-agreements --disable-interactivity")
            { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = System.Text.Encoding.UTF8 };
            using var p = Process.Start(psi)!;
            output = await p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
        }
        catch (Exception) { return map; }
        foreach (var (id, version, available) in ParseWingetList(output)) map[id] = (version, available);
        return map;
    }

    /// <summary>Reads winget's table ("Name  Id  Version  Available  Source") by the header's column positions.</summary>
    public static IEnumerable<(string Id, string? Version, string? Available)> ParseWingetList(string output)
    {
        var lines = output.Replace("\r", "").Split('\n');
        var header = Array.FindIndex(lines, l => Regex.IsMatch(l, @"\bId\s+Version\b"));
        if (header < 0) yield break;
        var h = lines[header];
        // Progress spinners can sit before the header on the same line.
        var nameAt = h.IndexOf("Name", StringComparison.Ordinal);
        int idAt = h.IndexOf(" Id ", StringComparison.Ordinal) + 1, verAt = h.IndexOf(" Version", StringComparison.Ordinal) + 1;
        int availAt = h.IndexOf(" Available", StringComparison.Ordinal) + 1, srcAt = h.IndexOf(" Source", StringComparison.Ordinal) + 1;
        string Col(string line, int from, int to) =>
            from <= 0 || from >= line.Length ? "" : line[from..Math.Min(to > from ? to : line.Length, line.Length)].Trim();
        foreach (var raw in lines.Skip(header + 1))
        {
            var line = nameAt > 0 && raw.Length > nameAt ? new string(' ', nameAt) + raw[nameAt..] : raw;
            if (line.Trim().Length == 0 || Regex.IsMatch(line.Trim(), @"^-+$")) continue;
            var id = Col(line, idAt, verAt);
            if (id.Length == 0 || id.Contains(' ')) continue;
            var version = Col(line, verAt, availAt > 0 ? availAt : srcAt);
            var available = availAt > 0 ? Col(line, availAt, srcAt) : "";
            yield return (id, version.Length == 0 ? null : version, available.Length == 0 ? null : available);
        }
    }

    async Task<string?> LatestTagAsync(string repo, CancellationToken ct)
    {
        using var req = new HttpRequestMessage(HttpMethod.Get, $"https://api.github.com/repos/{repo}/releases/latest");
        req.Headers.Accept.ParseAdd("application/vnd.github+json");
        using var res = await http.SendAsync(req, ct);
        if (!res.IsSuccessStatusCode) return null;
        using var doc = JsonDocument.Parse(await res.Content.ReadAsStringAsync(ct));
        return doc.RootElement.TryGetProperty("tag_name", out var t) ? t.GetString() : null;
    }

    /// <summary>"v1.6.0" → "1.6.0".</summary>
    public static string Clean(string tag) => Regex.Replace(tag.Trim(), @"^[^\d]+", "");

    /// <summary>Whether <paramref name="candidate"/> is a newer version than <paramref name="current"/>.</summary>
    public static bool IsNewer(string candidate, string current)
    {
        static int[] Parts(string v) => Regex.Matches(Clean(v), @"\d+").Select(m => int.TryParse(m.Value, out var i) ? i : 0).ToArray();
        var a = Parts(candidate);
        var b = Parts(current);
        for (int i = 0; i < Math.Max(a.Length, b.Length); i++)
        {
            var x = i < a.Length ? a[i] : 0;
            var y = i < b.Length ? b[i] : 0;
            if (x != y) return x > y;
        }
        return false;
    }

    /// <summary>The version Windows lists for an installed program, or the release a portable one was unpacked from.</summary>
    static string? InstalledVersion(Companion c)
    {
        if (c.IsUnpacked)
        {
            var file = Path.Combine(CompanionInstaller.PortableFolder(c), CompanionInstaller.VersionFile);
            return File.Exists(file) ? File.ReadAllText(file).Trim() : null;
        }
        return Uninstall(c)?.GetValue("DisplayVersion") as string;
    }

    /// <summary>The program to start a tool with: its Start menu shortcut target or the icon Windows lists for it.</summary>
    public static string? ProgramOf(Companion c)
    {
        if (c.Msix is { } msix) return MsixApps.Program(msix);
        if (c.IsUnpacked)
            return Directory.Exists(CompanionInstaller.PortableFolder(c))
                ? Directory.EnumerateFiles(CompanionInstaller.PortableFolder(c), "*.exe", SearchOption.AllDirectories)
                    .OrderBy(f => c.Aliases.Any(a => Companions.Key(Path.GetFileNameWithoutExtension(f)).Contains(a)) ? 0 : 1).FirstOrDefault()
                : null;
        using var k = Uninstall(c);
        var icon = (k?.GetValue("DisplayIcon") as string)?.Split(',')[0].Trim('"');
        if (icon is not null && icon.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) && File.Exists(icon)
            && !Path.GetFileName(icon).Contains("unins", StringComparison.OrdinalIgnoreCase)) return icon;
        var dir = (k?.GetValue("InstallLocation") as string)?.Trim('"');
        if (dir is not null && Directory.Exists(dir))
            return Directory.EnumerateFiles(dir, "*.exe").Where(f => !Path.GetFileName(f).Contains("unins", StringComparison.OrdinalIgnoreCase))
                .OrderBy(f => c.Aliases.Any(a => Companions.Key(Path.GetFileNameWithoutExtension(f)).Contains(a)) ? 0 : 1).FirstOrDefault();
        return null;
    }

    static RegistryKey? Uninstall(Companion c)
    {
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
                    var k = root.OpenSubKey(name);
                    var display = Companions.Key((k?.GetValue("DisplayName") as string ?? "") + " " + name);
                    if (c.Aliases.Any(a => display.Contains(a))) return k;
                    k?.Dispose();
                }
            }
            catch (Exception) { }
        }
        return null;
    }

    internal static async Task<string?> RunWinget(string args, CancellationToken ct)
    {
        var psi = new ProcessStartInfo("winget", args)
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true };
        Process p;
        try { p = Process.Start(psi)!; }
        catch (Exception) { return "Windows' package manager (winget) is not on this PC. Install \"App Installer\" from the Microsoft Store."; }
        using (p)
        {
            var output = p.StandardOutput.ReadToEndAsync(ct);
            await p.WaitForExitAsync(ct);
            // 0x8A15002B: nothing newer / already installed.
            if (p.ExitCode is 0 or unchecked((int)0x8A15002B)) return null;
            var last = (await output).Split('\n').Select(l => l.Trim()).LastOrDefault(l => l.Length > 3 && !Regex.IsMatch(l, @"^[\-\\|/█▒ ]+$"));
            return last ?? $"winget stopped with code {p.ExitCode}.";
        }
    }
}

/// <summary>
/// Settings a theme's instructions give for a tool, written into that tool's own settings for the user. So far Tacky Borders
/// ("Radius = 0 (Square) color is #1E2E36 border_width: 4 border_offset: -1"): its config.yaml, which it reloads by itself.
/// </summary>
public static class ToolSettings
{
    public static string TackyConfig => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".config", "tacky-borders", "config.yaml");

    /// <summary>The settings a note asks for, as tacky-borders' global keys. Empty when it names none.</summary>
    public static Dictionary<string, string> TackyFrom(string note)
    {
        var s = new Dictionary<string, string>();
        var width = Regex.Match(note, @"border[_\s-]?width\s*[:=]?\s*(\d+)", RegexOptions.IgnoreCase);
        if (width.Success) s["border_width"] = width.Groups[1].Value;
        var offset = Regex.Match(note, @"border[_\s-]?offset\s*[:=]?\s*(-?\d+)", RegexOptions.IgnoreCase);
        if (offset.Success) s["border_offset"] = offset.Groups[1].Value;
        var radius = Regex.Match(note, @"radius\s*[:=]?\s*(-?\d+|square|round(small)?|auto)", RegexOptions.IgnoreCase);
        if (radius.Success)
            s["border_radius"] = radius.Groups[1].Value.ToLowerInvariant() switch
            {
                "0" or "square" => "Square", "round" => "Round", "roundsmall" => "RoundSmall", "auto" => "Auto", var n => n,
            };
        var color = Regex.Match(note, @"colou?r[^#]{0,12}(#[0-9a-f]{6}\b)", RegexOptions.IgnoreCase);
        if (color.Success) { s["active_color"] = $"\"{color.Groups[1].Value.ToUpperInvariant()}\""; }
        return s;
    }

    /// <summary>
    /// Writes <paramref name="values"/> under "global:" in tacky-borders' config, keeping everything else; a copy of the old
    /// file is kept beside it (config.yaml.before-theme-exchange). Creates a small config when there is none yet.
    /// </summary>
    public static void ApplyTacky(Dictionary<string, string> values, string? path = null, InstallRecord? record = null)
    {
        path ??= TackyConfig;
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        if (!File.Exists(path))
        {
            File.WriteAllText(path, "watch_config_changes: True\n\nglobal:\n" + string.Concat(values.Select(v => $"  {v.Key}: {v.Value}\n")));
            record?.AddFile(path, null);
            return;
        }
        // The user's own settings, from before Theme Exchange first changed them: kept once, never overwritten.
        var original = path + ".before-theme-exchange";
        if (!File.Exists(original)) File.Copy(path, original);
        record?.AddFile(path, original);
        var lines = File.ReadAllLines(path).ToList();
        var g = lines.FindIndex(l => Regex.IsMatch(l, @"^global:\s*$"));
        if (g < 0) { lines.Add(""); lines.Add("global:"); g = lines.Count - 1; }
        int end = g + 1;
        while (end < lines.Count && (lines[end].Length == 0 || lines[end].StartsWith(' ') || lines[end].StartsWith('#'))) end++;
        foreach (var (key, value) in values)
        {
            // The key directly under global (two spaces), and any nested block of it (a gradient color) goes with it.
            var at = lines.FindIndex(g + 1, end - g - 1, l => Regex.IsMatch(l, $@"^  {key}\s*:"));
            if (at >= 0)
            {
                var stop = at + 1;
                while (stop < end && lines[stop].StartsWith("    ")) stop++;
                lines.RemoveRange(at, stop - at);
                end -= stop - at;
                lines.Insert(at, $"  {key}: {value}");
                end++;
            }
            else { lines.Insert(g + 1, $"  {key}: {value}"); end++; }
        }
        File.WriteAllLines(path, lines);
    }
}
