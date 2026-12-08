using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WTE.Core;

namespace WTE.App;

/// <summary>What the user agreed to install from a pack.</summary>
public sealed record ReviewChoice(
    bool Themes, string? ApplyTheme, bool RestorePoint, bool ToolParts,
    IReadOnlyList<IconSet> KeepIcons, IconSet? DesktopFrom, CursorSet? Cursors,
    bool KeepWallpapers, string? Background)
{
    public bool NeedsFiles => KeepIcons.Count > 0 || Cursors is not null || KeepWallpapers;
}

/// <summary>
/// Everything a download holds, read before anything is installed, with exactly what each part changes on this PC. Only
/// what stays ticked is installed.
/// </summary>
public partial class ReviewWindow : Window
{
    readonly PackContents pack;
    CheckBox? themes, apply, restore, tools, walls, background;
    ComboBox? applyBox, backgroundBox;
    readonly List<(IconSet Set, CheckBox Keep, CheckBox? Desktop)> iconRows = [];
    readonly List<(CursorSet Set, CheckBox Use)> cursorRows = [];

    public ReviewChoice? Choice { get; private set; }

    public ReviewWindow(PackContents pack, Credit? known = null)
    {
        InitializeComponent();
        this.pack = pack;
        KindText.Text = pack.Kind;
        Heading.Text = pack.Title;
        var author = known?.Author ?? pack.Author;
        ByText.Text = (author is null ? "" : $"by {author} · ") + Path.GetFileName(pack.Source.TrimEnd('\\'));
        SummaryText.Text = pack.Summary;
        Build();
    }

    void Build()
    {
        var running = App.Machine.Release;
        var noThemes = pack.Themes.Count == 0;

        if (pack.Themes.Count > 0)
        {
            var fit = pack.Offered.Count > 1 && pack.Picked is { } p
                ? $" It has sets for {string.Join(", ", pack.Offered.Select(o => o.Name))}; the {p.Name} set is used" +
                  (running is null ? "." : $" because this PC runs {running.Name}.")
                : "";
            themes = Row($"Add {Plural(pack.Themes.Count, "Windows theme")}",
                $"{List(pack.Themes, 8)}. Copied into C:\\Windows\\Resources\\Themes, where Windows keeps themes; Windows asks for administrator permission." + fit, true);
            if (!App.Patcher.CanLoadAftermarket)
                Note("Artists' themes need SecureUxTheme. Theme Exchange offers to set it up when you first apply one.");

            applyBox = new ComboBox { ItemsSource = pack.Themes, SelectedIndex = 0, MinWidth = 220, Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left };
            apply = Row("Apply it straight away", "Switches your look to this theme:", true, indent: true, extra: applyBox);
            themes.Checked += (_, _) => apply.IsEnabled = applyBox.IsEnabled = true;
            themes.Unchecked += (_, _) => { apply.IsChecked = false; apply.IsEnabled = applyBox.IsEnabled = false; };
            if (pack.Readme?.WantsRestorePoint == true)
                restore = Row("Make a restore point first", "Its instructions ask for one, so Windows saves a restore point before anything is copied.", true, indent: true);
        }

        // Parts for other apps, and the apps they need.
        var kit = pack.Kit;
        var parts = new List<string>();
        if (kit.SabStyles.Count > 0)
            parts.Add($"StartAllBack style ({List(kit.SabStyles.Select(s => Path.GetFileNameWithoutExtension(s)), 3)}): copied to C:\\Program Files\\StartAllBack\\Styles and set as your taskbar and Start menu style");
        else if (kit.SabOrbs.Count > 0)
            parts.Add($"{Plural(kit.SabOrbs.Count, "Start button picture")} for StartAllBack: copied to its Orbs folder, the one matching light or dark set");
        var mods = kit.Mods.Select(m => m.Name).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        if (mods.Count > 0)
            parts.Add($"{Plural(mods.Count, "Windhawk mod")} ({List(mods, 6)}): installed from Windhawk's catalog with the author's settings" +
                      (kit.Variants.Count > 0 ? $"; versions: {(kit.Mods.GroupBy(m => m.Name).Any(g => g.Any(m => m.Variant is null) && g.Any(m => m.Variant is not null)) ? "standard, " : "")}{List(kit.Variants, 6)}, the light or dark one picked to match" : "") +
                      (kit.StartOrbs is not null ? ". Its Start button picture is kept with the theme and the taskbar style pointed at it (no copying to C:\\Windhawk as the notes say)" : ""));
        if (kit.BlurConfigs.Count > 0)
            parts.Add($"DWMBlurGlass title bar glass ({List(kit.BlurConfigs.Select(Path.GetFileNameWithoutExtension), 3)}): the author's config, light or dark to match (optional: left off unless you tick DWMBlurGlass in the next step)");
        if (kit.ExplorerBlurConfigs.Count > 0)
            parts.Add("ExplorerBlurMica backdrop for File Explorer: the author's config (optional, like the tool)");
        if (kit.BorderConfigs.Count > 0)
            parts.Add($"Tacky Borders window borders ({List(kit.BorderConfigs.Select(Path.GetFileNameWithoutExtension), 3)}): the author's config, light or dark to match; yours is kept aside");
        if (kit.IconThemes.Count == 1) parts.Add($"system icon theme \"{Path.GetFileName(kit.IconTheme)}\": swaps Explorer's icons through Windhawk's Resource Redirect mod");
        else if (kit.IconThemes.Count > 1)
            parts.Add($"system icon themes ({List(kit.IconThemes.Select(Path.GetFileName).OfType<string>(), 3)}): the one matching light or dark swaps Explorer's icons through Windhawk's Resource Redirect mod");
        if (kit.Xoblite is not null) parts.Add("xoblite right-click desktop menu with the author's style (optional: left off unless you tick it in the next step)");
        if (kit.Skins.Count > 0) parts.Add($"{Plural(kit.Skins.Count, "Rainmeter skin")} ({List(kit.Skins.Select(s => Path.GetFileNameWithoutExtension(s)), 3)})");
        if (kit.Fonts.Count > 0) parts.Add($"{Plural(kit.Fonts.Count, "font")} ({List(kit.Fonts.Select(f => Path.GetFileNameWithoutExtension(f)), 4)}): installed for your account");
        var apps = kit.ToolIds().Concat(pack.Readme?.Tools.Select(t => t.Id) ?? []).Distinct().Select(Companions.ById).OfType<Companion>().ToList();
        // "StartAllBack or ExplorerPatcher": with one of them installed, the other is not needed.
        foreach (var group in pack.Readme?.Choices ?? [])
            if (apps.FirstOrDefault(a => group.Contains(a.Id) && CompanionInstaller.IsInstalled(a)) is { } have)
                apps.RemoveAll(a => a != have && group.Contains(a.Id) && !CompanionInstaller.IsInstalled(a));
        if (parts.Count > 0 || apps.Count > 0)
        {
            var appLine = apps.Count == 0 ? "" : "\n\nApps it uses: " + string.Join(", ", apps.Select(a => a.Name + (CompanionInstaller.IsInstalled(a) ? " (installed)" : a.IsOptional ? " (optional, not installed)" : a.Paid ? " (paid, your choice)" : " (will be installed)"))) + ".";
            var onlyFonts = kit.Fonts.Count > 0 && parts.Count == 1 && apps.Count == 0;
            tools = Row(onlyFonts ? "Install its fonts" : "Set up its apps and their styles",
                string.Join(".\n", parts.Select(s => "• " + char.ToUpper(s[0]) + s[1..])) + (parts.Count > 0 ? "." : "") + appLine +
                (onlyFonts ? "" : "\n\nThe next step lists each part again so you can pick; Windows asks for permission for Program Files and Windhawk."), true);
            if (kit.CustomMods.Count > 0)
                Note($"Not installed: {Plural(kit.CustomMods.Count, "custom Windhawk mod")} ({List(kit.CustomMods.Select(f => Path.GetFileName(f)), 3)}) that aren't in Windhawk's catalog. Add them in Windhawk yourself if you trust them.");
        }

        // Icon packs.
        foreach (var set in pack.IconSets)
        {
            var keep = Row($"Keep the {set.Name}{(set.Name.EndsWith("icons", StringComparison.OrdinalIgnoreCase) ? "" : " icons")} ({set.Count:N0})",
                $"Copied to Pictures\\Theme Exchange\\Icons\\{set.Name}, to use for folders and shortcuts (right-click › Properties › Change icon).", true);
            CheckBox? desk = null;
            if (set.Desktop.Count > 0)
            {
                desk = Row("Use them for the desktop icons",
                    "Changes " + string.Join(", ", set.Desktop.Keys.Select(DesktopIcons.Label)) + ".", noThemes && iconRows.All(r => r.Desktop is null), indent: true);
                var d = desk;
                d.Checked += (_, _) => { keep.IsChecked = true; foreach (var r in iconRows) if (r.Desktop is { } o && o != d) o.IsChecked = false; };
                keep.Unchecked += (_, _) => d.IsChecked = false;
            }
            iconRows.Add((set, keep, desk));
        }

        // Cursor sets: one can be used.
        foreach (var set in pack.CursorSets)
        {
            var use = Row($"Use {set.Name} as your mouse pointers",
                $"{set.Pointers.Count} of {CursorSchemes.Roles.Length} pointers: {List(set.Pointers.Keys.Select(Pointer), 6)}. The rest stay as they are.",
                noThemes && cursorRows.Count == 0);
            use.Checked += (_, _) => { foreach (var r in cursorRows) if (r.Use != use) r.Use.IsChecked = false; };
            cursorRows.Add((set, use));
        }

        // Wallpapers.
        if (pack.Wallpapers.Count > 0)
        {
            walls = Row($"Keep {Plural(pack.Wallpapers.Count, "wallpaper")}",
                $"Copied to Pictures\\Theme Exchange\\{pack.Title}.", noThemes || pack.Wallpapers.Count <= 50);
            backgroundBox = new ComboBox
            {
                ItemsSource = pack.Wallpapers.Select(w => Path.GetFileName(w)).ToList(), SelectedIndex = 0, MinWidth = 220,
                Margin = new Thickness(0, 6, 0, 0), HorizontalAlignment = HorizontalAlignment.Left,
            };
            background = Row("Set one as your desktop background", "Picture:", noThemes, indent: true, extra: backgroundBox);
            background.Checked += (_, _) => walls.IsChecked = true;
            walls.Unchecked += (_, _) => background.IsChecked = false;
        }

        if (pack.Programs.Count > 0)
            Note($"Never run: {Plural(pack.Programs.Count, "program or script")} in it ({List(pack.Programs.Select(Path.GetFileName).OfType<string>(), 4)}). Theme Exchange does everything they would do itself and leaves them in the download.");
    }

    static string Pointer(string role) => role switch
    {
        "Arrow" => "normal", "Help" => "help", "AppStarting" => "working in background", "Wait" => "busy", "Crosshair" => "precision",
        "IBeam" => "text", "NWPen" => "handwriting", "No" => "unavailable", "SizeNS" => "vertical resize", "SizeWE" => "horizontal resize",
        "SizeNWSE" => "diagonal resize", "SizeNESW" => "diagonal resize 2", "SizeAll" => "move", "UpArrow" => "alternate", "Hand" => "link",
        "Pin" => "location", _ => "person",
    };

    static string Plural(int n, string what) => $"{n:N0} {what}{(n == 1 ? "" : "s")}";

    static string List(IEnumerable<string> items, int max)
    {
        var all = items.ToList();
        return string.Join(", ", all.Take(max)) + (all.Count > max ? $" and {all.Count - max} more" : "");
    }

    CheckBox Row(string title, string detail, bool isChecked, bool indent = false, UIElement? extra = null)
    {
        var box = new CheckBox { IsChecked = isChecked, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 12, 0), MinWidth = 0 };
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontWeight = indent ? FontWeights.Normal : FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        if (extra is not null) text.Children.Add(extra);
        var row = new DockPanel();
        DockPanel.SetDock(box, Dock.Left);
        row.Children.Add(box);
        row.Children.Add(text);
        Rows.Children.Add(new Border
        {
            Style = indent ? null : (Style)FindResource("Panel"), Padding = indent ? new Thickness(36, 4, 16, 8) : new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, indent ? -6 : 0, 0, 8), Child = row,
        });
        return box;
    }

    void Note(string text) => Rows.Children.Add(new DockPanel
    {
        Margin = new Thickness(4, 0, 0, 10),
        Children =
        {
            new TextBlock { Text = "\uE946", Style = (Style)FindResource("Icon"), FontSize = 13, Margin = new Thickness(0, 1, 10, 0), Foreground = (Brush)FindResource("Muted") },
            new TextBlock { Text = text, FontSize = 12, Foreground = (Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap },
        },
    });

    static bool On(CheckBox? b) => b?.IsChecked == true;

    void Go_Click(object sender, RoutedEventArgs e)
    {
        Choice = new ReviewChoice(
            Themes: On(themes),
            ApplyTheme: On(themes) && On(apply) ? applyBox?.SelectedItem as string : null,
            RestorePoint: On(themes) && On(restore),
            ToolParts: On(tools),
            KeepIcons: iconRows.Where(r => On(r.Keep)).Select(r => r.Set).ToList(),
            DesktopFrom: iconRows.FirstOrDefault(r => On(r.Desktop)).Set,
            Cursors: cursorRows.FirstOrDefault(r => On(r.Use)).Set,
            KeepWallpapers: On(walls),
            Background: On(walls) && On(background) && backgroundBox?.SelectedIndex is >= 0 and var i ? pack.Wallpapers[i] : null);
        var nothing = !Choice.Themes && !Choice.ToolParts && !Choice.NeedsFiles;
        if (nothing) { FootText.Text = "Nothing is ticked."; return; }
        DialogResult = true;
    }
}
