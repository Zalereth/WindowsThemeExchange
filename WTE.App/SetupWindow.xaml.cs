using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using WTE.Core;

namespace WTE.App;

/// <summary>
/// Everything a theme comes with besides the style: SecureUxTheme (handled by the app), the companion programs and fonts its
/// instructions recommend, and the parts of the pack made for those programs (StartAllBack's style, Windhawk's mods and
/// their settings, the icon theme, xoblite's menu, the Rainmeter skin). The user picks; each comes from its maker, and the
/// pack's parts are set into the tools the way the author made them. Windows asks for permission once for all of them.
/// </summary>
public partial class SetupWindow : Window
{
    static readonly HttpClient http = ThemeSearchClient.CreateHttp();
    readonly CompanionInstaller installer = new(http, InstallRecord.Current);
    readonly List<SetupItem> items = [];
    readonly PackReadme readme;
    readonly PackKit? kit;
    readonly string? themeKey;
    readonly bool light;
    bool running;

    /// <summary>True when the pack's parts were set into the tools (the kit is now the active one).</summary>
    public bool KitDone { get; private set; }

    /// <summary>Mods the previous theme's pack turned on: turned off in the same permission step, unless this pack uses them.</summary>
    public IReadOnlyList<string> TurnOff { get; init; } = [];

    /// <summary>True when <see cref="TurnOff"/> went through (else the caller turns them off by itself).</summary>
    public bool TurnedOff { get; private set; }

    /// <param name="justInstalled">Opened right after installing (the restore point was made then), not from the card later.</param>
    /// <param name="autoStart">Install what is picked straight away (the user chose "set everything up for me").</param>
    /// <param name="kit">The pack's parts for its tools, if it has any.</param>
    /// <param name="themeKey">The theme's key, to note which kit is set.</param>
    /// <param name="light">The variant in use is light (StartAllBack gets the author's light style).</param>
    public SetupWindow(string theme, PackReadme readme, bool justInstalled = false, bool autoStart = false,
        PackKit? kit = null, string? themeKey = null, bool light = false)
    {
        InitializeComponent();
        this.readme = readme;
        this.kit = kit;
        this.themeKey = themeKey;
        this.light = light;
        Heading.Text = $"Set up {theme} the way its author made it";
        Intro.Text = "Visual styles cannot reach the taskbar, Start menu, icons or title bar backdrops on Windows 11, so authors " +
                     "pair them with these tools. Each tool comes from its maker; the pack's own settings for them are set for you.";

        if (readme.WantsPatcher || kit is not null)
            items.Add(SetupItem.Done("SecureUxTheme", "Lets Windows load the theme. Its instructions name it or UltraUXThemePatcher; " +
                "Theme Exchange sets up SecureUxTheme for you, which does the same job.", App.Patcher.CanLoadAftermarket ? "Set up" : "Set up on first apply"));
        if (readme.WantsRestorePoint && justInstalled)
            items.Add(SetupItem.Done("Restore point", "Made by Windows before the theme was installed, when System Restore is on.", "Handled"));

        // The tools: the ones its instructions name, and the ones its pack has parts for.
        var tools = readme.Tools.ToList();
        foreach (var id in kit?.ToolIds() ?? [])
            if (Companions.ById(id) is { } c && !tools.Contains(c)) tools.Add(c);
        foreach (var c in tools) items.Add(SetupItem.ForTool(c, readme.ToolNotes.GetValueOrDefault(c.Id)));
        // "StartAllBack or ExplorerPatcher": one of them is enough. Keep the first picked, unless one is installed already.
        foreach (var group in readme.Choices)
        {
            var rows = items.Where(i => i.Tool is { } t && group.Contains(t.Id)).ToList();
            var keep = rows.Any(r => r.Installed) ? null : rows.FirstOrDefault(r => r.IsChecked) ?? rows.FirstOrDefault();
            foreach (var r in rows)
            {
                if (r != keep) r.IsChecked = false;
                r.Detail = $"Or {string.Join(" or ", rows.Where(o => o != r).Select(o => o.Name))}: one is enough.  " + r.Detail;
            }
        }
        // Fonts in the pack itself install from the pack; others from their makers.
        var packFonts = kit?.Fonts.Select(FontName).ToList() ?? [];
        foreach (var f in readme.Fonts.Where(f => !packFonts.Any(p => Companions.Key(p).StartsWith(Companions.Key(f)))))
            items.Add(SetupItem.ForFont(Companions.FontFor(f)));
        if (kit is not null) AddKitRows(kit);

        Items.ItemsSource = items;
        Refresh();
        if (autoStart && items.Any(i => i.IsChecked && i.CanPick))
        {
            Intro.Text = "Setting up what its author made it with: the free apps, fonts, and the pack's settings for them. " +
                         "Paid apps are only installed if you pick them.";
            Loaded += (_, _) => Install_Click(this, new RoutedEventArgs());
        }
    }

    void AddKitRows(PackKit k)
    {
        if (k.Variants.Count > 0)
        {
            VariantBar.Visibility = Visibility.Visible;
            VariantBox.Items.Add("Standard colours");
            foreach (var v in k.Variants) VariantBox.Items.Add(v);
            // The author's dark variant for a dark theme ("Windows 11 Taskbar Styler (DARK)"), else the standard colours.
            VariantBox.SelectedIndex = k.VariantFor(light) is { } fits ? k.Variants.IndexOf(fits) + 1 : 0;
        }
        if (k.SabStyles.Count + k.SabOrbs.Count > 0)
            items.Add(SetupItem.ForKit(KitPart.StartAllBack, "Taskbar style for StartAllBack",
                $"{string.Join(" and ", k.SabStyles.Select(Path.GetFileNameWithoutExtension))}{(k.SabOrbs.Count > 0 ? ", with its Start button" : "")}.",
                $"The {(light ? "light" : "dark")} one is used, to match the theme. The taskbar restarts for a moment to load it."));
        if (k.Mods.Count > 0)
        {
            var names = k.Mods.Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            items.Add(SetupItem.ForKit(KitPart.Mods, $"{names.Count} Windhawk mods, with the author's settings", string.Join(", ", names) + ".",
                "Each is installed or updated from Windhawk's catalog, turned on, and set exactly as in the pack." +
                (k.CustomMods.Count > 0 ? $" The pack's {k.CustomMods.Count} experimental mods are not in the catalog, so they are left out." : "")));
        }
        if (k.IconThemeFor(light) is { } icons)
            items.Add(SetupItem.ForKit(KitPart.Icons, "System icons", $"The icon theme \"{Path.GetFileName(icons)}\", through Windhawk's Resource Redirect mod.",
                "Folders, drives and system icons in Explorer change to the author's. Windows' own files are not touched."));
        if (k.Xoblite is not null)
        {
            // Optional: set up only when ticked (pre-ticked if xoblite is already on this PC).
            var hasIt = Companions.ById("xoblite") is { } xo && CompanionInstaller.IsInstalled(xo);
            var row = SetupItem.ForKit(KitPart.Xoblite, "Right-click menu (xoblite)", "The author's menu settings and styles for xoblite.",
                "Optional. xoblite replaces the desktop's right-click menu and starts with Windows, on top of Explorer. Leave it off to keep Windows' own menu.");
            row.IsChecked = hasIt;
            items.Add(row);
        }
        if (k.Skins.Count > 0)
            items.Add(SetupItem.ForKit(KitPart.Skin, "Rainmeter skin", string.Join(", ", k.Skins.Select(Path.GetFileNameWithoutExtension)) + ".",
                "The one matching the colours above is loaded."));
        if (k.BorderConfigFor(light) is { } borders)
            items.Add(SetupItem.ForKit(KitPart.Borders, "Window borders (Tacky Borders)",
                $"The author's {(k.BorderConfigs.Count > 1 ? (light ? "light" : "dark") + " " : "")}border settings: {Path.GetFileNameWithoutExtension(borders)}.",
                "Written into Tacky Borders' config; yours is kept aside and comes back with Restore Windows default."));
        // Optional, like the tools: ticked when the tool is already on this PC (or when you tick the tool above).
        static bool Has(string id) => Companions.ById(id) is { } t && CompanionInstaller.IsInstalled(t);
        if (k.BlurConfigFor(light) is { } blur)
        {
            var row = SetupItem.ForKit(KitPart.Blur, "Title bar glass (DWMBlurGlass)",
                $"The author's {(k.BlurConfigs.Count > 1 ? (light ? "light" : "dark") + " " : "")}settings: {Path.GetFileNameWithoutExtension(blur)}.",
                "Optional. Written into DWMBlurGlass' config and shown at once; yours is kept aside and comes back with Restore Windows default.");
            row.IsChecked = Has(SystemTools.DwmBlurGlass);
            items.Add(row);
        }
        if (k.ExplorerBlurConfigFor(light) is { } ebm)
        {
            var row = SetupItem.ForKit(KitPart.ExplorerBlur, "Explorer backdrop (ExplorerBlurMica)",
                $"The author's settings: {Path.GetFileName(Path.GetDirectoryName(ebm))}.",
                "Optional. Written into ExplorerBlurMica's config; Explorer restarts for a moment to load it. Yours is kept aside.");
            row.IsChecked = Has(SystemTools.ExplorerBlurMica);
            items.Add(row);
        }
        if (k.Fonts.Count > 0)
        {
            var row = SetupItem.ForKit(KitPart.Fonts, $"{k.Fonts.Count} font file{(k.Fonts.Count == 1 ? "" : "s")} from the pack",
                string.Join(", ", k.Fonts.Select(FontName).Distinct()) + ".", "Installed for you only, no administrator permission needed.");
            if (k.Fonts.All(f => CompanionInstaller.IsFontInstalled(FontName(f)))) row.MarkInstalled("Installed");
            items.Add(row);
        }
    }

    /// <summary>"GeistMono-Italic-VariableFont_wght.ttf" → "GeistMono".</summary>
    static string FontName(string file) =>
        System.Text.RegularExpressions.Regex.Replace(Path.GetFileNameWithoutExtension(file), @"[-_].*$", "");

    void Refresh()
    {
        var n = items.Count(i => i.IsChecked && i.CanPick);
        InstallButton.IsEnabled = !running && n > 0;
        InstallText.Text = n == 0 ? "Set up selected" : $"Set up {n} selected";
        if (!running && items.All(i => !i.CanPick || i.Installed)) { CloseButton.Content = "Done"; }
        foreach (var i in items) i.PropertyChanged -= Changed;
        foreach (var i in items) i.PropertyChanged += Changed;
    }

    void Changed(object? s, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(SetupItem.IsChecked)) return;
        // Ticking an optional tool ticks the pack's settings for it, and the other way round for unticking.
        if (s is SetupItem { Tool: { } t } tool && !tool.Installed
            && (t.Id == SystemTools.DwmBlurGlass ? KitPart.Blur : t.Id == SystemTools.ExplorerBlurMica ? KitPart.ExplorerBlur : (KitPart?)null) is { } part
            && items.FirstOrDefault(i => i.Part == part) is { } row && row.IsChecked != tool.IsChecked)
            row.IsChecked = tool.IsChecked;
        Refresh();
    }

    async void Install_Click(object sender, RoutedEventArgs e)
    {
        var picked = items.Where(i => i.IsChecked && i.CanPick).ToList();
        if (picked.Count == 0) return;
        running = true;
        Busy.Visibility = Visibility.Visible;
        CloseButton.IsEnabled = false;
        VariantBox.IsEnabled = false;
        Refresh();
        var progress = new Progress<string>(s => StatusText.Text = s);
        int ok = 0;
        var problems = new List<string>();

        // 1. Programs and fonts from their makers.
        foreach (var item in picked.Where(i => i.Part is null))
        {
            item.Detail = "Installing…";
            string? error;
            try
            {
                error = item.Tool is { } t ? await installer.InstallAsync(t, progress)
                    : await installer.InstallFontAsync(item.Font!, progress);
            }
            catch (Exception ex) { error = ex.Message; }
            if (error is null)
            {
                ok++;
                item.MarkInstalled();
                if (item.Tool is { } tool && FollowSettings(tool) is { } done) item.Detail = done;
            }
            else { item.Detail = error; problems.Add($"{item.Name}: {error}"); }
        }

        // 2. The pack's parts, set into those tools.
        var parts = picked.Where(i => i.Part is not null).ToList();
        if (kit is not null && parts.Count > 0)
        {
            try { ok += await SetUpKit(kit, parts, progress, problems); }
            catch (Exception ex) { problems.Add(ex.Message); }
        }

        running = false;
        Busy.Visibility = Visibility.Collapsed;
        CloseButton.IsEnabled = true;
        CloseButton.Content = "Done";
        StatusText.Text = problems.Count == 0 ? $"All {ok} set up." : $"{ok} of {picked.Count} set up. {string.Join("  ", problems)}";
        Refresh();
    }

    async Task<int> SetUpKit(PackKit k, List<SetupItem> parts, IProgress<string> progress, List<string> problems)
    {
        bool On(KitPart p) => parts.Any(i => i.Part == p);
        SetupItem Row(KitPart p) => parts.First(i => i.Part == p);
        var variant = VariantBox.SelectedIndex > 0 ? VariantBox.SelectedItem as string : null;
        int ok = 0;

        // What each part needs: say so instead of failing quietly.
        bool Needs(KitPart part, string toolId)
        {
            if (!On(part)) return false;
            if (Companions.ById(toolId) is { } t && CompanionInstaller.IsInstalled(t)) return true;
            Row(part).Detail = $"Needs {Companions.ById(toolId)?.Name ?? toolId}: tick it above to install it, then set this up again.";
            problems.Add($"{Row(part).Name} needs {Companions.ById(toolId)?.Name}.");
            return false;
        }
        var choice = new KitChoice(variant, light,
            StartAllBack: Needs(KitPart.StartAllBack, "startallback"), Mods: Needs(KitPart.Mods, "windhawk"),
            Icons: Needs(KitPart.Icons, "windhawk"), Xoblite: Needs(KitPart.Xoblite, "xoblite"), Skin: On(KitPart.Skin),
            Blur: Needs(KitPart.Blur, SystemTools.DwmBlurGlass), ExplorerBlur: Needs(KitPart.ExplorerBlur, SystemTools.ExplorerBlurMica));
        var kitInstaller = new KitInstaller(http, InstallRecord.Current);

        // Administrator step: Windhawk mods, and copies into StartAllBack's and Windhawk's folders.
        var adminParts = new[] { (KitPart.StartAllBack, choice.StartAllBack), (KitPart.Mods, choice.Mods), (KitPart.Icons, choice.Icons),
                (KitPart.Blur, choice.Blur), (KitPart.ExplorerBlur, choice.ExplorerBlur) }
            .Where(p => p.Item2).Select(p => p.Item1).ToList();
        if (adminParts.Count > 0)
        {
            foreach (var p in adminParts) Row(p).Detail = "Preparing…";
            var (plan, notes) = await kitInstaller.PrepareAsync(k, choice, progress);
            problems.AddRange(notes);
            plan.TurnOff = TurnOff.ToList();
            var file = Path.Combine(Path.GetTempPath(), $"wte-kit-{Guid.NewGuid():N}.json");
            plan.Save(file);
            StatusText.Text = "Setting the pack's styles and mods into StartAllBack and Windhawk… Windows asks for permission.";
            var code = await ThemeActions.RunElevatedAsync($"--apply-kit \"{file}\"");
            if (code is null) problems.Add("Cancelled: Windows' permission is needed to set StartAllBack's and Windhawk's parts.");
            else
            {
                TurnedOff = true;
                var done = File.Exists(file) ? KitPlan.Load(file) : plan;
                if (File.Exists(file + ".error.txt")) problems.Add(File.ReadAllText(file + ".error.txt"));
                problems.AddRange(done.Problems);
                if (choice.StartAllBack) StatusText.Text = "Restarting the taskbar to load its new style…";
                var said = await kitInstaller.FinishAsync(k, choice, done);
                foreach (var p in adminParts)
                {
                    Row(p).MarkInstalled("Set up");
                    Row(p).Detail = p switch
                    {
                        KitPart.Mods => string.Join(", ", done.Mods.Where(m => m.Id != "icon-resource-redirect").Select(m => $"{m.Id} {m.Version}")) + ": installed, on, and set.",
                        KitPart.Icons => "Icon theme copied, and Resource Redirect pointed at it.",
                        KitPart.Blur => "DWMBlurGlass now uses the author's settings.",
                        KitPart.ExplorerBlur => "ExplorerBlurMica now uses the author's settings.",
                        _ => said.FirstOrDefault(s => s.StartsWith("StartAllBack")) ?? "Set.",
                    };
                    ok++;
                }
            }
            try { File.Delete(file); File.Delete(file + ".error.txt"); } catch (Exception) { }
        }

        if (choice.Xoblite)
        {
            StatusText.Text = "Setting up xoblite…";
            if (kitInstaller.SetUpXoblite(k) is { } error) { Row(KitPart.Xoblite).Detail = error; problems.Add($"xoblite: {error}"); }
            else { Row(KitPart.Xoblite).MarkInstalled("Set up"); Row(KitPart.Xoblite).Detail = "Running with the author's menu, and starts with Windows."; ok++; }
        }
        if (choice.Skin)
        {
            StatusText.Text = "Loading the Rainmeter skin…";
            try
            {
                var name = await Task.Run(() => kitInstaller.SetUpSkin(k, variant));
                Row(KitPart.Skin).MarkInstalled("Set up");
                Row(KitPart.Skin).Detail = CompanionInstaller.IsInstalled(Companions.ById("rainmeter")!)
                    ? $"{name} is on the desktop." : $"{name} is ready; it shows once Rainmeter is installed.";
                ok++;
            }
            catch (Exception ex) { Row(KitPart.Skin).Detail = ex.Message; problems.Add($"Rainmeter skin: {ex.Message}"); }
        }
        if (On(KitPart.Borders))
        {
            StatusText.Text = "Setting the window borders…";
            try
            {
                var name = kitInstaller.SetUpBorders(k, light);
                Row(KitPart.Borders).MarkInstalled("Set up");
                Row(KitPart.Borders).Detail = CompanionInstaller.IsInstalled(Companions.ById("tackyborders")!)
                    ? $"{name}: Tacky Borders is drawing them." : $"{name} is in Tacky Borders' config; the borders show once it is installed.";
                ok++;
            }
            catch (Exception ex) { Row(KitPart.Borders).Detail = ex.Message; problems.Add($"Window borders: {ex.Message}"); }
        }
        if (On(KitPart.Fonts))
        {
            StatusText.Text = "Installing the pack's fonts…";
            await installer.InstallFontFilesAsync(k.Fonts.Select(f => (Path.GetFileName(f), File.ReadAllBytes(f))));
            Row(KitPart.Fonts).MarkInstalled("Installed");
            ok++;
        }

        if (themeKey is not null) { App.Settings.ActiveKit = themeKey; App.Settings.Save(); }
        KitDone = true;
        return ok;
    }

    /// <summary>
    /// Settings the theme's instructions give for a tool, written into the tool for the user, and portable tools started
    /// (they work only while running). Returns what was done, or null.
    /// </summary>
    string? FollowSettings(Companion tool)
    {
        string? done = null;
        if (tool.Id == "tackyborders" && readme.ToolNotes.GetValueOrDefault(tool.Id) is { } note && ToolSettings.TackyFrom(note) is { Count: > 0 } s)
        {
            try
            {
                ToolSettings.ApplyTacky(s, record: InstallRecord.Current);
                done = "Installed and set up as the theme asks: " + string.Join(", ", s.Select(kv => $"{kv.Key.Replace('_', ' ')} {kv.Value.Trim('"')}")) + ".";
            }
            catch (Exception ex) { done = $"Installed, but its settings could not be written: {ex.Message}"; }
        }
        // xoblite starts once the pack's settings are in (below); other portable tools start now.
        if (tool.IsPortable && tool.Id != "xoblite" && Toolkit.ProgramOf(tool) is { } exe)
            try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exe) }); }
            catch (Exception) { }
        return done;
    }

    void Page_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not SetupItem { Page: { } url }) return;
        if (running) return;
        Close();
        ThemeActions.OpenUrl(url);
    }

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}

/// <summary>The parts of a pack made for its tools.</summary>
public enum KitPart { StartAllBack, Mods, Icons, Xoblite, Skin, Fonts, Borders, Blur, ExplorerBlur }

/// <summary>One row: a step the app already handled, a program, a font, or a part of the pack.</summary>
public sealed class SetupItem : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public required string Name { get; init; }
    public required string What { get; init; }
    public string? Page { get; init; }
    public Companion? Tool { get; init; }
    public FontSource? Font { get; init; }
    public KitPart? Part { get; init; }
    bool handled;

    string detail = "";
    public string Detail { get => detail; set { detail = value; Changed(); } }

    string tag = "";
    public string Tag { get => tag; private set { tag = value; Changed(); } }
    string tagColor = "#33FFFFFF";
    public Brush TagBrush => Ui.Brush(tagColor);

    public bool Installed { get; private set; }

    bool isChecked;
    public bool IsChecked { get => isChecked; set { isChecked = value; Changed(); } }

    /// <summary>Can be installed from here (not handled already, not installed, not page-only).</summary>
    public bool CanPick => !handled && !Installed && Tool?.Way != InstallWay.PageOnly;
    public Visibility CheckVisibility => handled || Tool?.Way == InstallWay.PageOnly || Installed ? Visibility.Collapsed : Visibility.Visible;
    public Visibility GlyphVisibility => CheckVisibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    public string Glyph => handled || Installed ? "" : "";
    public Brush GlyphBrush => handled || Installed ? Ui.Brush("#6CCB5F") : Ui.Brush("#A6FFFFFF");
    public Visibility PageVisibility => Page is null ? Visibility.Collapsed : Visibility.Visible;

    public static SetupItem Done(string name, string what, string tag) =>
        new() { Name = name, What = what, handled = true, tag = tag, tagColor = "#B3107C10" };

    public static SetupItem ForTool(Companion c, string? authorNote)
    {
        var installed = CompanionInstaller.IsInstalled(c);
        var item = new SetupItem
        {
            // The theme author's own words about it come first: what it is for here, and settings to use.
            Name = c.Name, What = authorNote is null ? c.What : $"Its instructions: “{authorNote}”", Page = c.Page, Tool = c,
            detail = $"{(authorNote is null ? "" : c.What + ". ")}By {c.Author}. {c.Note ?? c.HowText}.",
            Installed = installed,
            // Free tools are picked; a paid one is the user's call.
            isChecked = !installed && !c.Paid && !c.IsOptional && c.Way != InstallWay.PageOnly,
        };
        if (c.IsOptional && !installed) item.detail = "Optional, so it's left off: tick it only if you want it. " + item.detail;
        item.SetTag(installed ? ("Installed", "#B3107C10") : c.IsOptional ? ("Optional", "#4DFFFFFF") : c.Paid ? ("Paid", "#B38A5A00") : c.Way == InstallWay.PageOnly ? ("By hand", "#4DFFFFFF") : ("Free", "#805236C4"));
        return item;
    }

    public static SetupItem ForFont(FontSource f)
    {
        var installed = CompanionInstaller.IsFontInstalled(f.Name);
        var item = new SetupItem
        {
            Name = f.Name, What = "Font used by the theme", Page = f.Page, Font = f,
            detail = $"By {f.Author}, {f.License}. Installs for you only, no administrator permission needed.",
            Installed = installed, isChecked = !installed,
        };
        item.SetTag(installed ? ("Installed", "#B3107C10") : ("Font", "#805236C4"));
        return item;
    }

    public static SetupItem ForKit(KitPart part, string name, string what, string detail)
    {
        var item = new SetupItem { Name = name, What = what, Part = part, detail = detail, isChecked = true };
        item.SetTag(("From the pack", "#B32F6FB5"));
        return item;
    }

    void SetTag((string Text, string Color) t) { tag = t.Text; tagColor = t.Color; }

    public void MarkInstalled(string label = "Installed")
    {
        Installed = true;
        isChecked = false;
        SetTag((label, "#B3107C10"));
        detail = label + ".";
        Changed(null);
    }

    void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
