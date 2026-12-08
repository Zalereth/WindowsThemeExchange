using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using Microsoft.Win32;
using WTE.Core;

namespace WTE.App;

public partial class MainWindow : Window
{
    List<FamilyCard> all = [];
    List<ThemeFile> scanned = [];

    public MainWindow()
    {
        InitializeComponent();
        SetUpPolish();
        LookPage.OpenToolkit += () => NavToolkit.IsChecked = true;
        SettingsPage.RestoreRequested += () => Default_Click(this, new RoutedEventArgs());
        SettingsPage.OpenActivity += () => NavActivity.IsChecked = true;
        ActivityPage.Said += text => Status.Text = text;
        CreatePage.Saved += path => { _ = Load(); Status.Text = $"Saved {Path.GetFileName(path)}."; };
        CreatePage.OpenPatcher += () => NavPatcher.IsChecked = true;
        PatcherPage.Changed += () => { ShowSystem(); _ = Load(); };
        GuidePage.Go += Go;

        ThemeActions.Working += text => Dispatcher.Invoke(() =>
        {
            WorkingBar.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
            WorkingText.Text = text ?? "";
        });
        ThemeActions.PatcherChanged += () => Dispatcher.Invoke(() => { ShowSystem(); _ = Load(); });
        ThemeActions.Applied += () => Dispatcher.Invoke(MarkApplied);
        // Every web link opens in the app's own browser, on the Discover page.
        ThemeActions.BrowseRequested += url => Dispatcher.Invoke(() =>
        {
            NavDiscover.IsChecked = true;
            DiscoverPage.Open(url);
        });
        DiscoverPage.BrowserView.Downloaded += (path, credit) => Import(path, credit, fromBrowser: true);
        DiscoverPage.BrowserView.OpenLibrary += () => NavLibrary.IsChecked = true;
        DiscoverPage.GetPack += (path, credit) => Import(path, credit, fromBrowser: true);
        DiscoverPage.UsePicture += (file, source) =>
        {
            NavCreate.IsChecked = true;
            CreatePage.AddPicture(file, source);
        };
        DiscoverPage.BrowserView.UsePicture += (file, source) =>
        {
            NavCreate.IsChecked = true;
            CreatePage.AddPicture(file, source);
        };

        ToolkitPage.UpdatesFound += n =>
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(new TextBlock { Text = "Toolkit", VerticalAlignment = VerticalAlignment.Center });
            if (n > 0)
                row.Children.Add(new Border
                {
                    Background = (System.Windows.Media.Brush)FindResource("Accent"), CornerRadius = new CornerRadius(8), Padding = new Thickness(6, 0, 6, 1),
                    Margin = new Thickness(10, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center, ToolTip = $"{n} update{(n == 1 ? "" : "s")} ready",
                    Child = new TextBlock { Text = n.ToString(), FontSize = 11, Foreground = System.Windows.Media.Brushes.Black },
                });
            NavToolkit.Content = row;
        };

        ShowSystem();
        Loaded += async (_, _) =>
        {
            await Load();
            await FindInstructions();
            if (App.Settings.ScanDownloadsAtStart)
            {
                var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
                await FindKits(downloads);
                try { await RefreshKits(downloads); } catch (Exception) { }
            }
            // Quietly, for the badge on Toolkit: tools with updates.
            ToolkitPage.Show(all);
            // A theme queued while SecureUxTheme was being set up, if Windows did not apply it at sign-in.
            if (await ThemeActions.ApplyPendingAsync() is { } msg) Status.Text = msg;
            // Day and night: the task points at this copy of the app (it may have moved since), and catches up now.
            if (App.Settings.DayNightOn && Environment.ProcessPath is { } exe)
            {
                await Task.Run(() => DayNight.Schedule(App.Settings, exe));
                if (await DayNight.SwitchNowAsync(App.Settings) is { } switched) Status.Text = switched;
            }
            await AutoUpdateAsync();
        };
    }

    /// <summary>Once a day, a little after start: the tools and Windhawk mods updated in the background.</summary>
    async Task AutoUpdateAsync()
    {
        if (!App.Settings.AutoUpdateDue(DateTime.UtcNow)) return;
        await Task.Delay(TimeSpan.FromSeconds(20)); // after the start-up checks, so the app is usable first
        App.Settings.LastAutoUpdate = DateTime.UtcNow;
        App.Settings.Save();
        try
        {
            if (await ToolkitPage.AutoUpdateAsync(s => Status.Text = s) is { } said) Status.Text = said;
            else if (Status.Text.StartsWith("Updating")) Status.Text = "Every app and mod is up to date.";
        }
        catch (Exception ex) { Status.Text = $"Could not check for updates: {ex.Message}"; }
    }

    /// <summary>
    /// Themes installed before their instructions were kept: their README is usually still beside the extracted pack in
    /// Downloads. Read once per start, on this PC only.
    /// </summary>
    async Task FindInstructions()
    {
        var downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
        var missing = all.Where(c => c.Source == ThemeSource.Aftermarket && c.Family.Variants[0].StyleFamily is not null && ReadmeStore.Text(c.Key) is null)
            .Select(c => (c.Key, Folder: c.Family.Variants[0].StyleFamily!)).ToList();
        if (missing.Count == 0) return;
        await Task.Run(() =>
        {
            foreach (var (key, folder) in missing)
                if (ReadmeStore.FindFor(folder, [downloads]) is { } text) ReadmeStore.Save(key, text);
        });
        foreach (var c in all) c.ForgetInstructions();
    }

    /// <summary>
    /// Themes installed before their pack's tool parts were kept: the extracted pack is usually still in Downloads.
    /// Each style folder's pack is looked for once.
    /// </summary>
    async Task FindKits(string downloads)
    {
        var missing = all.Where(c => c.Source == ThemeSource.Aftermarket && c.Family.Variants[0].StyleFamily is not null && !KitStore.Has(c.Key))
            .Select(c => (c.Key, Folder: c.Family.Variants[0].StyleFamily!)).ToList();
        if (missing.Count == 0) return;
        await Task.Run(() =>
        {
            foreach (var group in missing.GroupBy(m => m.Folder, StringComparer.OrdinalIgnoreCase))
                if (KitStore.FindPackFor(group.Key, [downloads]) is { } pack)
                    try { KitStore.Save(group.Select(g => g.Key).ToList(), pack); } catch (Exception) { }
        });
        foreach (var c in all) c.ForgetInstructions();
    }

    /// <summary>
    /// Kits and instructions kept before the app knew every part of a pack: brought up to date from the pack, while it is
    /// still on this PC. Says so when something new was found, so the theme can be set up again.
    /// </summary>
    async Task RefreshKits(string downloads)
    {
        var folders = all.Where(c => c.Source == ThemeSource.Aftermarket && c.Family.Variants[0].StyleFamily is not null)
            .DistinctBy(c => c.Key).ToDictionary(c => c.Key, c => c.Family.Variants[0].StyleFamily!);
        var keys = all.Select(c => c.Key).Distinct().ToList();
        var (changed, readmes) = await Task.Run(() =>
        {
            var kits = KitStore.Refresh(folders, [downloads]);
            var notes = 0;
            foreach (var key in keys)
            {
                // Every help file of the pack, where only its main readme was kept.
                if (KitStore.SourceOf(key) is not { } source || PackInspector.ReadHelp(source) is not { } text) continue;
                var kept = ReadmeStore.Text(key);
                if (kept is null || text.Length > kept.Length && text != kept) { ReadmeStore.Save(key, text); notes++; }
            }
            return (kits, notes);
        });
        if (changed.Count + readmes == 0) return;
        foreach (var c in all) c.ForgetInstructions();
        var names = all.Where(c => changed.Contains(c.Key)).Select(c => c.Name).Distinct().ToList();
        if (names.Count > 0)
            Status.Text = $"Found more of {string.Join(", ", names.Take(4))}{(names.Count > 4 ? $" and {names.Count - 4} more" : "")}'s parts in its pack: open its Toolkit setup to add them.";
    }

    void Toolkit_Click(object sender, MouseButtonEventArgs e) => OpenSetup(sender);
    void Toolkit_Button_Click(object sender, RoutedEventArgs e) => OpenSetup(sender);

    void OpenSetup(object sender)
    {
        if (sender is not FrameworkElement { Tag: FamilyCard { SetupNotes: { } notes } card }) return;
        new SetupWindow(card.Name, notes, kit: card.Kit, themeKey: card.Key, light: card.LooksLight) { Owner = this }.ShowDialog();
        foreach (var c in all) c.ForgetInstructions(); // installed tools change every card that uses them
    }

    void AttachInstructions(FamilyCard card)
    {
        var dlg = new OpenFileDialog { Title = $"Choose the README that came with {card.Name}", Filter = "Text files (*.txt;*.md)|*.txt;*.md" };
        if (dlg.ShowDialog(this) != true) return;
        ReadmeStore.Save(card.Key, File.ReadAllText(dlg.FileName));
        card.ForgetInstructions();
        var notes = ReadmeStore.For(card.Key)!;
        Status.Text = $"Kept {card.Name}'s instructions: {notes.Credits.Count} credits, {notes.Tools.Count} recommended tools, {notes.Fonts.Count} fonts.";
        if (notes.HasSetup || card.Kit is not null)
            new SetupWindow(card.Name, notes, kit: card.Kit, themeKey: card.Key, light: card.LooksLight) { Owner = this }.ShowDialog();
    }

    /// <summary>Switches page, from the Guide's buttons.</summary>
    void Go(string page)
    {
        (page switch
        {
            "Discover" => NavDiscover,
            "Create" => NavCreate,
            "Patcher" => NavPatcher,
            _ => NavLibrary,
        }).IsChecked = true;
    }

    void ShowSystem()
    {
        var s = App.Machine;
        SysRelease.Text = s.IsWindows11 ? $"Windows 11 {s.DisplayVersion ?? s.Release?.Name}" : "Not Windows 11";
        SysBuild.Text = $"Build {s.Build}.{s.Revision}";
        var p = App.Patcher;
        SysPatcher.Text = App.Settings.RestartPending ? "Restart to finish setup" : p.Kind switch
        {
            PatcherKind.SecureUxTheme => $"SecureUxTheme {p.Version}",
            PatcherKind.SecureUxThemeLegacy => "SecureUxTheme (old version)",
            PatcherKind.Other => p.Name,
            _ => "No theme patcher",
        };
        SysDot.Fill = Ui.Brush(App.Settings.RestartPending ? "#60CDFF" : p.Kind switch
        {
            PatcherKind.SecureUxTheme or PatcherKind.Other => "#6CCB5F",
            PatcherKind.SecureUxThemeLegacy => "#FCE100",
            _ => "#FF99A4",
        });
    }

    async Task Load()
    {
        counting = true;
        Status.Text = "Looking for themes…";
        counting = false;
        scanned = await Task.Run(() => ThemeLibrary.Scan().ToList());
        var families = ThemeLibrary.Families(scanned);
        all = families.Select(f => new FamilyCard(f, App.Credits.For(f))).ToList();
        int Count(ThemeSource s) => all.Count(c => c.Source == s);
        FilterAll.Content = $"All  {all.Count}";
        FilterAftermarket.Content = $"By artists  {Count(ThemeSource.Aftermarket)}";
        FilterMine.Content = $"Mine  {Count(ThemeSource.Mine)}";
        FilterWindows.Content = $"Windows  {Count(ThemeSource.Windows)}";
        ShowPatcherBanner(Count(ThemeSource.Aftermarket) > 0);
        MarkApplied();
        ShowCards();
    }

    /// <summary>Shows which theme Windows is using now.</summary>
    void MarkApplied()
    {
        var current = ThemeApplier.CurrentThemePath();
        foreach (var c in all) c.MarkApplied(current);
        ShowHero();
    }

    /// <summary>The theme in use, big, above the cards: on the "All" view without a search.</summary>
    void ShowHero()
    {
        if (Hero is null) return;
        var applied = all.FirstOrDefault(c => c.IsApplied);
        Hero.DataContext = applied;
        Hero.Visibility = applied is not null && FilterAll.IsChecked == true && Search.Text.Trim().Length == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    void ShowCards()
    {
        if (Themes is null) return; // during InitializeComponent
        ThemeSource? source = FilterAftermarket.IsChecked == true ? ThemeSource.Aftermarket
            : FilterMine.IsChecked == true ? ThemeSource.Mine
            : FilterWindows.IsChecked == true ? ThemeSource.Windows
            : null;
        var q = Search.Text.Trim();
        bool Has(string? s) => s?.Contains(q, StringComparison.CurrentCultureIgnoreCase) == true;
        var list = all.Where(c => source is null || c.Source == source)
            .Where(c => q.Length == 0 || Has(c.Name) || Has(c.Credit?.Author) || c.Variants.Any(v => Has(v.Label)))
            .OrderByDescending(c => c.IsApplied)
            .ToList();
        Themes.ItemsSource = list;
        ShowHero();
        Empty.Visibility = list.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        (EmptyTitle.Text, EmptyText.Text) = all.Count == 0 ? ("No themes here yet", "Import a pack (Ctrl+O), or make one on the Create page.")
            : q.Length > 0 ? ($"Nothing matches “{q}”", "Try a shorter word or another filter. Esc clears the search.")
            : ("None of this kind yet", "Import a pack (Ctrl+O), or make one on the Create page.");
        var variants = list.Sum(c => c.Variants.Count);
        counting = true;
        Status.Text = list.Count == all.Count ? $"{list.Count} themes, {variants} variants" : $"Showing {list.Count} of {all.Count} themes";
        counting = false;
    }

    void Search_TextChanged(object sender, TextChangedEventArgs e) => ShowCards();
    void Filter_Checked(object sender, RoutedEventArgs e) => ShowCards();

    void Nav_Checked(object sender, RoutedEventArgs e)
    {
        if (LibraryPage is null || AboutPage is null || ToolkitPage is null || LookPage is null || ActivityPage is null || SettingsPage is null) return;
        ToolkitPage.Visibility = NavToolkit.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavToolkit.IsChecked == true) ToolkitPage.Show(all);
        LookPage.Visibility = NavLook.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavLook.IsChecked == true) LookPage.Show(all);
        LibraryPage.Visibility = NavLibrary.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        DiscoverPage.Visibility = NavDiscover.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        CreatePage.Visibility = NavCreate.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        PatcherPage.Visibility = NavPatcher.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        GuidePage.Visibility = NavGuide.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        AboutPage.Visibility = NavAbout.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ActivityPage.Visibility = NavActivity.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavActivity.IsChecked == true) ActivityPage.Show();
        SettingsPage.Visibility = NavSettings.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        if (NavSettings.IsChecked == true) SettingsPage.Show();
        if (NavAbout.IsChecked == true) AboutPage.Show(all);
        if (NavDiscover.IsChecked == true) DiscoverPage.Enter();
        if (NavCreate.IsChecked == true) CreatePage.Enter();
        if (NavPatcher.IsChecked == true) PatcherPage.Refresh();
        // Patcher has no item of its own: the Windows card stands for it.
        SystemCard.BorderBrush = (System.Windows.Media.Brush)FindResource(NavPatcher.IsChecked == true ? "AccentStroke" : "Stroke");
        if (NavLibrary.IsChecked == true) HideToast();
        if (PageOf(sender) is { } page) EaseIn(page);
    }

    void SystemCard_Click(object sender, RoutedEventArgs e) => NavPatcher.IsChecked = true;

    /// <summary>The release and build on the card: Windows' own About box, to see the same version there.</summary>
    void Winver_Click(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // not the card's click (which opens Patcher)
        try { System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "winver.exe")) { UseShellExecute = true })?.Dispose(); }
        catch (Exception ex) { Status.Text = $"Could not open winver: {ex.Message}"; }
    }

    /// <summary>
    /// The banner above the cards: restart to finish SecureUxTheme's setup, or set it up. When a restart is needed and
    /// an aftermarket theme is chosen, that theme is queued so it applies by itself after the restart.
    /// </summary>
    void ShowPatcherBanner(bool hasAftermarket)
    {
        if (App.Settings.RestartPending)
        {
            var current = ThemeApplier.CurrentThemePath();
            if (App.Settings.PendingTheme is null && current is not null && File.Exists(current))
            {
                try
                {
                    var t = ThemeFile.Load(current);
                    if (t.IsAftermarket) ThemeActions.QueueAfterRestart(t, ThemeApplyFlags.None);
                }
                catch (Exception) { }
            }
            var pending = App.Settings.PendingTheme is { } p ? Path.GetFileNameWithoutExtension(p) : null;
            PatcherWarningText.Text = "SecureUxTheme is installed, but Windows has not restarted since, so aftermarket styles show Windows' plain look for now. " +
                (pending is null ? "Restart to finish." : $"Restart to finish: {pending} applies by itself after you sign in.");
            PatcherWarningButton.Content = "Restart now";
            PatcherWarning.Visibility = Visibility.Visible;
            return;
        }
        PatcherWarningText.Text = "Aftermarket styles need SecureUxTheme. Theme Exchange installs it for you the first time you apply one, or now.";
        PatcherWarningButton.Content = "Set it up now";
        PatcherWarning.Visibility = hasAftermarket && !App.Patcher.CanLoadAftermarket ? Visibility.Visible : Visibility.Collapsed;
    }

    async void SetupNow_Click(object sender, RoutedEventArgs e)
    {
        if (App.Settings.RestartPending)
        {
            if (MessageBox.Show(this, "Restart Windows now? Save your work in other apps first.", "Restart",
                    MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                Status.Text = ThemeActions.Restart();
            return;
        }
        var r = await ThemeActions.SetupAndRecordAsync();
        Status.Text = r.Ok ? "SecureUxTheme is set up. Restart Windows to finish." : r.Message;
        if (r.Ok && ThemeActions.AskRestart(this, "SecureUxTheme is set up and starts working after a restart.") is { } msg) Status.Text = msg;
    }

    async void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FamilyCard card }) return;
        await Apply(card, ThemeApplyFlags.None);
    }

    async Task Apply(FamilyCard card, ThemeApplyFlags keep)
    {
        var msg = await ThemeActions.ApplyAsync(this, card.Theme, keep);
        if (msg is not null) Status.Text = msg;
        if (msg?.StartsWith("Applied") != true) return;
        var leftover = await SwitchFrom(card);
        if (!FinishSetup(card, leftover)) await TurnOffMods(leftover);
    }

    /// <summary>
    /// Switching to another theme: what the previous theme's pack turned on is taken away, so none of the old look stays
    /// (its Rainmeter skins, xoblite, StartAllBack's style when the new theme has none). Returns the pack's Windhawk mods
    /// that are still on: the new theme's setup turns them off in its own permission step, or <see cref="TurnOffMods"/> does.
    /// </summary>
    async Task<List<string>> SwitchFrom(FamilyCard card)
    {
        if (App.Settings.ActiveKit == card.Key) return [];
        var record = InstallRecord.Current;
        var said = new List<string>();
        if (await ThemeSwitch.HidePackSkinsAsync(record) is > 0 and var n) said.Add($"{n} Rainmeter skin{(n == 1 ? "" : "s")} of the previous theme hidden");
        if (card.Kit?.Xoblite is null && await ThemeSwitch.StopXobliteAsync()) said.Add("xoblite's menu stopped");
        if (card.Kit is not { SabStyles.Count: > 0 } && StartAllBack.Folder is not null
            && await Task.Run(() => StartAllBack.ClearPackStyle(KitStore.Folder, record)))
        {
            Status.Text = "Restarting the taskbar: StartAllBack leaves the previous theme's style…";
            await Shell.RestartExplorerAsync();
            said.Add("StartAllBack back to its own look");
        }
        // No pack's parts are fully in place now: switching back to that theme sets them again.
        App.Settings.ActiveKit = null;
        App.Settings.Save();
        if (said.Count > 0) Status.Text = "Previous theme cleared: " + string.Join(", ", said) + ".";
        return await Task.Run(() => ThemeSwitch.ModsOn(record));
    }

    /// <summary>The previous theme's Windhawk mods, turned off (Windows asks for permission once).</summary>
    async Task TurnOffMods(IReadOnlyList<string> mods)
    {
        if (mods.Count == 0) return;
        Status.Text = $"Turning off the previous theme's {mods.Count} Windhawk mod{(mods.Count == 1 ? "" : "s")}… Windows asks for permission.";
        var file = Path.Combine(Path.GetTempPath(), $"wte-mods-{Guid.NewGuid():N}.json");
        ToolControl.SaveModSwitches(file, mods.ToDictionary(m => m, _ => false));
        var code = await ThemeActions.RunElevatedAsync($"--windhawk-mods \"{file}\"");
        Status.Text = code is null
            ? "The previous theme's Windhawk mods are still on (permission was not given). Turn them off in Toolkit › Windhawk › Control."
            : File.Exists(file + ".error.txt") ? "Some Windhawk mods could not be turned off: " + File.ReadAllText(file + ".error.txt")
            : "Previous theme's Windhawk mods turned off.";
        try { File.Delete(file); File.Delete(file + ".error.txt"); } catch (Exception) { }
    }

    /// <summary>
    /// After applying a theme: its pack's parts (taskbar style, Windhawk mods, icons, skin, menu) and the tools they need, set
    /// up so the whole theme shows, not only the style. Once per theme; switching back to it sets its parts again.
    /// True when the previous theme's mods (<paramref name="turnOff"/>) were turned off in its permission step.
    /// </summary>
    bool FinishSetup(FamilyCard card, IReadOnlyList<string> turnOff, bool justInstalled = false)
    {
        var notes = card.SetupNotes;
        if (notes is null || (card.Kit is null && !notes.HasSetup)) return false;
        if (!justInstalled && (card.Kit is null ? card.Readiness is { } r && r.Ready == r.All : App.Settings.ActiveKit == card.Key)) return false;
        var w = new SetupWindow(card.Name, notes, justInstalled, autoStart: App.Settings.AutoSetup, kit: card.Kit, themeKey: card.Key, light: card.LooksLight)
            { Owner = this, TurnOff = turnOff };
        w.ShowDialog();
        foreach (var c in all) c.ForgetInstructions();
        return w.TurnedOff;
    }

    /// <summary>"Restore Windows default": Windows' own look, and optionally undo what Theme Exchange added.</summary>
    void Default_Click(object sender, RoutedEventArgs e)
    {
        var w = new RestoreWindow { Owner = this };
        w.ShowDialog();
        if (!w.Done) return;
        Status.Text = w.Summary;
        ActivityLog.Current.Add(ActivityKind.Restored, "Back to Windows' own look", w.Summary);
        _ = Load();
        _ = ToolkitPage.CheckAsync();
        if (w.NeedsRestart && ThemeActions.AskRestart(this, "SecureUxTheme was removed. Windows needs a restart to finish.") is { } s) Status.Text = s;
    }

    /// <summary>Opens on a page after the walkthrough ("discover" or "library").</summary>
    void Customize_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FamilyCard card }) return;
        NavCreate.IsChecked = true;
        CreatePage.StartFrom(card.Theme, card.Credit);
    }

    void Page_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: FamilyCard { Credit.Url: { } url } }) ThemeActions.OpenUrl(url);
    }

    /// <summary>The "by …" line: opens the author's page, or asks for a credit when there is none.</summary>
    void Credit_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: FamilyCard card }) return;
        if (card.Credit is { } c) ThemeActions.OpenUrl(c.Url ?? c.ProfileOrSearch);
        else if (card.Source != ThemeSource.Windows) EditCredit(card);
    }

    void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: FamilyCard card } b) return;
        // A menu takes its font from the button that opens it, and "…" buttons use the icon font: its letters are squares.
        var menu = new ContextMenu { PlacementTarget = b, FontFamily = Window.GetWindow(b).FontFamily, FontSize = 14 };
        MenuItem Item(ItemsControl parent, string text, string glyph, Action act, bool enabled = true)
        {
            var mi = new MenuItem
            {
                Header = text, IsEnabled = enabled,
                Icon = new TextBlock { Text = glyph, FontFamily = (System.Windows.Media.FontFamily)FindResource("Icons") },
            };
            mi.Click += (_, _) => act();
            parent.Items.Add(mi);
            return mi;
        }

        // Apply only some of it: Windows keeps the rest as it is now.
        var partly = new MenuItem
        {
            Header = "Apply, but keep my…",
            Icon = new TextBlock { Text = "", FontFamily = (System.Windows.Media.FontFamily)FindResource("Icons") },
        };
        menu.Items.Add(partly);
        Item(partly, "Wallpaper", "", () => _ = Apply(card, ThemeApplyFlags.IgnoreBackground));
        Item(partly, "Accent color", "", () => _ = Apply(card, ThemeApplyFlags.IgnoreColor));
        Item(partly, "Mouse pointers", "", () => _ = Apply(card, ThemeApplyFlags.IgnoreCursor));
        Item(partly, "Sounds", "", () => _ = Apply(card, ThemeApplyFlags.IgnoreSound));
        Item(partly, "Desktop icons", "", () => _ = Apply(card, ThemeApplyFlags.IgnoreDesktopIcons));
        Item(partly, "Wallpaper and sounds", "", () => _ = Apply(card, ThemeApplyFlags.IgnoreBackground | ThemeApplyFlags.IgnoreSound));
        menu.Items.Add(new Separator());

        if (card.SetupNotes is { } notes)
        {
            if (notes.HasSetup || card.Kit is not null)
                Item(menu, "Set up its apps, mods and fonts…", "", () => { new SetupWindow(card.Name, notes, kit: card.Kit, themeKey: card.Key, light: card.LooksLight) { Owner = this }.ShowDialog(); foreach (var c in all) c.ForgetInstructions(); });
            if (ReadmeStore.Text(card.Key) is not null) Item(menu, "Read its instructions", "\uE8A5", () => new ReadmeWindow(card.Name, ReadmeStore.Text(card.Key) ?? "") { Owner = this }.ShowDialog());
            menu.Items.Add(new Separator());
        }
        else if (card.Source == ThemeSource.Aftermarket)
        {
            Item(menu, "Add its instructions (README)…", "\uE8A5", () => AttachInstructions(card));
            menu.Items.Add(new Separator());
        }
        Item(menu, card.Credit is null ? "Add credit…" : "Edit credit…", "", () => EditCredit(card));
        if (card.Credit is { } c)
            Item(menu, $"More by {c.Author}", "", () => ThemeActions.OpenUrl(c.ProfileOrSearch));
        Item(menu, "Find it on DeviantArt", "", () => ThemeActions.OpenUrl(
            $"https://www.deviantart.com/search?q={Uri.EscapeDataString(card.Name + (card.Credit is { } cr ? " " + cr.Author : ""))}"));
        if (card.Source != ThemeSource.Windows)
        {
            menu.Items.Add(new Separator());
            Item(menu, "Remove from this PC…", "", () => _ = Remove(card), enabled: !card.IsApplied)
                .ToolTip = card.IsApplied ? "Apply another theme first" : null;
        }
        menu.IsOpen = true;
    }

    async Task Remove(FamilyCard card)
    {
        if (card.IsApplied || card.Source == ThemeSource.Windows) return;
        var plan = ThemeRemover.Plan(card.Family, scanned, ThemeLibrary.SystemThemes, ThemeLibrary.UserThemes);
        if (plan.Files.Count == 0) return;
        var admin = plan.NeedsAdmin(ThemeLibrary.SystemThemes);
        var r = MessageBox.Show(this,
            $"Remove {card.Name} ({card.Variants.Count} variant{(card.Variants.Count == 1 ? "" : "s")}) and its files from this PC?" +
            (admin ? "\n\nIt is in Windows' themes folder, so Windows asks for administrator permission." : ""),
            "Remove theme", MessageBoxButton.OKCancel, MessageBoxImage.Warning);
        if (r != MessageBoxResult.OK) return;
        try
        {
            if (admin)
            {
                var file = Path.Combine(Settings.Folder, $"remove-{Guid.NewGuid():N}.json");
                Directory.CreateDirectory(Settings.Folder);
                plan.Save(file);
                try
                {
                    var code = await ThemeActions.RunElevatedAsync($"--remove \"{file}\"");
                    if (code is null) { Status.Text = "Cancelled: removing it needs administrator permission."; return; }
                    if (code != 0)
                    {
                        Status.Text = File.Exists(file + ".error.txt") ? File.ReadAllText(file + ".error.txt") : $"Removing stopped with code {code}.";
                        return;
                    }
                }
                finally { try { File.Delete(file); File.Delete(file + ".error.txt"); } catch (Exception) { } }
            }
            else await Task.Run(() => ThemeRemover.Execute(plan, ThemeLibrary.SystemThemes, ThemeLibrary.UserThemes));
            App.Credits.Set(card.Key, null);
            App.Credits.Save();
            ReadmeStore.Forget(card.Key);
            KitStore.Forget(card.Key);
            await Load();
            Status.Text = $"Removed {card.Name}.";
            ActivityLog.Current.Add(ActivityKind.Removed, card.Name, $"{card.Variants.Count} variant{(card.Variants.Count == 1 ? "" : "s")} and its files");
        }
        catch (Exception ex) { Status.Text = $"Could not remove {card.Name}: {ex.Message}"; }
    }

    void EditCredit(FamilyCard card)
    {
        var dlg = new CreditDialog(card.Name, card.Credit, editing: true) { Owner = this };
        if (dlg.ShowDialog() != true) return;
        App.Credits.Set(card.Key, dlg.Result);
        App.Credits.Save();
        card.Credit = App.Credits.For(card.Family);
        Status.Text = dlg.Result is null ? $"Removed the credit for {card.Name}." : $"{card.Name} is credited to {dlg.Result.Author}.";
    }

    async void ImportFile_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Import a theme pack",
            Filter = "Theme packs (*.zip;*.7z;*.rar;*.themepack;*.deskthemepack)|*.zip;*.7z;*.rar;*.themepack;*.deskthemepack|All files (*.*)|*.*",
        };
        if (dlg.ShowDialog(this) == true) Status.Text = await Import(dlg.FileName);
    }

    async void ImportFolder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choose an extracted pack folder" };
        if (dlg.ShowDialog(this) == true) Status.Text = await Import(dlg.FolderName);
    }

    /// <summary>Clears out Windows' themes folder (all added themes or some), keeping Windows' own.</summary>
    async void Clean_Click(object sender, RoutedEventArgs e)
    {
        var w = new CleanWindow { Owner = this };
        w.ShowDialog();
        if (!w.Removed) return;
        await Load();
        Status.Text = "Cleaned up the themes folder. Windows' own themes are still there.";
    }

    /// <summary>Lists what is in Downloads (or another folder) that Theme Exchange can use; the one picked opens in the review.</summary>
    async void FindPacks_Click(object sender, RoutedEventArgs e)
    {
        var w = new ScanWindow(IsInstalled) { Owner = this };
        if (w.ShowDialog() == true && w.Picked is { } pack) Status.Text = await Import(pack);
    }

    /// <summary>Whether a found pack is already on this PC: its themes in the library, or its parts kept.</summary>
    bool IsInstalled(PackContents p)
    {
        static string Safe(string s, string keep) => System.Text.RegularExpressions.Regex.Replace(s, $@"[^\w\-. {keep}]", "_");
        if (p.Themes.Count > 0)
            return p.Themes.Any(t => all.Any(c => c.Variants.Any(v => Path.GetFileNameWithoutExtension(v.Theme.Path).Equals(t, StringComparison.OrdinalIgnoreCase))));
        if (KitStore.Has("pack:" + p.Title)) return true;
        if (p.IconSets.Count > 0 && p.IconSets.All(s => Directory.Exists(Path.Combine(IconLibrary.Folder, Safe(s.Name, "!"))))) return true;
        if (p.CursorSets.Count > 0 && p.CursorSets.Any(s => Directory.Exists(Path.Combine(Settings.Folder, "Cursors", Safe(s.Name, ""))))) return true;
        // Every picture already kept (a folder of loose wallpapers gains new ones over time).
        var kept = Path.Combine(Wallpapers.Folder, Safe(p.Title, ""));
        return p.Wallpapers.Count > 0 && p.Wallpapers.All(w => File.Exists(Path.Combine(kept, Path.GetFileName(w))));
    }

    /// <summary>
    /// Reads a download, shows the user everything it would change, and installs only what they keep ticked.
    /// <paramref name="known"/> is the credit of the page it was downloaded from.
    /// Returns a status line.
    /// </summary>
    async Task<string> Import(string source, Credit? known = null, bool fromBrowser = false)
    {
        if (ThemePack.IsWindowsPack(source))
        {
            // Windows' own pack format: installed (and applied) by Windows' theme manager, without opening Settings.
            string? installed;
            try
            {
                ThemeActions_Working($"Installing {Path.GetFileNameWithoutExtension(source)}…");
                installed = await Task.Run(() => ThemeApplier.InstallPack(source));
            }
            catch (Exception ex) { return $"Windows could not install the pack: {ex.Message}"; }
            finally { ThemeActions_Working(null); }
            if (known is not null && installed is not null)
            {
                App.Credits.Set(CreditStore.KeyForTheme(Path.GetFileName(installed)), known);
                App.Credits.Save();
            }
            await Load();
            NavLibrary.IsChecked = true;
            ActivityLog.Current.Add(ActivityKind.Installed, Path.GetFileNameWithoutExtension(source), "Windows theme pack, installed and applied", installed);
            return Status.Text = $"Installed and applied {Path.GetFileNameWithoutExtension(source)}.";
        }

        // A single font or Rainmeter skin: read as a pack of one, from a copy (the download itself is never touched).
        if (File.Exists(source) && Path.GetExtension(source).ToLowerInvariant() is ".ttf" or ".otf" or ".rmskin")
        {
            var holder = Path.Combine(ThemeActions.StagingRoot, "loose-" + Guid.NewGuid().ToString("N")[..8]);
            var one = Path.Combine(holder, Path.GetFileNameWithoutExtension(source));
            try
            {
                Directory.CreateDirectory(one);
                File.Copy(source, Path.Combine(one, Path.GetFileName(source)));
                return await Import(one, known, fromBrowser);
            }
            finally { try { Directory.Delete(holder, true); } catch (Exception) { } }
        }

        // Read everything in it first; nothing is installed until the user has seen what changes.
        PackContents contents;
        try
        {
            ThemeActions_Working("Reading the pack…");
            contents = await Task.Run(() => PackInspector.Inspect(source, App.Machine.Release));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException or NotSupportedException)
        {
            MessageBox.Show(this, ex.Message, "Can't read this", MessageBoxButton.OK, MessageBoxImage.Error);
            return "";
        }
        finally { ThemeActions_Working(null); }
        if (contents.IsEmpty)
        {
            MessageBox.Show(this, $"{Path.GetFileName(source.TrimEnd('\\'))} has nothing Theme Exchange can use: no themes, taskbar styles, Windhawk mods, icons, " +
                "mouse pointers, wallpapers, skins or fonts.", "Nothing to install", MessageBoxButton.OK, MessageBoxImage.Information);
            return "";
        }
        var review = new ReviewWindow(contents, known) { Owner = this };
        if (review.ShowDialog() != true || review.Choice is not { } choice) return Status.Text = "Nothing was installed.";

        var said = new List<string>();
        FamilyCard? card = null;
        List<string> leftover = [];
        if (choice.Themes)
        {
            var (error, line, names) = await InstallThemes(source, known, choice);
            if (error is not null) return Status.Text = error;
            said.Add(line);
            await Load();
            FilterAll.IsChecked = true;
            Search.Text = "";
            card = all.FirstOrDefault(c => c.Variants.Any(v => names.Contains(Path.GetFileNameWithoutExtension(v.Theme.Path), StringComparer.OrdinalIgnoreCase)));
            // The theme goes on first: the pointers, desktop icons and background picked below go over it.
            if (card is not null && choice.ApplyTheme is { } wanted
                && card.Variants.FirstOrDefault(v => Path.GetFileNameWithoutExtension(v.Theme.Path).Equals(wanted, StringComparison.OrdinalIgnoreCase)) is { } variant)
            {
                card.Selected = variant;
                if (await ThemeActions.ApplyAsync(this, variant.Theme) is { } applied)
                {
                    said.Add(applied.TrimEnd('.'));
                    leftover = await SwitchFrom(card);
                }
            }
        }
        if (fromBrowser || choice.Themes) NavLibrary.IsChecked = true;

        // Icons, pointers, wallpapers, and the tool parts of a pack without themes: copied from the pack, programs left out.
        PackKit? kit = null;
        var kitKey = "pack:" + contents.Title;
        if (choice.NeedsFiles || (choice.ToolParts && !choice.Themes))
        {
            var temp = Path.Combine(ThemeActions.StagingRoot, "pack-" + Guid.NewGuid().ToString("N")[..8]);
            try
            {
                ThemeActions_Working("Copying what you picked…");
                var folder = await Task.Run(() => { using var a = new PackArchive(source); return a.ExtractTo(temp); });
                said.AddRange(await Task.Run(() => KeepParts(contents, choice, folder)));
                if (choice.ToolParts && !choice.Themes) kit = await Task.Run(() => KitStore.Save([kitKey], folder));
            }
            catch (Exception ex) { said.Add($"some of it could not be copied ({ex.Message})"); }
            finally
            {
                ThemeActions_Working(null);
                try { if (Directory.Exists(temp)) Directory.Delete(temp, true); } catch (Exception) { }
            }
        }
        Status.Text = said.Count == 0 ? "Done." : char.ToUpper(said[0][0]) + string.Join(". ", said)[1..] + ".";
        if (said.Count > 0) ActivityLog.Current.Add(ActivityKind.Installed, contents.Title, Status.Text);

        // Then the apps and their styles, each listed again to pick from.
        var turnedOff = false;
        if (choice.ToolParts)
        {
            if (card?.SetupNotes is { } notes && (card.Kit is not null || notes.HasSetup))
                turnedOff = FinishSetup(card, leftover, justInstalled: true);
            else if (kit is not null || contents.Readme is { HasSetup: true })
                new SetupWindow(contents.Title, contents.Readme ?? PackReadme.Read(""), justInstalled: true, autoStart: App.Settings.AutoSetup, kit: kit, themeKey: kitKey) { Owner = this }.ShowDialog();
            foreach (var c in all) c.ForgetInstructions();
        }
        if (!turnedOff) await TurnOffMods(leftover);
        return Status.Text;
    }

    /// <summary>Copies the icons, pointers and wallpapers the user ticked and sets them. Returns what was done, for the status line.</summary>
    static List<string> KeepParts(PackContents contents, ReviewChoice choice, string folder)
    {
        var record = InstallRecord.Current;
        var said = new List<string>();
        foreach (var set in choice.KeepIcons)
        {
            var kept = IconLibrary.Keep(set, folder, record);
            if (choice.DesktopFrom == set)
            {
                var icons = set.Desktop.ToDictionary(d => d.Key, d => Path.Combine(kept, Path.GetRelativePath(set.Folder, d.Value)));
                DesktopIcons.Apply(icons, record);
                said.Add($"desktop icons set from {set.Name}");
            }
        }
        if (choice.KeepIcons.Count > 0)
            said.Add($"kept {choice.KeepIcons.Sum(s => s.Count):N0} icons in Pictures\\Theme Exchange\\Icons");
        if (choice.Cursors is { } cursors)
        {
            CursorSchemes.Apply(cursors.Name, folder, cursors.Pointers, record);
            said.Add($"mouse pointers set to {cursors.Name}");
        }
        if (choice.KeepWallpapers)
        {
            var copies = Wallpapers.Keep(contents.Title, folder, contents.Wallpapers, record);
            said.Add($"kept {copies.Count} wallpaper{(copies.Count == 1 ? "" : "s")}");
            if (choice.Background is { } bg && contents.Wallpapers.IndexOf(bg) is >= 0 and var i)
            {
                Wallpapers.Set(copies[i], record);
                said.Add("desktop background changed");
            }
        }
        return said;
    }

    /// <summary>Installs a pack's Windows themes (with administrator permission) and keeps its credit, instructions and tool parts.</summary>
    async Task<(string? Error, string Said, IReadOnlyList<string> Themes)> InstallThemes(string source, Credit? known, ReviewChoice choice)
    {
        StagedPack staged;
        try
        {
            ThemeActions_Working("Preparing the themes…");
            staged = await Task.Run(() => ThemePack.Stage(source, ThemeActions.StagingRoot, App.Machine.Release));
        }
        catch (Exception ex) when (ex is InvalidDataException or IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return (ex.Message, "", []);
        }
        finally { ThemeActions_Working(null); }

        var desc = staged.Describe(App.Machine.Release);
        var styleFolders = staged.StyleFolders;
        var themeNames = staged.Themes;
        ThemeActions_Working("Installing… Windows asks for permission.");
        string? restoreProblem = null;
        var error = await ThemeActions.InstallElevatedAsync(staged, choice.RestorePoint, r => restoreProblem = r);
        ThemeActions_Working(null);
        if (error is not null) return (error, "", []);

        var credit = known is not null ? Record(known, styleFolders, themeNames) : AskCredit(staged, styleFolders, themeNames);
        var keys = Keys(styleFolders, themeNames);
        if (staged.Readme is { } instructions)
            foreach (var k in keys) ReadmeStore.Save(k, instructions);
        var said = $"installed {desc}{(credit is null ? "" : $", credited to {credit.Author}")}" +
            (choice.RestorePoint ? restoreProblem is null ? " after a restore point" : $" (no restore point: {restoreProblem})" : "");

        // The pack's parts for its tools are kept with the theme, to set up now and whenever it is applied.
        PackKit? kit = null;
        if (staged.KitFolder is { } kitFolder)
        {
            kit = await Task.Run(() => KitStore.Save(keys, kitFolder));
            try { Directory.Delete(kitFolder, true); } catch (Exception) { }
        }
        if (staged.Extras.Count > 0)
        {
            if (kit is null && choice.ToolParts) said += ". " + (await InstallExtras(staged.Extras)).TrimEnd('.');
            else try { Directory.Delete(Path.GetDirectoryName(staged.Extras[0])!, true); } catch (Exception) { }
        }
        return (null, said, themeNames);
    }

    /// <summary>Installs the fonts and Rainmeter skins a pack carries. Returns a status sentence.</summary>
    async Task<string> InstallExtras(IReadOnlyList<string> files)
    {
        var said = new List<string>();
        try
        {
            ThemeActions_Working("Installing the fonts and skins that came with it…");
            var fonts = files.Where(f => Path.GetExtension(f).ToLowerInvariant() is ".ttf" or ".otf").ToList();
            if (fonts.Count > 0)
            {
                var installer = new CompanionInstaller(ThemeSearchClient.CreateHttp(), InstallRecord.Current);
                await installer.InstallFontFilesAsync(fonts.Select(f => (Path.GetFileName(f), File.ReadAllBytes(f))));
                said.Add($"{fonts.Count} font file{(fonts.Count == 1 ? "" : "s")}");
            }
            foreach (var skin in files.Where(f => f.EndsWith(".rmskin", StringComparison.OrdinalIgnoreCase)))
            {
                var (folders, load) = await Task.Run(() => RainmeterSkins.Unpack(skin));
                foreach (var d in folders) InstallRecord.Current.AddSkin(d);
                // Rainmeter shows it now if it is installed; otherwise the skin waits in its folder for it.
                if (Companions.ById("rainmeter") is { } rm && Toolkit.ProgramOf(rm) is { } exe) RainmeterSkins.Load(exe, load);
                said.Add($"the Rainmeter skin {Path.GetFileNameWithoutExtension(skin)}");
            }
        }
        catch (Exception ex) { said.Add($"(some extras could not be installed: {ex.Message})"); }
        finally
        {
            ThemeActions_Working(null);
            try { Directory.Delete(Path.GetDirectoryName(files[0])!, true); } catch (Exception) { }
        }
        return said.Count == 0 ? "" : $"Also installed {string.Join(" and ", said)}.";
    }

    void ThemeActions_Working(string? text)
    {
        WorkingBar.Visibility = text is null ? Visibility.Collapsed : Visibility.Visible;
        WorkingText.Text = text ?? "";
    }

    static Credit Record(Credit credit, IReadOnlyList<string> styleFolders, IReadOnlyList<string> themes)
    {
        foreach (var k in Keys(styleFolders, themes)) App.Credits.Set(k, credit);
        App.Credits.ClearPending();
        App.Credits.Save();
        return credit;
    }

    static List<string> Keys(IReadOnlyList<string> styleFolders, IReadOnlyList<string> themes) =>
        styleFolders.Count > 0 ? styleFolders.Select(CreditStore.KeyForStyle).ToList()
            : themes.Select(t => CreditStore.KeyForTheme(t + ".theme")).ToList();

    /// <summary>
    /// Records who made an imported pack: the theme opened from Discover (most likely what was just downloaded), the credit
    /// written in the pack, or what the user types. Stored under each style folder, or each theme when it has none.
    /// </summary>
    Credit? AskCredit(StagedPack staged, IReadOnlyList<string> styleFolders, IReadOnlyList<string> themes)
    {
        var keys = Keys(styleFolders, themes);
        if (keys.Count == 0) return null;
        var name = styleFolders.FirstOrDefault() ?? themes.FirstOrDefault() ?? "this theme";

        Credit? credit = null;
        // Only when the pack looks like that theme (a shared word in their names): a pack from Downloads is often another one.
        if (App.Credits.RecentPending(DateTime.Now) is { } pending
            && Credit.SameWork(pending.Title, [.. styleFolders, .. themes, Path.GetFileName(staged.Folder)]))
        {
            var r = MessageBox.Show(this,
                $"Is this “{pending.Title}” by {pending.Author}, the theme you opened from Discover?\n\nTheme Exchange keeps the credit and a link to its page.",
                "Credit the author", MessageBoxButton.YesNo, MessageBoxImage.Question);
            if (r == MessageBoxResult.Yes) { credit = pending; App.Credits.ClearPending(); }
        }
        if (credit is null && staged.Credit is { Url: not null } packCredit) credit = packCredit;
        if (credit is null)
        {
            var dlg = new CreditDialog(name, staged.Credit, editing: false) { Owner = this };
            if (dlg.ShowDialog() == true) credit = dlg.Result;
        }
        if (credit is null) return null;
        foreach (var k in keys) App.Credits.Set(k, credit);
        App.Credits.Save();
        return credit;
    }
}
