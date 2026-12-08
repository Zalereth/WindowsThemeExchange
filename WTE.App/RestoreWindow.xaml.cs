using System.IO;
using System.Windows;
using System.Windows.Controls;
using WTE.Core;

namespace WTE.App;

/// <summary>
/// "Restore Windows default": undoes what Theme Exchange added, from its install record. The look always comes back; the
/// rest (tool settings, fonts, skins, apps, SecureUxTheme) is listed with what exactly it is, and picked by the user.
/// Also the first step of uninstalling the app.
/// </summary>
public partial class RestoreWindow : Window
{
    readonly InstallRecord record = InstallRecord.Current;
    readonly bool uninstalling;
    CheckBox? look, before, files, fonts, skins, apps, patcher, sfc, kitParts, saved;
    bool running;
    readonly List<(Companion Tool, CheckBox Box)> appBoxes = [];

    /// <summary>True after a restore that needs a restart (SecureUxTheme was removed).</summary>
    public bool NeedsRestart { get; private set; }
    /// <summary>One line on what was done, for the status bar.</summary>
    public string Summary { get; private set; } = "";
    /// <summary>True when the user went ahead (uninstalling: remove the app next).</summary>
    public bool Done { get; private set; }

    public RestoreWindow(bool uninstalling = false)
    {
        InitializeComponent();
        this.uninstalling = uninstalling;
        if (uninstalling)
        {
            Title = Heading.Text = "Uninstall Theme Exchange";
            // Started from Settings › Apps, with no main window: it stands on its own.
            ShowInTaskbar = true;
            WindowStartupLocation = WindowStartupLocation.CenterScreen;
            Icon = new System.Windows.Media.Imaging.BitmapImage(new Uri("pack://application:,,,/Assets/app.ico"));
            Intro.Text = "Pick what to take away with it. Windows' own look comes back first; everything below was added by Theme Exchange.";
            RestoreText.Text = "Uninstall";
        }
        Build();
        Closing += (_, e) => e.Cancel = running;
    }

    void Build()
    {
        var safe = Patcher.SafeTheme();
        look = Row("Windows' own look", $"Applies {Path.GetFileNameWithoutExtension(safe)}, the theme Windows comes with.", true, enabled: !uninstalling);
        if (record.ThemeBefore is { } b && File.Exists(b) && !b.Equals(safe, StringComparison.OrdinalIgnoreCase))
        {
            before = Row("…or the theme you had before", $"{Path.GetFileNameWithoutExtension(b)}, from before Theme Exchange applied its first theme.", false);
            before.Checked += (_, _) => look!.IsChecked = false;
            look.Checked += (_, _) => before.IsChecked = false;
        }
        if (record.Files.Count > 0)
            files = Row("Tool settings it changed", string.Join(", ", record.Files.Select(f => Path.GetFileName(Path.GetDirectoryName(f.Path)))) + ": back to how they were.", true);
        if (record.RegValues.Count > 0 || record.Mods.Count > 0 || record.ProtectedFiles.Count > 0)
        {
            var what = new List<string>();
            if (record.RegValues.Any(v => v.Key.EndsWith("StartIsBack", StringComparison.OrdinalIgnoreCase))) what.Add("StartAllBack's taskbar style");
            if (record.Mods.Count > 0) what.Add($"{record.Mods.Count} Windhawk mod{(record.Mods.Count == 1 ? "" : "s")} back to how they were");
            if (record.RegValues.Any(v => v.Name == "xoblite")) what.Add("xoblite no longer starting with Windows");
            if (record.ProtectedFiles.Count > 0) what.Add("the styles and icon themes it copied");
            if (record.RegValues.Any(v => v.Key.Contains(@"\CLSID\", StringComparison.OrdinalIgnoreCase))) what.Add("your desktop icons");
            if (record.RegValues.Any(v => v.Key.EndsWith(@"Control Panel\Cursors", StringComparison.OrdinalIgnoreCase))) what.Add("your mouse pointers");
            if (record.RegValues.Any(v => v.Name == "Wallpaper")) what.Add("your desktop background");
            kitParts = Row("What theme packs changed", string.Join(", ", what) + ": back to how they were." +
                (record.Mods.Count > 0 || record.ProtectedFiles.Count > 0 ? " Windows asks for permission." : ""), true);
        }
        if (record.Fonts.Count > 0)
            fonts = Row($"{record.Fonts.Count} font file{(record.Fonts.Count == 1 ? "" : "s")} it installed",
                string.Join(", ", record.Fonts.Select(f => f.Value.Replace(" (TrueType)", "").Replace(" (OpenType)", "")).Take(6)) + (record.Fonts.Count > 6 ? "…" : ""), true);
        if (record.Folders.Count > 0)
            saved = Row("Icons, pointers and wallpapers it saved", string.Join(", ", record.Folders.Select(Path.GetFileName).Take(6)) +
                (record.Folders.Count > 6 ? "…" : "") + ": the copies Theme Exchange kept for you.", true);
        if (record.Skins.Count > 0)
            skins = Row("Rainmeter skins from theme packs", string.Join(", ", record.Skins.Select(Path.GetFileName)), true);

        var tools = record.Tools.Select(Companions.ById).OfType<Companion>().Where(CompanionInstaller.IsInstalled).ToList();
        if (tools.Count > 0)
        {
            apps = Row("Apps it installed for your themes", "Only the ones Theme Exchange installed; apps you had before stay.", uninstalling);
            foreach (var t in tools)
            {
                var box = Row(t.Name, t.What + ".", uninstalling, indent: true);
                appBoxes.Add((t, box));
            }
            apps.Checked += (_, _) => appBoxes.ForEach(a => a.Box.IsChecked = true);
            apps.Unchecked += (_, _) => appBoxes.ForEach(a => a.Box.IsChecked = false);
        }
        if (App.Patcher.Kind != PatcherKind.None)
            patcher = Row("SecureUxTheme",
                (record.Patcher ? "Theme Exchange set it up. " : "It was on this PC before Theme Exchange. ") +
                "Without it, artists' themes can't load. Windows needs a restart to finish removing it.", false);
        // Uninstalling always ends with a check that Windows' own files are intact.
        sfc = Row("Check Windows' system files",
            "Runs Windows' System File Checker (sfc /scannow) to confirm no Windows file is damaged, and repairs any that are. " +
            "Takes 10 to 20 minutes; Windows asks for permission. You can keep using your PC meanwhile.", uninstalling, enabled: !uninstalling);
        if (record.IsEmpty && tools.Count == 0 && !uninstalling)
            Rows.Children.Add(new TextBlock
            {
                Text = "Nothing else to undo: Theme Exchange has not installed any apps, fonts or settings on this PC.",
                Foreground = (System.Windows.Media.Brush)FindResource("Muted"), Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap,
            });
    }

    CheckBox Row(string title, string detail, bool isChecked, bool indent = false, bool enabled = true)
    {
        var box = new CheckBox { IsChecked = isChecked, IsEnabled = enabled, VerticalAlignment = VerticalAlignment.Top, Margin = new Thickness(0, 2, 12, 0), MinWidth = 0 };
        var text = new StackPanel();
        text.Children.Add(new TextBlock { Text = title, FontWeight = indent ? FontWeights.Normal : FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap });
        text.Children.Add(new TextBlock { Text = detail, FontSize = 12, Foreground = (System.Windows.Media.Brush)FindResource("Muted"), TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 0) });
        var row = new DockPanel();
        DockPanel.SetDock(box, Dock.Left);
        row.Children.Add(box);
        row.Children.Add(text);
        Rows.Children.Add(new Border
        {
            Style = indent ? null : (Style)FindResource("Panel"), Padding = indent ? new Thickness(36, 4, 16, 4) : new Thickness(16, 12, 16, 12),
            Margin = new Thickness(0, 0, 0, indent ? 2 : 8), Child = row,
        });
        return box;
    }

    static bool On(CheckBox? b) => b?.IsChecked == true;

    async void Restore_Click(object sender, RoutedEventArgs e)
    {
        RestoreButton.IsEnabled = CancelButton.IsEnabled = false;
        foreach (var box in Rows.Children.OfType<Border>().Select(b => b.Child).OfType<DockPanel>().SelectMany(d => d.Children.OfType<CheckBox>()))
            box.IsEnabled = false;
        Busy.Visibility = Visibility.Visible;
        running = true;
        var done = new List<string>();
        var problems = new List<string>();
        void Say(string s) => StatusText.Text = s;

        // The look first: nothing may still use a style or font that goes next.
        var theme = On(before) ? record.ThemeBefore! : On(look) || uninstalling ? Patcher.SafeTheme() : null;
        if (theme is not null)
        {
            Say("Applying Windows' look…");
            try { await Task.Run(() => ThemeApplier.Apply(theme)); done.Add("Windows' look is back"); ThemeActions.NotifyApplied(); }
            catch (Exception ex) { problems.Add($"The theme could not be applied: {ex.Message}"); }
        }
        if (On(kitParts))
        {
            Say("Putting StartAllBack and Windhawk back… Windows asks for permission.");
            var sab = record.RegValues.Any(v => v.Key.EndsWith("StartIsBack", StringComparison.OrdinalIgnoreCase));
            Restorer.RestoreRegValues(record);
            if (Restorer.KitUndo(record) is { } undo)
            {
                var file = Path.Combine(Path.GetTempPath(), $"wte-undo-{Guid.NewGuid():N}.json");
                undo.Save(file);
                var code = await ThemeActions.RunElevatedAsync($"--restore-kit \"{file}\"");
                if (code is null) problems.Add("Windhawk mods and copied styles: Windows' permission was declined");
                else
                {
                    var result = File.Exists(file) ? KitUndo.Load(file) : undo;
                    problems.AddRange(result.Problems);
                    Restorer.KitUndone(record);
                    done.Add("Windhawk mods and copied styles put back");
                }
                try { File.Delete(file); } catch (Exception) { }
            }
            if (sab) { await Shell.RestartExplorerAsync(); done.Add("StartAllBack's style put back"); }
            App.Settings.ActiveKit = null; App.Settings.Save();
        }
        if (On(files)) { Say("Restoring tool settings…"); done.Add($"{await Task.Run(() => Restorer.RestoreFiles(record))} settings file(s) restored"); }
        if (On(fonts)) { Say("Removing fonts…"); done.Add($"{await Task.Run(() => Restorer.RemoveFonts(record))} font file(s) removed"); }
        if (On(saved)) { Say("Removing saved icons and wallpapers…"); done.Add($"{await Task.Run(() => Restorer.RemoveFolders(record))} saved folder(s) removed"); }
        if (On(skins)) { Say("Removing skins…"); done.Add($"{await Task.Run(() => Restorer.RemoveSkins(record))} skin(s) removed"); }
        foreach (var (tool, box) in appBoxes.Where(a => On(a.Box)))
        {
            Say($"Removing {tool.Name}… Windows may ask for permission.");
            var error = await Toolkit.RemoveAsync(tool);
            if (error is null) { record.Tools.Remove(tool.Id); record.Save(); done.Add($"{tool.Name} removed"); }
            else problems.Add($"{tool.Name}: {error}");
        }
        if (On(patcher))
        {
            Say("Removing SecureUxTheme… Windows asks for permission.");
            var error = await Toolkit.RemoveAsync(Companions.SecureUxTheme);
            if (error is null)
            {
                record.Patcher = false; record.Save();
                App.Settings.PatcherSetupAt = null; App.Settings.PendingTheme = null; App.Settings.Save();
                NeedsRestart = true;
                done.Add("SecureUxTheme removed (restart to finish)");
            }
            else problems.Add($"SecureUxTheme: {error}");
        }

        if (On(sfc))
        {
            var (ok, line) = await CheckSystemFiles(Say);
            (ok ? done : problems).Add(line);
        }

        running = false;
        Busy.Visibility = Visibility.Collapsed;
        Done = true;
        Summary = string.Join(". ", done.Concat(problems)) + ".";
        StatusText.Text = Summary + (uninstalling ? " Theme Exchange removes itself when you close this window." : "");
        CancelButton.Content = uninstalling ? "Finish" : "Close";
        CancelButton.IsEnabled = true;
        RestoreButton.Visibility = Visibility.Collapsed;
    }

    /// <summary>Runs sfc /scannow from an elevated, hidden copy of the app, showing its progress here.</summary>
    async Task<(bool Ok, string Line)> CheckSystemFiles(Action<string> say)
    {
        say("Checking Windows' system files… Windows asks for permission.");
        var progress = Path.Combine(Path.GetTempPath(), $"wte-sfc-{Guid.NewGuid():N}.txt");
        var run = ThemeActions.RunElevatedAsync($"--sfc \"{progress}\"");
        Busy.IsIndeterminate = false;
        while (!run.IsCompleted)
        {
            await Task.WhenAny(run, Task.Delay(1000));
            var (pc, text) = SystemCheck.ReadProgress(progress);
            if (text.Length > 0 && pc < 100) { Busy.Value = pc; say(text + " This takes a while; you can keep using your PC."); }
        }
        Busy.IsIndeterminate = true;
        var code = await run;
        try { File.Delete(progress); } catch (Exception) { }
        if (code is null) return (false, "The system file check was skipped (Windows' permission was declined)");
        var outcome = Enum.IsDefined(typeof(SfcOutcome), code.Value) ? (SfcOutcome)code.Value : SfcOutcome.Failed;
        return (outcome is SfcOutcome.Clean or SfcOutcome.Repaired, SystemCheck.Describe(outcome));
    }

    void Cancel_Click(object sender, RoutedEventArgs e) => Close();
}
