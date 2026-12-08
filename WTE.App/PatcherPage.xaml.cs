using System.Diagnostics;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WTE.Core;

namespace WTE.App;

/// <summary>One row of the releases table.</summary>
public sealed record ReleaseRow(string Name, string Build, string Support, Brush SupportBrush, string Note, Brush Highlight);

/// <summary>
/// The Patcher page: whether aftermarket styles can load here, and one button that sets SecureUxTheme 4 up (removing
/// version 3 first when it is there). Everything runs inside the app; Windows only shows its administrator prompt.
/// </summary>
public partial class PatcherPage : UserControl
{
    /// <summary>Raised when the patcher state may have changed.</summary>
    public event Action? Changed;

    /// <summary>The last release SecureUxTheme lists as supported.</summary>
    const string LastTested = "24H2";

    enum Next { Install, Upgrade, Restart, None }
    Next next;

    public PatcherPage()
    {
        InitializeComponent();
        Refresh();
    }

    public void Refresh()
    {
        var p = App.Patcher;
        var sys = App.Machine;
        var pending = App.Settings.RestartPending;
        string glyph, color, title, body;

        if (pending)
        {
            (glyph, color, title, next) = ("", "#60CDFF", "Restart to finish", Next.Restart);
            body = "SecureUxTheme 4 is installed. It starts working the next time Windows starts. Your themes stay as they are.";
        }
        else switch (p.Kind)
        {
            case PatcherKind.SecureUxTheme:
                (glyph, color, title, next) = ("", "#6CCB5F", $"SecureUxTheme {p.Version} is installed and working", Next.None);
                body = "It runs inside Windows itself: Windows loads it with full rights each time it starts, so there is no app to open " +
                       "and nothing to run as administrator. Apply aftermarket styles from the Library.";
                // Live proof: Windows only draws an aftermarket style when the patcher is working.
                if (ThemeApplier.LoadedStyle() is { } loaded && !ThemeFile.IsWindowsStyle(loaded))
                    body += $"\n\nWorking now: Windows is drawing {System.IO.Path.GetFileNameWithoutExtension(loaded)}, an aftermarket style it would refuse without SecureUxTheme.";
                else
                    body += "\n\nWindows is using its own style right now. Apply an aftermarket theme to see SecureUxTheme at work.";
                break;
            case PatcherKind.SecureUxThemeLegacy:
                (glyph, color, title, next) = ("", "#FCE100", "An older SecureUxTheme is installed", Next.Upgrade);
                body = "Version 3 works, but version 4 is the current one. Upgrade removes version 3 and installs version 4 for you, " +
                       "then asks you to restart once. Your themes stay installed.";
                break;
            case PatcherKind.Other:
                (glyph, color, title, next) = ("", "#6CCB5F", $"{p.Name} is installed", Next.None);
                body = "Aftermarket styles should load on this PC. Don't install a second patcher alongside it.";
                break;
            default:
                (glyph, color, title, next) = ("", "#FF99A4", "SecureUxTheme is not installed", Next.Install);
                body = "Install it to use aftermarket styles. It changes no system files and works with Secure Boot. " +
                       "Theme Exchange installs it for you; then restart once.";
                break;
        }
        if (sys.Release is { } r && r.Build > WindowsRelease.ForName(LastTested)!.Build && next is Next.Install or Next.Upgrade)
            body += $"\n\nThis PC runs {sys.DisplayVersion ?? r.Name}, newer than SecureUxTheme's tested releases ({LastTested} and older): it should work, but it is untested.";

        StatusIcon.Text = glyph;
        StatusIcon.Foreground = Ui.Brush(color);
        StatusIconBg.Background = Ui.Brush("#22" + color[1..]);
        StatusTitle.Text = title;
        StatusBody.Text = body;
        MainButton.Content = next switch
        {
            Next.Install => "Install SecureUxTheme",
            Next.Upgrade => "Upgrade to version 4",
            Next.Restart => "Restart now",
            _ => "",
        };
        MainButton.Visibility = next == Next.None ? Visibility.Collapsed : Visibility.Visible;

        var tested = WindowsRelease.ForName(LastTested)!.Build;
        Releases.ItemsSource = WindowsRelease.All.Select(rel =>
        {
            var current = sys.Release?.Name == rel.Name;
            var ok = rel.Build <= tested;
            var family = string.Join(" and ", WindowsRelease.All.Where(o => o.Family == rel.Family).Select(o => o.Name));
            var note = (current ? "This PC. " : "")
                + (family.Contains(" and ") ? $"Styles for {family} are interchangeable."
                   : rel == WindowsRelease.All[^1] ? "Newest: few packs have a version for it yet; Import falls back to the closest older one."
                   : "Needs styles made for it.");
            return new ReleaseRow(rel.Name, $"Build {rel.Build}", ok ? "Supported" : "Untested", Ui.Brush(ok ? "#6CCB5F" : "#FCE100"), note,
                current ? Ui.Brush("#14FFFFFF") : Brushes.Transparent);
        }).ToList();
    }

    async void Main_Click(object sender, RoutedEventArgs e)
    {
        if (next == Next.Restart) { Restart(); return; }
        if (next is not (Next.Install or Next.Upgrade)) return;

        Busy(true, next == Next.Upgrade ? "Removing version 3 and installing version 4… This takes about a minute." : "Installing SecureUxTheme… This takes about a minute.");
        Status.Text = "";
        var result = await ThemeActions.SetupAndRecordAsync();
        Busy(false, "");
        if (!result.Ok) Status.Text = result.Message;
        Refresh();
    }

    void Busy(bool on, string text)
    {
        Working.Visibility = on ? Visibility.Visible : Visibility.Collapsed;
        Actions.Visibility = on ? Visibility.Collapsed : Visibility.Visible;
        WorkingText.Text = text;
    }

    void Restart()
    {
        var r = MessageBox.Show(Window.GetWindow(this), "Restart Windows now? Save your work in other apps first.",
            "Restart", MessageBoxButton.OKCancel, MessageBoxImage.Question);
        if (r != MessageBoxResult.OK) return;
        Status.Text = ThemeActions.Restart();
    }

    void GitHub_Click(object sender, RoutedEventArgs e) => ThemeActions.OpenUrl(Patcher.Repo);
    void Wiki_Click(object sender, RoutedEventArgs e) => ThemeActions.OpenUrl(Patcher.Repo + "/wiki");

    void Recheck_Click(object sender, RoutedEventArgs e)
    {
        App.Patcher = Patcher.Detect();
        Refresh();
        Changed?.Invoke();
        Status.Text = "Checked.";
    }
}
