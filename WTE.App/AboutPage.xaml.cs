using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using WTE.Core;

namespace WTE.App;

/// <summary>
/// About: every credit in one place. What the app is built on, the sites and tools it works with, and the credits of each
/// theme on this PC, from its card and from its author's instructions. Every link opens in the app.
/// </summary>
public partial class AboutPage : UserControl
{
    public AboutPage()
    {
        InitializeComponent();
        var v = Assembly.GetExecutingAssembly().GetName().Version;
        Version.Text = $"Version {v?.ToString(3) ?? "1.0.0"}  ·  for Windows 11 21H2 to 26H2";
        UninstallButton.Visibility = AppSetup.IsInstalled ? Visibility.Visible : Visibility.Collapsed;
    }

    /// <summary>The same as Settings › Apps › Uninstall: undo, check Windows' files, then remove the app.</summary>
    void Uninstall_Click(object sender, RoutedEventArgs e)
    {
        var w = new RestoreWindow(uninstalling: true) { Owner = Window.GetWindow(this) };
        w.ShowDialog();
        if (!w.Done) return;
        AppSetup.Uninstall();
        if (w.NeedsRestart) ThemeActions.AskRestart(Window.GetWindow(this), "SecureUxTheme was removed. Windows needs a restart to finish.");
        Application.Current.Shutdown();
    }

    /// <summary>Rebuilds the page with the themes now in the library.</summary>
    public void Show(IReadOnlyList<FamilyCard> library)
    {
        Sections.Children.Clear();

        Section("Built on", "The parts that do the heavy lifting.");
        Row("SecureUxTheme", "namazso", "https://github.com/namazso/SecureUxTheme", "LGPL-2.1",
            "Lets Windows load themes that are not signed by Microsoft, safely and without patching system files. Theme Exchange sets it up and uses it to apply every aftermarket theme.");
        Row("SharpCompress", "Adam Hathcock and contributors", "https://github.com/adamhathcock/sharpcompress", "MIT",
            "Opens the .7z and .rar packs themes come in.");
        Row("WebView2", "Microsoft", "https://developer.microsoft.com/microsoft-edge/webview2/", "Microsoft software license",
            "The browser inside Discover.");
        Row(".NET and WPF", "Microsoft and the .NET community", "https://github.com/dotnet/wpf", "MIT", "What the app is written in, with its Fluent look.");
        Row("Segoe Fluent Icons", "Microsoft", "https://learn.microsoft.com/windows/apps/design/style/segoe-fluent-icons-font", "Part of Windows",
            "The icons in the app.");

        Section("Where themes come from", "Discover searches these sites, and links every result to its author's own page.");
        Row("DeviantArt", "its artists", "https://www.deviantart.com/tag/windows11theme", null,
            "Where most Windows theme authors publish. Downloads made here are credited to the post they came from.");
        Row("GitHub", "GitHub and the authors of open-source styles", "https://github.com/topics/msstyles", null,
            "Searched with GitHub's public API; Get installs a repository's latest release.");
        Row("Wallhaven", "Wallhaven and its uploaders", "https://wallhaven.cc", null,
            "Safe-for-work wallpapers, searched with Wallhaven's public API.");
        Row("Google Fonts", "Google and the font designers", "https://fonts.google.com", "SIL Open Font License",
            "Free fonts that themes use, installed from Google Fonts' repository on GitHub.");
        Row("winget", "Microsoft", "https://learn.microsoft.com/windows/package-manager/", "MIT",
            "Windows' package manager: installs the tools themes recommend, from each maker's own installer.");

        Section("Tools themes are made to pair with", "Installed when a theme's instructions recommend them and you choose to.");
        foreach (var c in Companions.All)
            Row(c.Name, c.Author, c.Page, c.License, c.What + (CompanionInstaller.IsInstalled(c) ? ". Installed on this PC." : "."));
        foreach (var f in Companions.Fonts.DistinctBy(f => f.Author))
            Row("Geist and Geist Mono", f.Author, "https://github.com/vercel/geist-font", "SIL Open Font License", "Fonts used by many themes.");

        // The themes on this PC: their author, and everyone their instructions thank.
        var credited = library.Where(c => c.Credit is not null || ReadmeStore.Text(c.Key) is not null).ToList();
        Section("Themes on this PC",
            credited.Count == 0 ? "Themes you install show their author and every credit from their instructions here."
                : "Their authors, and everyone their instructions credit.");
        foreach (var card in credited)
        {
            var readme = ReadmeStore.For(card.Key);
            var panel = Card();
            var head = new TextBlock { FontSize = 15, FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap };
            head.Inlines.Add(card.Name);
            if (card.Credit is { } c)
            {
                head.Inlines.Add(new Run("  by ") { Foreground = Muted, FontWeight = FontWeights.Normal });
                head.Inlines.Add(Link(c.Author, c.Url ?? c.AuthorUrl ?? c.ProfileOrSearch));
            }
            panel.Children.Add(head);
            if (readme is not null)
            {
                foreach (var r in readme.Credits)
                {
                    var line = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
                    line.Inlines.Add(new Run(r.Role) { Foreground = Faint });
                    line.Inlines.Add(new Run("   "));
                    if (r.What.Length > 0) line.Inlines.Add(r.Url is not null && r.Author is null ? Link(r.What, r.Url) : new Run(r.What));
                    if (r.Author is not null)
                    {
                        line.Inlines.Add(new Run(r.What.Length > 0 ? " by " : "") { Foreground = Muted });
                        line.Inlines.Add(r.Url is not null ? Link(r.Author, r.Url) : new Run(r.Author));
                    }
                    panel.Children.Add(line);
                }
                if (readme.Tools.Count > 0)
                    panel.Children.Add(new TextBlock
                    {
                        Text = "Pairs with " + string.Join(", ", readme.Tools.Select(t => t.Name)), FontSize = 12, Foreground = Muted,
                        Margin = new Thickness(0, 8, 0, 0), TextWrapping = TextWrapping.Wrap,
                    });
            }
            Sections.Children.Add(panel.Parent as UIElement);
        }

        Section("Privacy", null);
        Sections.Children.Add(new TextBlock
        {
            Text = "Theme Exchange has no account and sends nothing about you. Searches send only the words you type to the sites above; " +
                   "downloads come straight from each author's page.",
            Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12),
        });
    }

    static readonly Brush Muted = Ui.Brush("#A6FFFFFF");
    static readonly Brush Faint = Ui.Brush("#73FFFFFF");

    void Section(string title, string? sub)
    {
        Sections.Children.Add(new TextBlock { Text = title, FontSize = 18, FontWeight = FontWeights.SemiBold, Margin = new Thickness(0, 28, 0, 2) });
        if (sub is not null)
            Sections.Children.Add(new TextBlock { Text = sub, Foreground = Muted, Margin = new Thickness(0, 0, 0, 10), TextWrapping = TextWrapping.Wrap });
    }

    StackPanel Card()
    {
        var inner = new StackPanel();
        _ = new Border
        {
            Style = (Style)FindResource("Panel"), Padding = new Thickness(16, 12, 16, 12), Margin = new Thickness(0, 0, 0, 8), Child = inner,
        };
        return inner;
    }

    void Row(string name, string author, string url, string? license, string what)
    {
        var panel = Card();
        var head = new TextBlock { TextWrapping = TextWrapping.Wrap };
        head.Inlines.Add(Link(name, url, bold: true));
        head.Inlines.Add(new Run($"  by {author}") { Foreground = Muted });
        if (license is not null) head.Inlines.Add(new Run($"  ·  {license}") { Foreground = Faint, FontSize = 12 });
        panel.Children.Add(head);
        panel.Children.Add(new TextBlock { Text = what, FontSize = 12, Foreground = Muted, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 0) });
        Sections.Children.Add(panel.Parent as UIElement);
    }

    static Hyperlink Link(string text, string url, bool bold = false)
    {
        var h = new Hyperlink(new Run(text)) { Foreground = Ui.Brush("#C6B8FF"), TextDecorations = null, ToolTip = url, Cursor = System.Windows.Input.Cursors.Hand };
        if (bold) h.FontWeight = FontWeights.SemiBold;
        h.Click += (_, _) => ThemeActions.OpenUrl(url);
        return h;
    }
}
