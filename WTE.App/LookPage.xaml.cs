using System.IO;
using System.Net.Http;
using System.Windows;
using System.Windows.Controls;
using WTE.Core;

namespace WTE.App;

/// <summary>A choice for the day or night look: a theme from the library, or Windows' light or dark mode (Path null).</summary>
public sealed record LookItem(string Label, string? Path);

/// <summary>Windows look: Windows' own switches (light or dark, accent color, transparency, taskbar, lock screen) and day and night.</summary>
public partial class LookPage : UserControl
{
    /// <summary>"Open the Toolkit" was clicked.</summary>
    public event Action? OpenToolkit;

    bool loading;

    public LookPage()
    {
        InitializeComponent();
        foreach (var box in new[] { DayAt, NightAt })
            for (var t = new TimeOnly(0, 0); ; t = t.AddMinutes(30))
            {
                box.Items.Add(t.ToString("HH:mm"));
                if (t == new TimeOnly(23, 30)) break;
            }
    }

    /// <summary>Reads Windows' switches as they are now (they may have changed in Settings since).</summary>
    public void Show(IReadOnlyList<FamilyCard> themes)
    {
        lastThemes = themes;
        loading = true;
        try
        {
            (WindowsLook.AppsLight ? AppsLight : AppsDark).IsChecked = true;
            (WindowsLook.WindowsLight ? WinLight : WinDark).IsChecked = true;
            AccentTaskbar.IsChecked = WindowsLook.AccentOnTaskbar;
            AccentTitles.IsChecked = WindowsLook.AccentOnTitleBars;
            Glass.IsChecked = WindowsLook.Transparency;
            (WindowsLook.TaskbarLeft ? BarLeft : BarCenter).IsChecked = true;
            ShowCpFix();
            SideHome.IsChecked = WindowsLook.SidebarHome;
            SideGallery.IsChecked = WindowsLook.SidebarGallery;
            LockFollows.IsChecked = App.Settings.LockScreenFollows;

            var looks = themes.SelectMany(f => f.Variants.Select(v => new LookItem(
                f.Variants.Count == 1 ? f.Name : $"{f.Name} · {v.Label}", v.Theme.Path))).ToList();
            DayLook.ItemsSource = new[] { new LookItem("Windows light mode", null) }.Concat(looks).ToList();
            NightLook.ItemsSource = new[] { new LookItem("Windows dark mode", null) }.Concat(looks).ToList();
            DayLook.SelectedItem = Pick(DayLook, App.Settings.DayTheme);
            NightLook.SelectedItem = Pick(NightLook, App.Settings.NightTheme);
            DayAt.SelectedItem = Near(App.Settings.DayAt, "07:00");
            NightAt.SelectedItem = Near(App.Settings.NightAt, "19:00");
            DayNightOn.IsChecked = App.Settings.DayNightOn;
            ShowDayNight();
            UpdateNotes();
        }
        finally { loading = false; }
    }

    static LookItem Pick(ComboBox box, string? path) =>
        ((IEnumerable<LookItem>)box.ItemsSource).FirstOrDefault(i => path is not null && string.Equals(i.Path, path, StringComparison.OrdinalIgnoreCase))
        ?? ((IEnumerable<LookItem>)box.ItemsSource).First();

    /// <summary>The half hour on the list for a saved time.</summary>
    static string Near(string? saved, string fallback)
    {
        var t = DayNight.Parse(saved, TimeOnly.Parse(fallback));
        return new TimeOnly(t.Hour, t.Minute < 30 ? 0 : 30).ToString("HH:mm");
    }

    void UpdateNotes()
    {
        AccentTaskbarNote.Text = WinDark.IsChecked == true ? "Start, the taskbar and the action center." : "Windows shows it only when Windows is dark.";
    }

    void Mode_Checked(object sender, RoutedEventArgs e)
    {
        UpdateNotes();
        if (loading) return;
        Do(() =>
        {
            if (sender == AppsLight || sender == AppsDark) WindowsLook.AppsLight = AppsLight.IsChecked == true;
            else WindowsLook.WindowsLight = WinLight.IsChecked == true;
        }, sender == AppsLight || sender == AppsDark ? $"Apps are {(AppsLight.IsChecked == true ? "light" : "dark")} now." : $"Windows is {(WinLight.IsChecked == true ? "light" : "dark")} now.");
    }

    void Switch_Click(object sender, RoutedEventArgs e)
    {
        var on = ((CheckBox)sender).IsChecked == true;
        if (sender == AccentTaskbar) Do(() => WindowsLook.AccentOnTaskbar = on, on ? "The accent color is on Start and the taskbar." : "Start and the taskbar are back to plain.");
        else if (sender == AccentTitles) Do(() => WindowsLook.AccentOnTitleBars = on, on ? "Title bars show the accent color." : "Title bars are back to plain.");
        else if (sender == Glass) Do(() => WindowsLook.Transparency = on, on ? "Transparency effects are on." : "Transparency effects are off.");
        else if (sender == SideHome) Do(() => WindowsLook.SidebarHome = on, on ? "Home is back in Explorer's sidebar." : "Home is hidden from Explorer's sidebar.");
        else if (sender == SideGallery) Do(() => WindowsLook.SidebarGallery = on, on ? "Gallery is back in Explorer's sidebar." : "Gallery is hidden from Explorer's sidebar.");
    }

    void Bar_Checked(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        var left = BarLeft.IsChecked == true;
        Do(() => WindowsLook.TaskbarLeft = left, left ? "Taskbar icons are on the left." : "Taskbar icons are centered.");
    }

    void Do(Action change, string done)
    {
        try { change(); Status.Text = done; }
        catch (Exception ex) { Status.Text = $"Windows didn't take that: {ex.Message}"; }
    }

    // ---- Fixes for themes by artists ----

    static readonly HttpClient http = ThemeSearchClient.CreateHttp();
    const string CpFixAbout = "Fixes Control Panel's white header and sidebar under dark themes. A Windhawk mod by chip33.";

    void ShowCpFix()
    {
        var hasWindhawk = Windhawk.Folder is not null && !Windhawk.IsPortable;
        CpFix.IsEnabled = hasWindhawk;
        CpFix.IsChecked = hasWindhawk && Windhawk.InstalledVersion(KitInstaller.ControlPanelFix) is not null && Windhawk.IsEnabled(KitInstaller.ControlPanelFix);
        CpFixNote.Text = hasWindhawk ? CpFixAbout
            : Windhawk.IsPortable ? CpFixAbout + " Portable Windhawk keeps its own mods: add it there."
            : CpFixAbout + " Needs Windhawk: get it in the Toolkit.";
    }

    async void CpFix_Click(object sender, RoutedEventArgs e)
    {
        var on = CpFix.IsChecked == true;
        CpFix.IsEnabled = false;
        try
        {
            var file = Path.Combine(Path.GetTempPath(), $"wte-cpfix-{Guid.NewGuid():N}.json");
            int? code;
            if (on)
            {
                var progress = new Progress<string>(s => Status.Text = s);
                if (await KitInstaller.SingleModAsync(http, KitInstaller.ControlPanelFix, progress) is not { } plan)
                { Status.Text = "Windhawk's catalog doesn't have the Control Panel fix right now."; return; }
                plan.Save(file);
                Status.Text = "Adding the Control Panel fix to Windhawk… Windows asks for permission.";
                code = await ThemeActions.RunElevatedAsync($"--apply-kit \"{file}\"");
                // Noted like a theme's mods, so Restore Windows default takes it out again.
                if (code is not null && File.Exists(file)) InstallRecord.Current.AddKitStep(KitPlan.Load(file));
            }
            else
            {
                ToolControl.SaveModSwitches(file, new() { [KitInstaller.ControlPanelFix] = false });
                Status.Text = "Turning the Control Panel fix off… Windows asks for permission.";
                code = await ThemeActions.RunElevatedAsync($"--windhawk-mods \"{file}\"");
            }
            var error = code is null ? "Cancelled: Windows' permission is needed to change Windhawk's mods."
                : File.Exists(file + ".error.txt") ? File.ReadAllText(file + ".error.txt") : null;
            try { File.Delete(file); File.Delete(file + ".error.txt"); } catch (Exception) { }
            Status.Text = error ?? (on ? "Control Panel now follows the theme. Open it again to see." : "The Control Panel fix is off.");
        }
        catch (Exception ex) { Status.Text = $"Couldn't change the Control Panel fix: {ex.Message}"; }
        finally { ShowCpFix(); }
    }

    // ---- Lock screen ----

    void LockFollows_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.LockScreenFollows = LockFollows.IsChecked == true;
        App.Settings.Save();
        Status.Text = App.Settings.LockScreenFollows ? "The lock screen will match the wallpaper of each theme you apply." : "The lock screen stays as it is when you apply a theme.";
    }

    async void LockWallpaper_Click(object sender, RoutedEventArgs e)
    {
        Status.Text = "Setting the lock screen…";
        Status.Text = await LockScreenPicture.FollowWallpaperAsync() ?? "Your wallpaper is on the lock screen now.";
    }

    async void LockPick_Click(object sender, RoutedEventArgs e)
    {
        var pick = new Microsoft.Win32.OpenFileDialog
        {
            Title = "Choose a lock screen picture",
            Filter = "Pictures|*.jpg;*.jpeg;*.png;*.bmp|All files|*.*",
            InitialDirectory = Environment.GetFolderPath(Environment.SpecialFolder.MyPictures),
        };
        if (pick.ShowDialog(Window.GetWindow(this)) != true) return;
        Status.Text = "Setting the lock screen…";
        Status.Text = await LockScreenPicture.SetAsync(pick.FileName) ?? $"{Path.GetFileName(pick.FileName)} is on the lock screen now.";
    }

    // ---- Day and night ----

    void ShowDayNight()
    {
        DayNightPanel.IsEnabled = DayNightOn.IsChecked == true;
        DayNightPanel.Opacity = DayNightOn.IsChecked == true ? 1 : 0.5;
        if (DayNightOn.IsChecked != true) { DayNightNote.Text = "Day and night looks, at the times below."; return; }
        var day = DayNight.IsDay(TimeOnly.FromDateTime(DateTime.Now), DayNight.Parse(App.Settings.DayAt, new(7, 0)), DayNight.Parse(App.Settings.NightAt, new(19, 0)));
        DayNightNote.Text = day ? $"It's day now. Night starts at {App.Settings.NightAt}." : $"It's night now. Day starts at {App.Settings.DayAt}.";
    }

    async void DayNight_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.DayNightOn = DayNightOn.IsChecked == true;
        App.Settings.Save();
        ShowDayNight();
        await ScheduleAsync();
    }

    async void DayNight_Changed(object sender, SelectionChangedEventArgs e)
    {
        if (loading || DayAt.SelectedItem is not string dayAt || NightAt.SelectedItem is not string nightAt) return;
        App.Settings.DayAt = dayAt;
        App.Settings.NightAt = nightAt;
        App.Settings.DayTheme = (DayLook.SelectedItem as LookItem)?.Path;
        App.Settings.NightTheme = (NightLook.SelectedItem as LookItem)?.Path;
        App.Settings.Save();
        ShowDayNight();
        if (App.Settings.DayNightOn) await ScheduleAsync();
    }

    /// <summary>Adds or removes the Task Scheduler task, then switches to what is due now.</summary>
    async Task ScheduleAsync()
    {
        var s = App.Settings;
        if (!s.DayNightOn)
        {
            var off = await Task.Run(DayNight.Unschedule);
            Status.Text = off is null ? "Your look no longer changes by the clock." : $"Could not remove the schedule: {off}";
            return;
        }
        if (Environment.ProcessPath is not { } exe) return;
        Status.Text = "Setting up the schedule…";
        var err = await Task.Run(() => DayNight.Schedule(s, exe));
        if (err is not null) { Status.Text = $"Windows' Task Scheduler didn't take it: {err}"; return; }
        try
        {
            var did = await DayNight.SwitchNowAsync(s);
            Status.Text = did is null ? $"Set. Day from {s.DayAt}, night from {s.NightAt}." : $"Set. {did}";
            if (did is not null) Show(lastThemes);
        }
        catch (Exception ex) { Status.Text = $"Set, but switching now failed: {ex.Message}"; }
    }

    IReadOnlyList<FamilyCard> lastThemes = [];

    void Toolkit_Click(object sender, RoutedEventArgs e) => OpenToolkit?.Invoke();
}
