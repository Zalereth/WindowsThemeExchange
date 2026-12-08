using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Shapes;
using WTE.Core;

namespace WTE.App;

/// <summary>
/// The first-run walkthrough: what Theme Exchange does and how this PC fits, installing the app itself, SecureUxTheme,
/// and whether apps and fonts a theme recommends are set up without asking. Three steps, each skippable.
/// </summary>
public partial class WelcomeWindow : Window
{
    int step = 1;
    const int Steps = 3;
    bool working;

    /// <summary>The page to open afterwards: "discover" or "library".</summary>
    public string StartPage { get; private set; } = "discover";
    /// <summary>The installed exe, when the app was installed in step 1.</summary>
    public string? InstalledExe { get; private set; }

    public WelcomeWindow()
    {
        InitializeComponent();
        ShowPc();
        if (AppSetup.RunningInstalled) InstallRow.Visibility = Visibility.Collapsed;
        else if (AppSetup.IsInstalled)
        {
            // Another copy is installed already: this one updates it.
            InstallTitle.Text = "Update the installed Theme Exchange to this version";
        }
        AutoChoice.IsChecked = App.Settings.AutoSetup;
        AskChoice.IsChecked = !App.Settings.AutoSetup;
        ShowStep();
        Closing += (_, e) => e.Cancel = working;
    }

    void ShowPc()
    {
        var s = App.Machine;
        PcText.Text = "This PC: " + s.Describe();
        if (!s.IsWindows11)
        {
            PcDot.Fill = Ui.Brush("#FF99A4");
            PcDetail.Text = "Theme Exchange is made for Windows 11. It will open, but themes made for Windows 11 may not look right here.";
        }
        else if (s.IsNewerThanKnown)
        {
            PcDot.Fill = Ui.Brush("#FCE100");
            PcDetail.Text = "A preview build of Windows. Themes made for the latest release usually work; Theme Exchange marks how well each one fits.";
        }
        else
        {
            PcDot.Fill = Ui.Brush("#6CCB5F");
            PcDetail.Text = $"Fully supported. Every theme shows which Windows release it was made for, so you can see what fits {s.DisplayVersion ?? s.Release?.Name ?? "this PC"}.";
        }
    }

    void ShowPatcher()
    {
        var p = App.Patcher;
        var ready = p.Kind is PatcherKind.SecureUxTheme or PatcherKind.Other;
        PatcherButton.Visibility = ready || App.Settings.RestartPending ? Visibility.Collapsed : Visibility.Visible;
        if (App.Settings.RestartPending)
        {
            PatcherDot.Fill = Ui.Brush("#60CDFF");
            PatcherText.Text = "Set up: restart Windows to finish";
            PatcherDetail.Text = "Until then, you can still browse, get and prepare themes.";
        }
        else if (ready)
        {
            PatcherDot.Fill = Ui.Brush("#6CCB5F");
            PatcherText.Text = p.Kind == PatcherKind.SecureUxTheme ? $"Already on this PC: SecureUxTheme {p.Version}" : $"Already on this PC: {p.Name}";
            PatcherDetail.Text = "Nothing to do. Artists' themes will load.";
        }
        else
        {
            PatcherDot.Fill = Ui.Brush(p.Kind == PatcherKind.SecureUxThemeLegacy ? "#FCE100" : "#9A9A9A");
            PatcherText.Text = p.Kind == PatcherKind.SecureUxThemeLegacy ? "An old version (3) is on this PC" : "Not set up yet";
            PatcherDetail.Text = p.Kind == PatcherKind.SecureUxThemeLegacy
                ? "Version 4 replaces it; Theme Exchange removes the old one first."
                : "You can do it now, or later: Theme Exchange asks when you first use an artist's theme.";
        }
    }

    void ShowStep()
    {
        Step1.Visibility = step == 1 ? Visibility.Visible : Visibility.Collapsed;
        Step2.Visibility = step == 2 ? Visibility.Visible : Visibility.Collapsed;
        Step3.Visibility = step == 3 ? Visibility.Visible : Visibility.Collapsed;
        if (step == 2) ShowPatcher();
        BackButton.Visibility = step > 1 ? Visibility.Visible : Visibility.Hidden;
        LibraryButton.Visibility = step == Steps ? Visibility.Visible : Visibility.Collapsed;
        NextText.Text = step switch { 1 => "Get started", Steps => "Find themes", _ => "Next" };
        NextIcon.Text = step == Steps ? "" : "";
        if (step == 2 && PatcherButton.Visibility == Visibility.Visible) NextText.Text = "Later";

        Dots.Children.Clear();
        for (var i = 1; i <= Steps; i++)
            Dots.Children.Add(new Ellipse
            {
                Width = i == step ? 22 : 8, Height = 8, Margin = new Thickness(0, 0, 6, 0),
                Fill = i == step ? (System.Windows.Media.Brush)FindResource("Accent") : Ui.Brush("#4DFFFFFF"),
            });
        if (step > 1 || !working) StatusText.Text = "";
    }

    async void Next_Click(object sender, RoutedEventArgs e)
    {
        if (step == 1 && InstallBox.IsChecked == true && InstallRow.Visibility == Visibility.Visible)
            if (!await InstallApp()) return;
        if (step == Steps) { Finish("discover"); return; }
        step++;
        ShowStep();
    }

    void Back_Click(object sender, RoutedEventArgs e)
    {
        if (step > 1) step--;
        ShowStep();
    }

    void Library_Click(object sender, RoutedEventArgs e) => Finish("library");

    void Finish(string page)
    {
        App.Settings.AutoSetup = AutoChoice.IsChecked == true;
        App.Settings.Save();
        StartPage = page;
        Close();
    }

    async Task<bool> InstallApp()
    {
        Busy.Visibility = Visibility.Visible;
        NextButton.IsEnabled = false;
        working = true;
        StatusText.Text = "Installing Theme Exchange…";
        try
        {
            var exe = System.IO.Path.GetFileName(Environment.ProcessPath!);
            var version = Assembly.GetExecutingAssembly().GetName().Version?.ToString(3) ?? "1.0.0";
            InstalledExe = await Task.Run(() => AppSetup.Install(exe, version));
            InstallRow.Visibility = Visibility.Collapsed;
            StatusText.Text = "Installed. It's in the Start menu, and in Settings › Apps.";
            return true;
        }
        catch (Exception ex)
        {
            // An install that fails is not a reason to stop: the app runs from where it is.
            StatusText.Text = $"Could not install ({ex.Message}). Theme Exchange still works from where it is; click again to carry on without installing.";
            InstallBox.IsChecked = false;
            return false;
        }
        finally
        {
            working = false;
            Busy.Visibility = Visibility.Collapsed;
            NextButton.IsEnabled = true;
        }
    }

    async void Patcher_Click(object sender, RoutedEventArgs e)
    {
        PatcherButton.IsEnabled = NextButton.IsEnabled = BackButton.IsEnabled = false;
        Busy.Visibility = Visibility.Visible;
        working = true;
        StatusText.Text = "Setting up SecureUxTheme… Windows asks for permission. This takes about a minute.";
        try
        {
            var result = await ThemeActions.SetupAndRecordAsync();
            StatusText.Text = result.Ok ? "Done. Restart Windows when it suits you to finish." : result.Message;
        }
        catch (Exception ex) { StatusText.Text = $"SecureUxTheme could not be set up: {ex.Message}"; }
        finally
        {
            working = false;
            Busy.Visibility = Visibility.Collapsed;
            PatcherButton.IsEnabled = NextButton.IsEnabled = BackButton.IsEnabled = true;
            ShowPatcher();
            NextText.Text = PatcherButton.Visibility == Visibility.Visible ? "Later" : "Next";
        }
    }
}
