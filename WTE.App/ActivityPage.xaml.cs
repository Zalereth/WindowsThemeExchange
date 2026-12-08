using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using WTE.Core;

namespace WTE.App;

/// <summary>
/// Activity: everything Theme Exchange changed, by day. The latest theme change can be undone (the theme before it goes
/// back on), and any theme in the list applied again.
/// </summary>
public partial class ActivityPage : UserControl
{
    /// <summary>A status line for the window (a theme was applied from here).</summary>
    public event Action<string>? Said;

    public ActivityPage()
    {
        InitializeComponent();
        ActivityLog.Added += _ => Dispatcher.BeginInvoke(() => { if (IsVisible) Show(); });
    }

    public void Show()
    {
        List.Children.Clear();
        var entries = ActivityLog.Current.Entries.ToList();
        Empty.Visibility = entries.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        ClearButton.IsEnabled = entries.Count > 0;
        var now = DateTime.Now;
        var current = ThemeApplier.CurrentThemePath();
        // Only the newest theme change can be undone: older ones would put back a look from the middle of the history.
        var latestApplied = entries.FirstOrDefault(e => e.Kind == ActivityKind.Applied);
        string? day = null;
        foreach (var e in entries)
        {
            var heading = ActivityLog.DayOf(e.At, now);
            if (heading != day)
            {
                day = heading;
                List.Children.Add(new TextBlock
                {
                    Text = heading, FontWeight = FontWeights.SemiBold, FontSize = 13, Foreground = (Brush)FindResource("Muted"),
                    Margin = new Thickness(2, List.Children.Count == 0 ? 0 : 18, 0, 8),
                });
            }
            List.Children.Add(Row(e, e == latestApplied, current));
        }
    }

    UIElement Row(ActivityEntry e, bool latest, string? current)
    {
        var (glyph, color) = e.Kind switch
        {
            ActivityKind.Applied => ("", "#A994FF"),
            ActivityKind.Installed => ("", "#6CCB5F"),
            ActivityKind.Removed => ("", "#FF99A4"),
            ActivityKind.Tool => ("", "#60CDFF"),
            _ => ("", "#FCE100"),
        };
        var verb = e.Kind switch
        {
            ActivityKind.Applied => "Applied",
            ActivityKind.Installed => "Installed",
            ActivityKind.Removed => "Removed",
            ActivityKind.Restored => "",
            _ => "",
        };

        var dock = new DockPanel();
        var icon = new Border
        {
            Width = 34, Height = 34, CornerRadius = new CornerRadius(17), Margin = new Thickness(0, 0, 14, 0), VerticalAlignment = VerticalAlignment.Center,
            Background = Ui.Brush("#1AFFFFFF"),
            Child = new TextBlock { Text = glyph, FontFamily = (FontFamily)FindResource("Icons"), FontSize = 15, Foreground = Ui.Brush(color),
                HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
        };
        DockPanel.SetDock(icon, Dock.Left);
        dock.Children.Add(icon);

        var buttons = new StackPanel { Orientation = Orientation.Horizontal, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
        DockPanel.SetDock(buttons, Dock.Right);
        var inUse = e.Theme is { } t && string.Equals(t, current, StringComparison.OrdinalIgnoreCase);
        if (latest && e.CanUndo && inUse)
        {
            var before = SafeName(e.Previous!);
            buttons.Children.Add(Button("", "Undo", $"Put {before} back on", () => _ = Apply(e.Previous!, $"Back to {before}.")));
        }
        if (e.CanApplyAgain && !inUse)
            buttons.Children.Add(Button("", "Apply again", $"Apply {e.Title} again", () => _ = Apply(e.Theme!, null)));
        if (inUse && e.Kind == ActivityKind.Applied)
            buttons.Children.Add(new Border
            {
                Background = Ui.Brush("#1F6CCB5F"), CornerRadius = new CornerRadius(4), Padding = new Thickness(8, 3, 8, 3), Margin = new Thickness(8, 0, 0, 0),
                VerticalAlignment = VerticalAlignment.Center,
                Child = new TextBlock { Text = "In use", FontSize = 12, Foreground = (Brush)FindResource("Good") },
            });
        dock.Children.Add(buttons);

        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center };
        var title = new TextBlock { TextTrimming = TextTrimming.CharacterEllipsis };
        if (verb.Length > 0) title.Inlines.Add(new System.Windows.Documents.Run(verb + " ") { Foreground = (Brush)FindResource("Muted") });
        title.Inlines.Add(new System.Windows.Documents.Run(e.Title) { FontWeight = FontWeights.SemiBold });
        text.Children.Add(title);
        var line = e.At.ToString("t") + (e.Detail is { Length: > 0 } d ? "  ·  " + d : "");
        text.Children.Add(new TextBlock { Text = line, FontSize = 12, Foreground = (Brush)FindResource("Faint"), TextTrimming = TextTrimming.CharacterEllipsis,
            Margin = new Thickness(0, 2, 0, 0), ToolTip = e.Detail });
        dock.Children.Add(text);

        return new Border
        {
            Background = (Brush)FindResource("Card"), BorderBrush = (Brush)FindResource("Stroke"), BorderThickness = new Thickness(1),
            CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 10, 14, 10), Margin = new Thickness(0, 0, 0, 6), Child = dock,
        };
    }

    Button Button(string glyph, string label, string tip, Action act)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal };
        row.Children.Add(new TextBlock { Text = glyph, Style = (Style)FindResource("Icon"), Margin = new Thickness(0, 0, 8, 0) });
        row.Children.Add(new TextBlock { Text = label });
        var b = new Button { Content = row, ToolTip = tip, Margin = new Thickness(8, 0, 0, 0) };
        b.Click += (_, _) => act();
        return b;
    }

    static string SafeName(string path)
    {
        try { return ThemeFile.Load(path).Name; }
        catch (Exception) { return System.IO.Path.GetFileNameWithoutExtension(path); }
    }

    async Task Apply(string path, string? said)
    {
        if (!System.IO.File.Exists(path)) { Status.Text = "That theme is no longer on this PC."; return; }
        ThemeFile theme;
        try { theme = ThemeFile.Load(path); }
        catch (Exception ex) { Status.Text = $"Could not read the theme: {ex.Message}"; return; }
        var msg = await ThemeActions.ApplyAsync(Window.GetWindow(this), theme);
        if (msg is null) return;
        Status.Text = msg.StartsWith("Applied") && said is not null ? said : msg;
        Said?.Invoke(Status.Text);
        Show();
    }

    void Clear_Click(object sender, RoutedEventArgs e)
    {
        if (MessageBox.Show(Window.GetWindow(this), "Clear the activity list? Nothing on this PC changes; only the list is forgotten.",
                "Clear history", MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK) return;
        ActivityLog.Current.Clear();
        Show();
        Status.Text = "History cleared.";
    }
}
