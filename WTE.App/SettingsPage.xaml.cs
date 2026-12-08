using System.IO;
using System.Windows;
using System.Windows.Controls;
using WTE.Core;

namespace WTE.App;

/// <summary>Settings: how the app starts, sets up themes, moves and talks, plus the DeviantArt key and the app's own data.</summary>
public partial class SettingsPage : UserControl
{
    /// <summary>"Windows default and undo…" was clicked.</summary>
    public event Action? RestoreRequested;

    /// <summary>"See the activity" was clicked.</summary>
    public event Action? OpenActivity;

    bool loading;

    public SettingsPage() => InitializeComponent();

    /// <summary>Reads the settings again: the Toolkit and Windows look pages change some of them too.</summary>
    public void Show()
    {
        loading = true;
        var s = App.Settings;
        ReopenLast.IsChecked = s.ReopenLastPage;
        ScanDownloads.IsChecked = s.ScanDownloadsAtStart;
        AutoSetup.IsChecked = s.AutoSetup;
        AutoUpdate.IsChecked = s.AutoUpdate;
        LockFollows.IsChecked = s.LockScreenFollows;
        Animations.IsChecked = s.Animations;
        AnimationsNote.Text = SystemParameters.ClientAreaAnimation
            ? "Pages ease in when you open them."
            : "Windows is set to show fewer animations, so pages open without them either way.";
        Notices.IsChecked = s.Notices;
        DaId.Text = s.DeviantArtClientId ?? "";
        DaSecret.Password = s.DeviantArtClientSecret ?? "";
        KeyNote.Text = s.DeviantArtClientId is { Length: > 0 } ? "A key is saved." : "No key: Discover shows DeviantArt in its browser instead.";
        CheckUpdates.IsChecked = s.CheckAppUpdates;
        ShowUpdate();
        DataFolder.Text = Settings.Folder;
        DataFolder.ToolTip = Settings.Folder;
        Status.Text = "";
        loading = false;
    }

    void Switch_Click(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        var s = App.Settings;
        s.ReopenLastPage = ReopenLast.IsChecked == true;
        s.ScanDownloadsAtStart = ScanDownloads.IsChecked == true;
        s.AutoSetup = AutoSetup.IsChecked == true;
        s.AutoUpdate = AutoUpdate.IsChecked == true;
        s.LockScreenFollows = LockFollows.IsChecked == true;
        s.Animations = Animations.IsChecked == true;
        s.Notices = Notices.IsChecked == true;
        s.CheckAppUpdates = CheckUpdates.IsChecked == true;
        s.Save();
        Status.Text = "Saved.";
    }

    void SaveKey_Click(object sender, RoutedEventArgs e)
    {
        var id = DaId.Text.Trim();
        var secret = DaSecret.Password.Trim();
        if (id.Length > 0 != secret.Length > 0)
        {
            KeyNote.Text = "Both are needed: the client ID and its secret.";
            return;
        }
        App.Settings.DeviantArtClientId = id.Length > 0 ? id : null;
        App.Settings.DeviantArtClientSecret = secret.Length > 0 ? secret : null;
        App.Settings.Save();
        KeyNote.Text = id.Length > 0 ? "Saved. Discover uses it the next time Theme Exchange opens." : "Removed. Discover shows DeviantArt in its browser.";
    }

    void GetKey_Click(object sender, RoutedEventArgs e) => ThemeActions.OpenUrl("https://www.deviantart.com/developers/");

    void ErrorLog_Click(object sender, RoutedEventArgs e)
    {
        var text = File.Exists(App.ErrorLog) ? File.ReadAllText(App.ErrorLog) : "";
        if (text.Trim().Length == 0)
        {
            Status.Text = "No problems noted. The log is empty.";
            return;
        }
        new ReadmeWindow("Theme Exchange", text) { Owner = Window.GetWindow(this), Title = "Problem log" }.ShowDialog();
    }

    void Welcome_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.WelcomeDone = false;
        App.Settings.Save();
        Status.Text = "The welcome shows the next time you open Theme Exchange.";
    }

    void ShowUpdate()
    {
        VersionLine.Text = $"You have version {AppUpdate.Current}." + (App.Settings.LastAppUpdateCheck is { } at
            ? $" Last checked {at.ToLocalTime():MMM d, h:mm tt}." : "");
        InstallUpdateButton.Visibility = Updater.Available is null ? Visibility.Collapsed : Visibility.Visible;
        if (Updater.Available is { } r)
        {
            InstallUpdateText.Text = $"Update to {r.Version} and restart";
            UpdateNote.Text = $"Version {r.Version} is ready.";
        }
        else if (!AppUpdate.CanSelfUpdate(out var why)) UpdateNote.Text = why;
        else UpdateNote.Text = "";
    }

    async void CheckNow_Click(object sender, RoutedEventArgs e)
    {
        CheckNowButton.IsEnabled = false;
        UpdateNote.Text = "Checking…";
        try { UpdateNote.Text = await Updater.CheckAsync(); }
        catch (Exception ex) { UpdateNote.Text = $"Could not reach GitHub: {ex.Message}"; return; }
        finally { CheckNowButton.IsEnabled = true; }
        var said = UpdateNote.Text;
        ShowUpdate();
        if (Updater.Available is null) UpdateNote.Text = said;
    }

    async void InstallUpdate_Click(object sender, RoutedEventArgs e)
    {
        InstallUpdateButton.IsEnabled = false;
        try
        {
            if (await Updater.InstallAsync(Window.GetWindow(this), s => UpdateNote.Text = s) is { } problem) UpdateNote.Text = problem;
        }
        finally { InstallUpdateButton.IsEnabled = true; }
    }

    void Releases_Click(object sender, RoutedEventArgs e) => ThemeActions.OpenUrl(Updater.Available?.Page ?? AppUpdate.ReleasesPage);

    void Restore_Click(object sender, RoutedEventArgs e) => RestoreRequested?.Invoke();
    void Activity_Click(object sender, RoutedEventArgs e) => OpenActivity?.Invoke();
}
