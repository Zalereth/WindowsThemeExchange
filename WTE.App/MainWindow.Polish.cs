using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WTE.App;

/// <summary>
/// The window's manners: it opens where it was left, on the page it was left on, answers the usual shortcuts,
/// eases between pages, and says what happened on any page (the status line is only on Library).
/// </summary>
public partial class MainWindow
{
    static readonly string[] PageNames = ["library", "discover", "toolkit", "look", "create", "activity", "settings"];
    RadioButton[] MainPages => [NavLibrary, NavDiscover, NavToolkit, NavLook, NavCreate, NavActivity, NavSettings];

    /// <summary>Set while the status line only shows counts or "Looking…": not news worth a notice.</summary>
    bool counting;
    DispatcherTimer? toastTimer;
    int toastShown;

    void SetUpPolish()
    {
        PlaceWindow();
        Closing += (_, _) => RememberWindow();
        // Maximized, a window drawn to its edges reaches past the screen by its resize frame: keep everything on screen.
        StateChanged += (_, _) => FitMaximized();
        SourceInitialized += (_, _) => FitMaximized();
        PreviewKeyDown += Shortcut;
        SetUpUpdates();
        DependencyPropertyDescriptor.FromProperty(TextBlock.TextProperty, typeof(TextBlock))
            .AddValueChanged(Status, (_, _) => Notify(Status.Text));
    }

    // ---- Where the window opens ----

    void PlaceWindow()
    {
        var s = App.Settings;
        if (s.WindowBounds is [var left, var top, var width, var height] && width >= MinWidth && height >= MinHeight)
        {
            var saved = new Rect(left, top, width, height);
            var screens = new Rect(SystemParameters.VirtualScreenLeft, SystemParameters.VirtualScreenTop,
                SystemParameters.VirtualScreenWidth, SystemParameters.VirtualScreenHeight);
            var seen = Rect.Intersect(saved, screens);
            // Only where enough of it can still be seen and grabbed: a monitor may have gone since.
            if (!seen.IsEmpty && seen.Width >= 240 && seen.Height >= 160 && top >= screens.Top)
            {
                WindowStartupLocation = WindowStartupLocation.Manual;
                Left = left; Top = top; Width = width; Height = height;
            }
        }
        if (s.WindowMaximized) WindowState = WindowState.Maximized;
    }

    void RememberWindow()
    {
        var s = App.Settings;
        var r = WindowState == WindowState.Normal ? new Rect(Left, Top, Width, Height) : RestoreBounds;
        if (!r.IsEmpty && r.Width > 0) s.WindowBounds = [r.Left, r.Top, r.Width, r.Height];
        s.WindowMaximized = WindowState == WindowState.Maximized;
        var at = Array.FindIndex(MainPages, p => p.IsChecked == true);
        if (at >= 0) s.LastPage = PageNames[at];
        try { s.Save(); } catch (Exception) { }
    }

    /// <summary>The page asked for ("discover" after the walkthrough), or the one the app was left on.</summary>
    public void StartOn(string? page)
    {
        var at = Array.IndexOf(PageNames, (page ?? (App.Settings.ReopenLastPage ? App.Settings.LastPage : null))?.ToLowerInvariant());
        if (at >= 0) MainPages[at].IsChecked = true;
    }

    [System.Runtime.InteropServices.DllImport("user32.dll")] static extern int GetSystemMetricsForDpi(int index, uint dpi);

    void FitMaximized()
    {
        if (WindowState != WindowState.Maximized) { Root.Margin = new Thickness(0); return; }
        var dpi = VisualTreeHelper.GetDpi(this);
        var px = GetSystemMetricsForDpi(32, (uint)dpi.PixelsPerInchX) + GetSystemMetricsForDpi(92, (uint)dpi.PixelsPerInchX); // SM_CXSIZEFRAME + SM_CXPADDEDBORDER
        var edge = px / dpi.DpiScaleX;
        Root.Margin = new Thickness(edge, edge, edge, edge);
    }

    // ---- Shortcuts ----

    void Shortcut(object sender, KeyEventArgs e)
    {
        var key = e.Key == Key.System ? e.SystemKey : e.Key;
        var mods = Keyboard.Modifiers;
        if (mods == ModifierKeys.Control && key is >= Key.D1 and <= Key.D5)
            MainPages[key - Key.D1].IsChecked = true;
        else if (mods == ModifierKeys.Control && key == Key.F)
        {
            if (NavDiscover.IsChecked == true && DiscoverPage.SearchBox.IsVisible)
            {
                DiscoverPage.SearchBox.Focus();
                DiscoverPage.SearchBox.SelectAll();
            }
            else
            {
                NavLibrary.IsChecked = true;
                Dispatcher.BeginInvoke(() => { Search.Focus(); Search.SelectAll(); }, DispatcherPriority.Input);
            }
        }
        else if (mods == ModifierKeys.Control && key == Key.O) ImportFile_Click(this, e);
        else if (mods == (ModifierKeys.Control | ModifierKeys.Shift) && key == Key.O) ImportFolder_Click(this, e);
        else if (mods == ModifierKeys.None && key == Key.F5 && NavLibrary.IsChecked == true) _ = Load();
        else if (mods == ModifierKeys.None && key == Key.F1) NavGuide.IsChecked = true;
        else if (mods == ModifierKeys.Control && key == Key.OemComma) NavSettings.IsChecked = true;
        else if (mods == ModifierKeys.Control && key == Key.H) NavActivity.IsChecked = true;
        else if (mods == ModifierKeys.None && key == Key.Escape && Search.IsKeyboardFocusWithin && Search.Text.Length > 0) Search.Clear();
        else return;
        e.Handled = true;
    }

    void LibraryMore_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { ContextMenu: { } menu } b) return;
        menu.PlacementTarget = b;
        // Under the button, right edges lined up, so the menu stays inside the window.
        menu.Placement = System.Windows.Controls.Primitives.PlacementMode.Custom;
        menu.CustomPopupPlacementCallback = (popup, target, _) =>
            [new System.Windows.Controls.Primitives.CustomPopupPlacement(new Point(target.Width - popup.Width, target.Height + 4),
                System.Windows.Controls.Primitives.PopupPrimaryAxis.Horizontal)];
        menu.IsOpen = true;
    }

    void Reload_Click(object sender, RoutedEventArgs e) => _ = Load();

    // ---- Between pages ----

    /// <summary>The page just opened eases in, unless Windows is set to show fewer animations.</summary>
    void EaseIn(FrameworkElement page)
    {
        if (!SystemParameters.ClientAreaAnimation || !App.Settings.Animations || !IsLoaded) return;
        var time = TimeSpan.FromMilliseconds(190);
        var ease = new CubicEase { EasingMode = EasingMode.EaseOut };
        page.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, time) { EasingFunction = ease });
        // The browser on Discover is a window of its own and does not move with a transform.
        if (page == DiscoverPage) return;
        var slide = new TranslateTransform(0, 10);
        page.RenderTransform = slide;
        slide.BeginAnimation(TranslateTransform.YProperty, new DoubleAnimation(10, 0, time) { EasingFunction = ease });
    }

    FrameworkElement? PageOf(object nav) =>
        nav == NavLibrary ? LibraryPage : nav == NavDiscover ? DiscoverPage : nav == NavToolkit ? ToolkitPage
        : nav == NavLook ? LookPage : nav == NavCreate ? CreatePage : nav == NavPatcher ? PatcherPage
        : nav == NavGuide ? GuidePage : nav == NavAbout ? AboutPage : nav == NavActivity ? ActivityPage : nav == NavSettings ? SettingsPage : null;

    // ---- Updates of the app itself ----

    void SetUpUpdates()
    {
        Updater.Changed += ShowUpdate;
        ShowUpdate();
        Loaded += async (_, _) =>
        {
            if (Updater.JustUpdated)
                Notify($"Theme Exchange was updated to version {WTE.Core.AppUpdate.Current}.", always: true);
            // After everything else at start: the library comes first.
            await System.Threading.Tasks.Task.Delay(TimeSpan.FromSeconds(8));
            if (await Updater.DailyAsync() is { } said) Notify(said, always: true);
        };
    }

    void ShowUpdate()
    {
        UpdateButton.Visibility = Updater.Available is null ? Visibility.Collapsed : Visibility.Visible;
        if (Updater.Available is { } r)
        {
            UpdateText.Text = $"Update to {r.Version}";
            UpdateButton.ToolTip = $"Theme Exchange {r.Version} is ready. You have {WTE.Core.AppUpdate.Current}.";
        }
    }

    async void Update_Click(object sender, RoutedEventArgs e)
    {
        UpdateButton.IsEnabled = false;
        try
        {
            var problem = await Updater.InstallAsync(this, s => { WorkingBar.Visibility = Visibility.Visible; WorkingText.Text = s; });
            if (problem is not null) Notify(problem, always: true);
        }
        finally
        {
            WorkingBar.Visibility = Visibility.Collapsed;
            UpdateButton.IsEnabled = true;
        }
    }

    // ---- Notices ----

    /// <summary>
    /// Says a status message on pages that have no status line. With <paramref name="always"/>, on Library too
    /// (a problem worth more than the status line).
    /// </summary>
    public void Notify(string? text, bool always = false)
    {
        if (string.IsNullOrWhiteSpace(text) || !IsLoaded) return;
        if (!always && (counting || NavLibrary.IsChecked == true || !App.Settings.Notices)) return;
        ToastText.Text = text;
        Toast.Visibility = Visibility.Visible;
        Toast.BeginAnimation(OpacityProperty, new DoubleAnimation(0, 1, TimeSpan.FromMilliseconds(160)));
        var shown = ++toastShown;
        toastTimer?.Stop();
        toastTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(Math.Clamp(3 + text.Length / 20.0, 4, 12)) };
        toastTimer.Tick += (_, _) => { if (shown == toastShown) HideToast(); };
        toastTimer.Start();
    }

    void HideToast()
    {
        toastTimer?.Stop();
        if (Toast.Visibility != Visibility.Visible) return;
        var shown = toastShown;
        var fade = new DoubleAnimation(0, TimeSpan.FromMilliseconds(200));
        fade.Completed += (_, _) => { if (shown == toastShown) Toast.Visibility = Visibility.Collapsed; };
        Toast.BeginAnimation(OpacityProperty, fade);
    }

    void Toast_Click(object sender, MouseButtonEventArgs e) => HideToast();
}
