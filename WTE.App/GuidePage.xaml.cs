using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WTE.App;

/// <summary>In-app instructions: using themes, getting new ones, and making and sharing your own.</summary>
public partial class GuidePage : UserControl
{
    /// <summary>Asks the window to show a page ("Library", "Discover", "Create", "Patcher").</summary>
    public event Action<string>? Go;

    public GuidePage() => InitializeComponent();

    void Toc_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (Toc.SelectedItem is not ListBoxItem { Tag: string name } || FindName(name) is not FrameworkElement section) return;
        // Scroll so the section is at the top.
        var y = section.TransformToAncestor((Visual)Scroll.Content).Transform(new Point(0, 0)).Y;
        Scroll.ScrollToVerticalOffset(y);
    }

    void Go_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string page }) Go?.Invoke(page);
    }

    void Link_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url }) ThemeActions.OpenUrl(url);
    }
}
