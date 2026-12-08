using System.Text.RegularExpressions;

namespace WTE.Core;

/// <summary>Where a theme came from.</summary>
public enum ThemeSource { Windows, Aftermarket, Mine }

/// <summary>
/// A Windows theme file (.theme): an INI file that Windows applies when it is opened. It names the wallpaper, the accent
/// color, light or dark mode, the visual style (.msstyles), and optionally sounds, cursors and icons.
/// </summary>
public sealed record ThemeFile
{
    /// <summary>The comment line this app writes into themes it makes: "; WTE made-for=24H2".</summary>
    public const string MarkerPrefix = "; WTE made-for=";

    public required string Path { get; init; }
    public required string Name { get; init; }
    /// <summary>The wallpaper's full path (environment variables expanded), or null when the theme has none.</summary>
    public string? Wallpaper { get; init; }
    /// <summary>The accent color as #RRGGBB, or null when the theme does not set one.</summary>
    public string? Accent { get; init; }
    /// <summary>"Dark", "Light", or null when not set.</summary>
    public string? AppMode { get; init; }
    public string? SystemMode { get; init; }
    /// <summary>The visual style's full path, or null when the theme does not name one.</summary>
    public string? VisualStyle { get; init; }
    public bool HasSounds { get; init; }
    public bool HasCursors { get; init; }
    public bool HasIcons { get; init; }
    /// <summary>Made with this app; <see cref="MadeFor"/> says for which Windows.</summary>
    public bool MadeWithWte { get; init; }
    public WindowsRelease? MadeFor { get; init; }
    /// <summary>Who made it, as the file says (see <see cref="FindAuthor"/>).</summary>
    public string? Author { get; init; }
    /// <summary>Where it is published ("; WTE source=https://..."), as written by this app.</summary>
    public string? SourceUrl { get; init; }

    /// <summary>The style is not one of Windows' own (it needs a patcher such as SecureUxTheme).</summary>
    public bool IsAftermarket => VisualStyle is not null && !IsWindowsStyle(VisualStyle);
    public bool StyleMissing => VisualStyle is not null && !File.Exists(VisualStyle);

    /// <summary>The folder the visual style sits in ("Delta" for ...\Themes\Delta\Delta - Dark.msstyles).</summary>
    public string? StyleFamily => VisualStyle is null ? null : System.IO.Path.GetFileName(System.IO.Path.GetDirectoryName(VisualStyle));

    /// <summary>Reads a .theme file from disk.</summary>
    public static ThemeFile Load(string path) => Parse(File.ReadAllText(path), path);

    /// <summary>Reads the text of a .theme file. <paramref name="path"/> gives the fallback name.</summary>
    public static ThemeFile Parse(string text, string path)
    {
        var ini = Ini.Parse(text);
        string? Get(string section, string key) =>
            ini.TryGetValue(section, out var s) && s.TryGetValue(key, out var v) && v.Length > 0 ? v : null;

        // Built-in themes name themselves with a resource reference ("@%SystemRoot%\...\themeui.dll,-2013"): use the file name.
        var name = Get("Theme", "DisplayName");
        if (name is null || name.StartsWith('@')) name = System.IO.Path.GetFileNameWithoutExtension(path);

        var marker = Regex.Match(text, "^" + Regex.Escape(MarkerPrefix) + @"(\S+)", RegexOptions.Multiline);
        return new ThemeFile
        {
            Path = path,
            Name = name,
            Wallpaper = ExpandPath(Get(@"Control Panel\Desktop", "Wallpaper")),
            Accent = ParseColor(Get("VisualStyles", "ColorizationColor")),
            AppMode = Get("VisualStyles", "AppMode"),
            SystemMode = Get("VisualStyles", "SystemMode"),
            VisualStyle = ExpandPath(Get("VisualStyles", "Path")),
            HasSounds = ini.Keys.Any(k => k.StartsWith(@"AppEvents\Schemes", StringComparison.OrdinalIgnoreCase)),
            HasCursors = ini.TryGetValue(@"Control Panel\Cursors", out var cur) && cur.Keys.Any(k => !k.StartsWith("DefaultValue", StringComparison.OrdinalIgnoreCase)),
            HasIcons = ini.Any(s => s.Key.EndsWith(@"\DefaultIcon", StringComparison.OrdinalIgnoreCase)
                                   && s.Value.Values.Any(v => v.Contains(@"\Themes\", StringComparison.OrdinalIgnoreCase))),
            MadeWithWte = marker.Success,
            MadeFor = marker.Success ? WindowsRelease.ForName(marker.Groups[1].Value) : null,
            Author = FindAuthor(text),
            SourceUrl = Comment(text, "source"),
        };
    }

    /// <summary>The value of a "; WTE key=value" comment line.</summary>
    static string? Comment(string text, string key)
    {
        var m = Regex.Match(text, $@"^; WTE {key}=(.+?)\s*$", RegexOptions.Multiline);
        return m.Success && m.Groups[1].Value.Length > 0 ? m.Groups[1].Value : null;
    }

    /// <summary>
    /// Who made the theme: a "; WTE author=" line, else the copyright comment theme authors put at the top
    /// ("; Copyright © NIIVU DESIGNS 2025."). Microsoft's own notice is not a credit.
    /// </summary>
    public static string? FindAuthor(string text)
    {
        if (Comment(text, "author") is { } a) return a;
        var m = Regex.Match(text, @"^;\s*Copyright\s*(?:©|\(c\)|�|©|&copy;)?\s*(?:\d{4}(?:\s*-\s*\d{4})?\s*,?\s*)?(.+?)[\s,.]*(?:\d{4}(?:\s*-\s*\d{4})?)?[\s.]*$",
            RegexOptions.Multiline | RegexOptions.IgnoreCase);
        if (!m.Success) return null;
        var who = m.Groups[1].Value.Trim(' ', '.', ',');
        if (who.Length == 0 || who.Contains("Microsoft", StringComparison.OrdinalIgnoreCase)) return null;
        return who;
    }

    /// <summary>Expands environment variables and %ResourceDir% (Windows' own variable for C:\Windows\Resources).</summary>
    public static string? ExpandPath(string? v)
    {
        if (v is null) return null;
        v = Regex.Replace(v, "%ResourceDir%", ResourceDir.Replace("$", "$$"), RegexOptions.IgnoreCase);
        return Environment.ExpandEnvironmentVariables(v);
    }

    public static string ResourceDir => System.IO.Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "Resources");

    /// <summary>Windows' own styles live in Resources\Themes\aero (aero.msstyles, aerolite.msstyles).</summary>
    public static bool IsWindowsStyle(string path) =>
        path.Contains(@"\Themes\aero\", StringComparison.OrdinalIgnoreCase);

    /// <summary>"0XC40078D7" (alpha, red, green, blue) to "#0078D7".</summary>
    public static string? ParseColor(string? v)
    {
        if (v is null) return null;
        var hex = v.Trim();
        if (hex.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) hex = hex[2..];
        if (!uint.TryParse(hex, System.Globalization.NumberStyles.HexNumber, null, out var argb)) return null;
        return $"#{argb & 0xFFFFFF:X6}";
    }
}

/// <summary>A small INI reader: [section] headers and key=value lines; ; comments; case-insensitive names.</summary>
public static class Ini
{
    public static Dictionary<string, Dictionary<string, string>> Parse(string text)
    {
        var all = new Dictionary<string, Dictionary<string, string>>(StringComparer.OrdinalIgnoreCase);
        var cur = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        all[""] = cur;
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line.StartsWith(';')) continue;
            if (line.StartsWith('[') && line.EndsWith(']'))
            {
                var name = line[1..^1].Trim();
                if (!all.TryGetValue(name, out cur!)) all[name] = cur = new(StringComparer.OrdinalIgnoreCase);
                continue;
            }
            var eq = line.IndexOf('=');
            if (eq > 0) cur[line[..eq].Trim()] = line[(eq + 1)..].Trim();
        }
        return all;
    }
}
