using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Win32;

namespace WTE.Core;

/// <summary>A font file Theme Exchange installed, and its entry in the user's font list.</summary>
public sealed record InstalledFont(string Path, string Value);

/// <summary>A tool's settings file Theme Exchange changed: the copy of how it was (null when Theme Exchange created it).</summary>
public sealed record ChangedFile(string Path, string? Backup);

/// <summary>A registry value Theme Exchange set, and what it was before (null: it did not exist).</summary>
public sealed record RegValue(string Key, string Name, string? Previous);

/// <summary>
/// Everything Theme Exchange added to this PC, so "Restore Windows default" can take exactly that away and nothing else:
/// apps (only the ones it installed, not ones that were there before), fonts, tool settings, Rainmeter skins, SecureUxTheme,
/// and the theme that was in use before. Kept in %LocalAppData%\WTE\installed.json.
/// </summary>
public sealed class InstallRecord
{
    public static string DefaultPath => Path.Combine(Settings.Folder, "installed.json");

    public List<string> Tools { get; set; } = [];
    public List<InstalledFont> Fonts { get; set; } = [];
    public List<ChangedFile> Files { get; set; } = [];
    /// <summary>Rainmeter skin folders unpacked from theme packs.</summary>
    public List<string> Skins { get; set; } = [];
    /// <summary>Folders of icons and wallpapers it saved from packs.</summary>
    public List<string> Folders { get; set; } = [];
    public bool Patcher { get; set; }
    /// <summary>Registry values it set (StartAllBack's style, xoblite starting with Windows), with their old values.</summary>
    public List<RegValue> RegValues { get; set; } = [];
    /// <summary>Windhawk mods as they were before Theme Exchange first changed them.</summary>
    public List<ModBefore> Mods { get; set; } = [];
    /// <summary>Files it copied into Program Files (StartAllBack styles, icon themes): removed with administrator permission.</summary>
    public List<string> ProtectedFiles { get; set; } = [];
    /// <summary>The theme Windows used before Theme Exchange applied its first one.</summary>
    public string? ThemeBefore { get; set; }

    [JsonIgnore] public string FilePath { get; private set; } = DefaultPath;
    [JsonIgnore] public bool IsEmpty => Folders.Count == 0 && RegValues.Count == 0 && Mods.Count == 0 && Tools.Count == 0 && Fonts.Count == 0 && Files.Count == 0 && Skins.Count == 0 && !Patcher
        && RegValues.Count == 0 && Folders.Count == 0 && Mods.Count == 0 && ProtectedFiles.Count == 0;

    static readonly JsonSerializerOptions Json = new() { WriteIndented = true, DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };
    static readonly Lock gate = new();
    static InstallRecord? current;

    /// <summary>The record of this PC (loaded once).</summary>
    public static InstallRecord Current { get { lock (gate) return current ??= Load(); } }

    public static InstallRecord Load(string? path = null)
    {
        path ??= DefaultPath;
        InstallRecord r;
        try { r = File.Exists(path) ? JsonSerializer.Deserialize<InstallRecord>(File.ReadAllText(path), Json) ?? new() : new(); }
        catch (Exception) { r = new(); }
        r.FilePath = path;
        return r;
    }

    public void Save()
    {
        lock (gate)
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, Json));
        }
    }

    public void AddTool(string id) { lock (gate) if (!Tools.Contains(id)) Tools.Add(id); Save(); }
    public void AddFont(InstalledFont f) { lock (gate) if (!Fonts.Any(x => x.Path.Equals(f.Path, StringComparison.OrdinalIgnoreCase))) Fonts.Add(f); Save(); }
    public void AddFolder(string folder) { lock (gate) if (!Folders.Contains(folder, StringComparer.OrdinalIgnoreCase)) Folders.Add(folder); Save(); }
    public void AddSkin(string folder) { lock (gate) if (!Skins.Contains(folder, StringComparer.OrdinalIgnoreCase)) Skins.Add(folder); Save(); }

    /// <summary>Records a settings file before it is first changed (later changes keep the first, original copy).</summary>
    public void AddFile(string path, string? backup)
    {
        lock (gate) if (!Files.Any(f => f.Path.Equals(path, StringComparison.OrdinalIgnoreCase))) Files.Add(new(path, backup));
        Save();
    }

    /// <summary>Notes a registry value before it is first changed (later changes keep the first, original value).</summary>
    public void AddRegValue(string key, string name, string? previous)
    {
        lock (gate)
            if (!RegValues.Any(v => v.Key.Equals(key, StringComparison.OrdinalIgnoreCase) && v.Name.Equals(name, StringComparison.OrdinalIgnoreCase)))
                RegValues.Add(new(key, name, previous));
        Save();
    }

    /// <summary>Notes what an administrator kit step found and copied (the first state of each mod is kept).</summary>
    public void AddKitStep(KitPlan done)
    {
        lock (gate)
        {
            foreach (var m in done.Before) if (!Mods.Any(x => x.Id == m.Id)) Mods.Add(m);
            foreach (var f in done.Copied) if (!ProtectedFiles.Contains(f, StringComparer.OrdinalIgnoreCase)) ProtectedFiles.Add(f);
        }
        Save();
    }

    public void RememberThemeBefore(string? theme)
    {
        if (ThemeBefore is not null || theme is null) return;
        ThemeBefore = theme;
        Save();
    }
}

/// <summary>The parts of "Restore Windows default" that need no administrator rights.</summary>
public static class Restorer
{
    /// <summary>Removes the fonts Theme Exchange installed. Returns how many.</summary>
    public static int RemoveFonts(InstallRecord r)
    {
        int n = 0;
        using var key = Registry.CurrentUser.OpenSubKey(@"SOFTWARE\Microsoft\Windows NT\CurrentVersion\Fonts", writable: true);
        foreach (var f in r.Fonts.ToList())
        {
            try
            {
                RemoveFontResourceW(f.Path);
                key?.DeleteValue(f.Value, throwOnMissingValue: false);
                if (File.Exists(f.Path)) File.Delete(f.Path);
                r.Fonts.Remove(f);
                n++;
            }
            catch (Exception) { } // in use: it goes next time
        }
        PostMessageW(0xFFFF, 0x001D, 0, 0); // WM_FONTCHANGE
        r.Save();
        return n;
    }

    /// <summary>Puts tool settings back as they were before Theme Exchange changed them. Returns how many.</summary>
    public static int RestoreFiles(InstallRecord r)
    {
        int n = 0;
        foreach (var f in r.Files.ToList())
        {
            try
            {
                if (f.Backup is not null && File.Exists(f.Backup)) File.Copy(f.Backup, f.Path, overwrite: true);
                else if (f.Backup is null && File.Exists(f.Path)) File.Delete(f.Path); // it did not exist before
                r.Files.Remove(f);
                n++;
            }
            catch (Exception) { }
        }
        r.Save();
        return n;
    }

    /// <summary>Removes the Rainmeter skins Theme Exchange unpacked. Returns how many.</summary>
    public static int RemoveSkins(InstallRecord r)
    {
        int n = 0;
        foreach (var s in r.Skins.ToList())
        {
            try { if (Directory.Exists(s)) Directory.Delete(s, true); r.Skins.Remove(s); n++; }
            catch (Exception) { }
        }
        r.Save();
        return n;
    }

    /// <summary>Puts back registry values Theme Exchange set (HKCU only). Returns how many.</summary>
    public static int RestoreRegValues(InstallRecord r)
    {
        int n = 0;
        var touched = r.RegValues.Select(v => v.Key).Distinct().ToList();
        foreach (var v in r.RegValues.ToList())
        {
            try
            {
                if (!v.Key.StartsWith(@"HKCU\", StringComparison.OrdinalIgnoreCase)) continue;
                using var k = Registry.CurrentUser.CreateSubKey(v.Key[5..]);
                if (v.Previous is null) k.DeleteValue(v.Name, throwOnMissingValue: false);
                else k.SetValue(v.Name, v.Previous, v.Previous.Contains('%') ? RegistryValueKind.ExpandString : RegistryValueKind.String);
                r.RegValues.Remove(v);
                n++;
            }
            catch (Exception) { }
        }
        // Windows reads these only when told.
        if (touched.Any(k => k.EndsWith(@"Control Panel\Cursors", StringComparison.OrdinalIgnoreCase))) CursorSchemes.Refresh();
        if (touched.Any(k => k.Contains(@"Explorer\CLSID", StringComparison.OrdinalIgnoreCase) || k.Contains(@"Explorer.exe\Drives", StringComparison.OrdinalIgnoreCase)))
            DesktopIcons.Refresh();
        if (touched.Any(k => k.EndsWith(@"Control Panel\Desktop", StringComparison.OrdinalIgnoreCase)))
            using (var d = Registry.CurrentUser.OpenSubKey(@"Control Panel\Desktop")) Wallpapers.Apply(d?.GetValue("Wallpaper") as string ?? "");
        r.Save();
        return n;
    }

    /// <summary>Removes the icon and wallpaper folders Theme Exchange saved. Returns how many.</summary>
    public static int RemoveFolders(InstallRecord r)
    {
        int n = 0;
        foreach (var f in r.Folders.ToList())
        {
            try { if (Directory.Exists(f)) Directory.Delete(f, true); r.Folders.Remove(f); n++; }
            catch (Exception) { }
        }
        r.Save();
        return n;
    }

    /// <summary>The administrator part of undoing: Windhawk mods and Program Files copies. Null when there is none.</summary>
    public static KitUndo? KitUndo(InstallRecord r) =>
        r.Mods.Count == 0 && r.ProtectedFiles.Count == 0 ? null : new KitUndo { Mods = r.Mods.ToList(), Delete = r.ProtectedFiles.ToList() };

    public static void KitUndone(InstallRecord r)
    {
        r.Mods.Clear();
        r.ProtectedFiles.Clear();
        r.Save();
    }

    [DllImport("gdi32.dll", CharSet = CharSet.Unicode)] static extern bool RemoveFontResourceW(string file);
    [DllImport("user32.dll")] static extern bool PostMessageW(nint hwnd, uint msg, nint w, nint l);
}
