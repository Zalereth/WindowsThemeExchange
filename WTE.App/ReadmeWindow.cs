using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace WTE.App;

/// <summary>A theme's own instructions, as its author wrote them, inside the app.</summary>
public sealed class ReadmeWindow : Window
{
    public ReadmeWindow(string theme, string text)
    {
        Title = $"{theme}: instructions";
        Width = 720;
        Height = 640;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        FontFamily = new FontFamily("Segoe UI Variable Text, Segoe UI");
        var close = new Button { Content = "Close", HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 14, 0, 0), IsCancel = true };
        close.Click += (_, _) => Close();
        var panel = new DockPanel { Margin = new Thickness(24, 20, 24, 20) };
        DockPanel.SetDock(close, Dock.Bottom);
        panel.Children.Add(close);
        panel.Children.Add(new TextBox
        {
            Text = text, IsReadOnly = true, TextWrapping = TextWrapping.Wrap, AcceptsReturn = true,
            VerticalScrollBarVisibility = ScrollBarVisibility.Auto, FontFamily = new FontFamily("Cascadia Mono, Consolas"), FontSize = 13,
            Padding = new Thickness(12),
        });
        Content = panel;
    }
}
