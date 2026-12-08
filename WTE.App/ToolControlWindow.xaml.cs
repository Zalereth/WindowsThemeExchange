using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WTE.Core;

namespace WTE.App;

/// <summary>
/// One tool, controlled from the app: start or stop it, start it with Windows, and its own parts (Windhawk's mods,
/// StartAllBack's style and Start button, Rainmeter's skins). Each tool on its own, without opening its window.
/// </summary>
public partial class ToolControlWindow : Window
{
    readonly Companion tool;
    readonly ToolKind kind;
    // Changes waiting for Apply: Windhawk mods (one permission prompt for all) and StartAllBack's look (one taskbar restart).
    readonly Dictionary<string, bool> modSwitches = [];
    List<InstalledMod> mods = [];
    string? sabStyle, sabOrb;
    int sabBar;
    bool sabChanged, busy;

    public ToolControlWindow(ToolCard card)
    {
        InitializeComponent();
        tool = card.Tool;
        kind = ToolControl.KindOf(tool);
        Title = $"Control {tool.Name}";
        Heading.Text = tool.Name;
        Intro.Text = tool.What;
        Glyph.Text = card.Glyph;
        IconImage.Source = card.Icon;
        Glyph.Visibility = card.Icon is null ? Visibility.Visible : Visibility.Collapsed;
        Refresh();
    }

    void Refresh()
    {
        Sections.Children.Clear();
        if (!CompanionInstaller.IsInstalled(tool))
        {
            Section("Not installed", $"Install {tool.Name} from its card on the Toolkit page first.");
            return;
        }
        switch (kind)
        {
            case ToolKind.Background: RunningSection(); StartupSection(); break;
            case ToolKind.InExplorer: Section("On while installed", $"{tool.Name} works inside Explorer, so it is on whenever it is installed. Remove it from the Toolkit to turn it off."); break;
            case ToolKind.InWindows: Section("On while installed", $"{tool.Name} starts with Windows by its own task and draws inside Windows' window manager. " +
                "Its effects follow its settings, which a theme can set. Remove it from the Toolkit to turn it off; Windows' own title bars come back at once."); break;
            case ToolKind.Settings: Section("Nothing to keep running", $"{tool.Name} changes Windows settings and closes; it does not run in the background."); break;
            case ToolKind.Mods: ModsSection(); break;
        }
        if (tool.Id == "startallback") SabSection();
        if (tool.Id == "rainmeter") SkinsSection();
        OwnWindowSection();
        ShowApply();
    }

    // ---- Building blocks ----

    Border Panel(UIElement content)
    {
        var b = new Border { Style = (Style)FindResource("Panel"), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 10), Child = content };
        Sections.Children.Add(b);
        return b;
    }

    static StackPanel Text(string title, string? detail)
    {
        var s = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        s.Children.Add(new TextBlock { Text = title, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        if (!string.IsNullOrEmpty(detail))
            s.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = (Brush)Application.Current.FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        return s;
    }

    void Section(string title, string detail) => Panel(Text(title, detail));

    /// <summary>A row: words on the left, a control on the right.</summary>
    void Row(string title, string? detail, FrameworkElement control)
    {
        var d = new DockPanel();
        control.Margin = new Thickness(12, 0, 0, 0);
        control.VerticalAlignment = VerticalAlignment.Center;
        DockPanel.SetDock(control, Dock.Right);
        d.Children.Add(control);
        d.Children.Add(Text(title, detail));
        Panel(d);
    }

    static TextBlock Heading2(string text) => new() { Text = text, FontSize = 16, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 10, 0, 8) };

    Button Button(string text, Func<Task> act, bool primary = false)
    {
        var b = new Button { Content = text, MinWidth = 90 };
        if (primary) b.Style = (Style)FindResource("Primary");
        b.Click += async (_, _) =>
        {
            if (busy) return;
            await Work(act);
        };
        return b;
    }

    async Task Work(Func<Task> act)
    {
        busy = true;
        Busy.Visibility = Visibility.Visible;
        IsEnabled = false;
        try { await act(); }
        catch (Exception ex) { Say(ex.Message, true); }
        finally
        {
            busy = false;
            Busy.Visibility = Visibility.Collapsed;
            IsEnabled = true;
        }
    }

    void Say(string? text, bool bad = false)
    {
        StatusText.Text = text ?? "";
        StatusText.Foreground = bad ? (Brush)FindResource("Bad") : (Brush)FindResource("Muted");
    }

    // ---- Sections ----

    void RunningSection()
    {
        var running = ToolControl.IsRunning(tool);
        Row(running ? "Running" : "Not running",
            running ? $"{tool.Name} is on now." : $"{tool.Name} is off. Its parts of your theme show when it runs.",
            running
                ? Button("Stop", async () => { var e = await ToolControl.StopAsync(tool); Say(e ?? $"{tool.Name} stopped.", e is not null); Refresh(); })
                : Button("Start", async () =>
                {
                    var e = ToolControl.Start(tool);
                    for (int i = 0; e is null && i < 12 && !ToolControl.IsRunning(tool); i++) await Task.Delay(250);
                    Say(e ?? $"{tool.Name} started.", e is not null);
                    Refresh();
                }, primary: true));
    }

    void StartupSection()
    {
        if (ToolControl.Startup(tool) is not { } s) return;
        var box = new CheckBox { IsChecked = s.On, IsEnabled = s.CanChange, Content = "On", MinWidth = 0 };
        box.Click += (_, _) =>
        {
            var e = ToolControl.SetStartup(tool, box.IsChecked == true);
            Say(e ?? (box.IsChecked == true ? $"{tool.Name} starts with Windows." : $"{tool.Name} no longer starts with Windows."), e is not null);
            if (e is not null) box.IsChecked = !box.IsChecked;
        };
        Row("Start with Windows", s.CanChange
            ? "The same switch as Windows' Startup apps."
            : $"{tool.Name} set this for every user of this PC, so only {tool.Name} itself changes it.", box);
    }

    void ModsSection()
    {
        if (Windhawk.IsPortable) { Section("Portable Windhawk", "This copy of Windhawk keeps its mods in its own files. Turn them on or off in Windhawk."); return; }
        mods = ToolControl.WindhawkMods();
        Sections.Children.Add(Heading2("Mods"));
        if (mods.Count == 0) { Section("No mods yet", "Mods are added when a theme that uses them is set up."); return; }
        var on = mods.Count(m => Switched(m));
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(0, 0, 0, 10) };
        bar.Children.Add(new TextBlock { Text = $"{on} of {mods.Count} on", Foreground = (Brush)FindResource("Muted"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 12, 0) });
        var allOff = new Button { Content = "Turn all off", Margin = new Thickness(0, 0, 8, 0) };
        allOff.Click += (_, _) => { foreach (var m in mods) Switch(m, false); Refresh(); };
        var allOn = new Button { Content = "Turn all on" };
        allOn.Click += (_, _) => { foreach (var m in mods) Switch(m, true); Refresh(); };
        bar.Children.Add(allOff);
        bar.Children.Add(allOn);
        Sections.Children.Add(bar);
        foreach (var m in mods)
        {
            var box = new CheckBox { IsChecked = Switched(m), Content = "On", MinWidth = 0 };
            box.Click += (_, _) => { Switch(m, box.IsChecked == true); ShowApply(); };
            var changed = modSwitches.ContainsKey(m.Id) ? "  ·  changes when you apply" : "";
            Row(m.Name, $"{m.Id}{(m.Version is { } v ? $" {v}" : "")}{changed}", box);
        }
    }

    bool Switched(InstalledMod m) => modSwitches.TryGetValue(m.Id, out var on) ? on : m.Enabled;

    void Switch(InstalledMod m, bool on)
    {
        if (on == m.Enabled) modSwitches.Remove(m.Id);
        else modSwitches[m.Id] = on;
    }

    void SabSection()
    {
        Sections.Children.Add(Heading2("Taskbar and Start menu look"));
        var styles = ToolControl.SabStyles();
        var orbs = ToolControl.SabOrbs();
        if (!sabChanged)
        {
            sabStyle = ToolControl.SabValue("TaskbarStyle");
            sabOrb = ToolControl.SabValue("OrbBitmap");
        }
        const string Own = "StartAllBack's own";
        var styleBox = new ComboBox { MinWidth = 220 };
        styleBox.Items.Add(Own);
        foreach (var s in styles) styleBox.Items.Add(Path.GetFileNameWithoutExtension(s));
        styleBox.SelectedItem = sabStyle is null ? Own : Path.GetFileNameWithoutExtension(sabStyle);
        if (styleBox.SelectedIndex < 0) { styleBox.Items.Add(Path.GetFileNameWithoutExtension(sabStyle!)); styleBox.SelectedIndex = styleBox.Items.Count - 1; }
        styleBox.SelectionChanged += (_, _) =>
        {
            sabStyle = styleBox.SelectedIndex <= 0 ? null : styleBox.SelectedItem + ".msstyles";
            sabChanged = true;
            ShowApply();
        };
        Row("Style", styles.Count == 0 ? "No theme styles in StartAllBack's folder yet: they are added when a theme with one is set up." : "For the taskbar and the Start menu.", styleBox);

        var orbBox = new ComboBox { MinWidth = 220 };
        orbBox.Items.Add(Own);
        foreach (var o in orbs) orbBox.Items.Add(Path.GetFileName(o));
        orbBox.SelectedItem = sabOrb is null ? Own : Path.GetFileName(sabOrb);
        if (orbBox.SelectedIndex < 0) { orbBox.Items.Add(Path.GetFileName(sabOrb!)); orbBox.SelectedIndex = orbBox.Items.Count - 1; }
        orbBox.SelectionChanged += (_, _) =>
        {
            sabOrb = orbBox.SelectedIndex <= 0 ? null : orbs.FirstOrDefault(o => Path.GetFileName(o) == (string)orbBox.SelectedItem) ?? sabOrb;
            sabChanged = true;
            ShowApply();
        };
        Row("Start button", "The picture on the Start button.", orbBox);

        if (!sabChanged) sabBar = ToolControl.SabExplorerBar();
        var barBox = new ComboBox { MinWidth = 220, ItemsSource = ToolControl.ExplorerBars, SelectedIndex = sabBar };
        barBox.SelectionChanged += (_, _) => { sabBar = barBox.SelectedIndex; sabChanged = true; ShowApply(); };
        Row("File Explorer bar", "The bar at the top of File Explorer windows. Windows 11's follows the dark theme; Windows 7's stays white unless the theme styles it.", barBox);
    }

    void SkinsSection()
    {
        Sections.Children.Add(Heading2("Skins"));
        var skins = ToolControl.RainmeterSkins();
        if (skins.Count == 0) { Section("No skins yet", "Skins are added when a theme that comes with one is set up."); return; }
        foreach (var s in skins)
        {
            var box = new CheckBox { IsChecked = s.Active, Content = "Shown", MinWidth = 0 };
            box.Click += async (_, _) =>
            {
                var on = box.IsChecked == true;
                await Work(async () =>
                {
                    var e = await ToolControl.SetSkinAsync(s.Config, on);
                    Say(e ?? $"{s.Config} {(on ? "shown" : "hidden")}.", e is not null);
                    if (e is not null) box.IsChecked = !on;
                });
            };
            Row(s.Config, null, box);
        }
    }

    void OwnWindowSection()
    {
        if (Toolkit.ProgramOf(tool) is not { } exe || kind == ToolKind.InExplorer && tool.Id != "startallback") return;
        var exeToOpen = tool.Id == "startallback" && StartAllBack.Folder is { } f ? Path.Combine(f, "StartAllBackCfg.exe") : exe;
        var b = new Button { Content = "Open" };
        b.Click += (_, _) =>
        {
            try { Process.Start(new ProcessStartInfo(exeToOpen) { UseShellExecute = true, WorkingDirectory = Path.GetDirectoryName(exeToOpen) })?.Dispose(); }
            catch (Exception ex) { Say(ex.Message, true); }
        };
        Sections.Children.Add(Heading2("More"));
        Row($"{tool.Name}'s own settings", "Everything else, in its own window.", b);
    }

    void ShowApply()
    {
        var pending = modSwitches.Count > 0 || sabChanged;
        ApplyButton.Visibility = pending ? Visibility.Visible : Visibility.Collapsed;
        ApplyButton.Content = modSwitches.Count > 0 ? $"Apply {modSwitches.Count} change{(modSwitches.Count == 1 ? "" : "s")}" : "Apply";
        if (pending) Say(modSwitches.Count > 0 ? "Windows asks for permission once, then Windhawk restarts in its tray." : "The taskbar restarts to show the new look; open File Explorer windows close.");
    }

    async void Apply_Click(object sender, RoutedEventArgs e) => await Work(async () =>
    {
        if (modSwitches.Count > 0)
        {
            var file = Path.Combine(Path.GetTempPath(), $"wte-mods-{Guid.NewGuid():N}.json");
            ToolControl.SaveModSwitches(file, modSwitches);
            Say("Turning mods on and off… Windows asks for permission.");
            var code = await ThemeActions.RunElevatedAsync($"--windhawk-mods \"{file}\"");
            var error = code is null ? "Cancelled: Windows' permission is needed to change Windhawk's mods."
                : File.Exists(file + ".error.txt") ? File.ReadAllText(file + ".error.txt") : null;
            try { File.Delete(file); File.Delete(file + ".error.txt"); } catch (Exception) { }
            if (code is not null) modSwitches.Clear();
            Say(error ?? "Done: Windhawk loaded the mods as set.", error is not null);
        }
        if (sabChanged)
        {
            ToolControl.SetSab(sabStyle, sabOrb);
            ToolControl.SetSabExplorerBar(sabBar);
            Say("Restarting the taskbar…");
            await Shell.RestartExplorerAsync();
            sabChanged = false;
            Say("Done: StartAllBack shows the new look.");
        }
        Refresh();
    });

    void Close_Click(object sender, RoutedEventArgs e) => Close();
}
