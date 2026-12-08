using System.ComponentModel;
using System.IO;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using WTE.Core;

namespace WTE.App;

/// <summary>
/// The Discover page: one search over every site that has what is being looked for, shown as the app's own cards. A GitHub
/// theme installs with one click (its release is downloaded and imported, credited to its author), a wallpaper goes
/// straight into a new theme, and anything else opens in the app's own browser, where downloads install by themselves.
/// </summary>
public partial class DiscoverPage : UserControl
{
    /// <summary>Raised when a theme pack was downloaded from a result: its file, and who made it. Returns a status line.</summary>
    public event Func<string, Credit?, Task<string>>? GetPack;
    /// <summary>Raised when a wallpaper was downloaded to start a theme with: the file, and its page.</summary>
    public event Action<string, string?>? UsePicture;

    static readonly HttpClient http = ThemeSearchClient.CreateHttp();
    readonly ThemeSearchClient client = new(http, App.Settings.DeviantArtClientId, App.Settings.DeviantArtClientSecret);

    FindKind kind = FindKind.Themes;
    bool entered;
    CancellationTokenSource? searching;

    public BrowserPage BrowserView => Browser;

    public DiscoverPage()
    {
        InitializeComponent();
        SearchBox.TextChanged += (_, _) =>
        {
            SearchHint.Visibility = SearchBox.Text.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
            ClearButton.Visibility = SearchBox.Text.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        };
    }

    /// <summary>Called when the page is shown: the first time, shows the best of each site.</summary>
    public void Enter()
    {
        if (entered) return;
        entered = true;
        Search();
    }

    /// <summary>Shows a page (a theme's page, an author's gallery) in the app's browser.</summary>
    public void Open(string url)
    {
        entered = true;
        ResultsView.Visibility = Visibility.Collapsed;
        BrowserPane.Visibility = Visibility.Visible;
        Browser.Open(url);
    }

    void ShowResults()
    {
        BrowserPane.Visibility = Visibility.Collapsed;
        ResultsView.Visibility = Visibility.Visible;
    }

    async void Search()
    {
        searching?.Cancel();
        var cts = searching = new CancellationTokenSource();
        var q = SearchBox.Text.Trim();
        var k = kind;
        ShowResults();
        Busy.Visibility = Visibility.Visible;
        var names = ThemeSites.For(k).Where(s => s != ThemeSites.DeviantArt || client.HasDeviantArt).Select(s => s.Name).ToList();
        ResultsText.Text = names.Count == 0 ? "" : $"Searching {Join(names)}…";

        FindResults found;
        try { found = await client.SearchAsync(k, q, cts.Token); }
        catch (OperationCanceledException) { return; }
        if (cts.IsCancellationRequested) return;
        Busy.Visibility = Visibility.Collapsed;

        var items = new List<object>();
        // Most Windows themes are on DeviantArt: without its API key, the same search there is one click away, first.
        if (!client.HasDeviantArt) items.Add(SiteCard.DeviantArtFor(k, q));
        var fitFor = k == FindKind.Themes ? App.Machine.Release : null;
        items.AddRange(found.Items.Select(f => new ResultCard(f, k == FindKind.Themes, fitFor)));
        Results.ItemsSource = items;
        ResultsScroll.ScrollToTop();

        var from = Join(found.Searched.Select(s => s.Name).ToList());
        var what = k.ToString().ToLowerInvariant();
        ResultsText.Text = (found.Items.Count, q.Length) switch
        {
            (0, _) when found.Searched.Count == 0 => $"{Capital(what)} are published on DeviantArt: browse them there.",
            (0, 0) => $"Nothing to show from {from} right now.",
            (0, _) => $"Nothing for “{q}” on {from}. DeviantArt has the most: try it there.",
            (var n, 0) => k == FindKind.Wallpapers ? $"Favourite landscapes on {from}" : $"Popular {what} on {from}",
            (var n, _) => $"{n} {(n == 1 ? "result" : "results")} for “{q}” from {from}",
        } + string.Concat(found.Notes.Select(n => "  ·  " + n));

        MoreSites.Children.Clear();
        foreach (var s in ThemeSites.For(k))
        {
            var b = new Button { Content = s.Name, Tag = s, Margin = new Thickness(0, 0, 8, 0), ToolTip = s.About };
            b.Click += (_, _) => Open(ThemeSites.SearchUrl(s, kind, SearchBox.Text));
            MoreSites.Children.Add(b);
        }
        MoreText.Text = q.Length == 0 ? "See everything on" : $"See everything for “{q}” on";
    }

    static string Join(IReadOnlyList<string> names) =>
        names.Count <= 1 ? string.Concat(names) : string.Join(", ", names.Take(names.Count - 1)) + " and " + names[^1];
    static string Capital(string s) => s.Length == 0 ? s : char.ToUpperInvariant(s[0]) + s[1..];

    void Kind_Checked(object sender, RoutedEventArgs e)
    {
        if (sender is not RadioButton { Tag: string k } || SearchHint is null) return;
        kind = Enum.Parse<FindKind>(k);
        SearchHint.Text = kind switch
        {
            FindKind.Themes => "Search themes: “dark”, “aero”, “glass”, an author…",
            FindKind.Cursors => "Search cursors: “mac”, “anime”, “minimal”…",
            FindKind.Icons => "Search icon packs: “fluent”, “papirus”, “retro”…",
            _ => "Search wallpapers: “mountains”, “space”, “abstract”…",
        };
        if (entered) Search();
    }

    void SearchBox_KeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter) return;
        entered = true;
        Search();
    }

    void Clear_Click(object sender, RoutedEventArgs e)
    {
        SearchBox.Text = "";
        SearchBox.Focus();
        Search();
    }

    void BackToResults_Click(object sender, RoutedEventArgs e)
    {
        if (Results.ItemsSource is null) Search(); else ShowResults();
    }

    void Site_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is SiteCard s) { e.Handled = true; Open(s.Url); }
    }

    void Page_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ResultCard c) return;
        e.Handled = true;
        OpenPage(c.Find);
    }

    void OpenPage(Find f)
    {
        // Whatever is downloaded from its page next is credited to its author.
        App.Credits.SetPending(f.Credit, DateTime.Now);
        App.Credits.Save();
        Open(f.Url);
    }

    async void Action_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ResultCard c || c.Working) return;
        var f = c.Find;
        if (f.Action == FindAction.Open) { OpenPage(f); return; }

        c.Working = true;
        try
        {
            if (f.Action == FindAction.Use)
            {
                var name = Path.GetFileName(new Uri(f.File!).AbsolutePath);
                Directory.CreateDirectory(BrowserPage.PictureFolder);
                var file = BrowserPage.Unique(Path.Combine(BrowserPage.PictureFolder, name));
                await Download(c, f.File!, file);
                UsePicture?.Invoke(file, f.Url);
            }
            else
            {
                c.Progress = "Finding…";
                var (url, name) = await client.DownloadFor(f);
                Directory.CreateDirectory(BrowserPage.DownloadFolder);
                var file = BrowserPage.Unique(Path.Combine(BrowserPage.DownloadFolder, name));
                await Download(c, url, file);
                c.Progress = "Installing…";
                if (GetPack is not null) await GetPack(file, f.Credit);
            }
        }
        catch (Exception ex)
        {
            MessageBox.Show(Window.GetWindow(this),
                $"{f.Title} could not be downloaded ({ex.Message}).\n\nIts page opens instead, so you can get it from there.",
                "Download", MessageBoxButton.OK, MessageBoxImage.Warning);
            OpenPage(f);
        }
        finally { c.Working = false; }
    }

    async Task Download(ResultCard c, string url, string file)
    {
        c.Progress = "0%";
        var progress = new Progress<double>(p => c.Progress = $"{p:0%}");
        try { await client.DownloadAsync(url, file, progress); }
        catch { try { File.Delete(file); } catch (Exception) { } throw; }
    }
}

/// <summary>One search result as a card.</summary>
public sealed class ResultCard : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public Find Find { get; }
    readonly (string Text, bool Good)? fit;

    public ResultCard(Find find, bool showFit, WindowsRelease? running)
    {
        Find = find;
        fit = showFit ? ThemeSearch.FitTag(find, running) : null;
        LoadThumb();
    }

    ImageSource? thumb, avatar;
    public ImageSource? Thumb { get => thumb; private set { thumb = value; Changed(null); } }
    /// <summary>The author's picture, when the preview could not be loaded.</summary>
    public ImageSource? Avatar { get => avatar; private set { avatar = value; Changed(null); } }
    public Visibility AvatarVisibility => thumb is null && avatar is not null ? Visibility.Visible : Visibility.Collapsed;
    public Visibility PlaceholderVisibility => thumb is null && avatar is null ? Visibility.Visible : Visibility.Collapsed;

    async void LoadThumb()
    {
        // GitHub's own card is the same white box for every repository: its README's first screenshot shows the theme.
        var url = Find.Site == "GitHub" && Find.Repo is { } repo ? await WebThumbs.ReadmeShotAsync(repo) : Find.Thumb;
        Thumb = await WebThumbs.LoadAsync(url, 520);
        if (thumb is null && Find.Avatar is not null) Avatar = await WebThumbs.LoadAsync(Find.Avatar, 128);
    }

    public Brush SiteBrush => Find.Site switch
    {
        "DeviantArt" => Ui.Brush("#05CC47"),
        "GitHub" => Ui.Brush("#E6EDF3"),
        _ => Ui.Brush("#A994FF"),
    };

    public string ByText => Find.Site == "Wallhaven" ? "Safe-for-work wallpaper on Wallhaven" : $"by {Find.Author}";
    public Visibility BlurbVisibility => string.IsNullOrWhiteSpace(Find.Blurb) ? Visibility.Collapsed : Visibility.Visible;

    public string? FitText => fit?.Text;
    public Visibility FitVisibility => fit is null ? Visibility.Collapsed : Visibility.Visible;
    public Brush FitBackground => Ui.Brush(fit is { Good: true } ? "#E6107C10" : "#E68A5A00");

    public Visibility ScoreVisibility => Find.Score is > 0 ? Visibility.Visible : Visibility.Collapsed;
    public string ScoreText => Find.Score is { } n ? n >= 1000 ? $"{n / 1000.0:0.#}k" : n.ToString() : "";
    public string ScoreGlyph => Find.Site == "GitHub" ? "" : "";
    public string ScoreTip => Find.Site == "GitHub" ? "Stars on GitHub" : $"Favourites on {Find.Site}";

    public string PageTip => $"Open its page on {Find.Site}";
    public Visibility SecondaryPageVisibility => Find.Action == FindAction.Open ? Visibility.Collapsed : Visibility.Visible;

    public string ActionTip => Find.Action switch
    {
        FindAction.Get => $"Download it and add it to your library, credited to {Find.Author}",
        FindAction.Use => "Download it and start a new theme with it",
        _ => $"See it on {Find.Site}. Download it there: it installs by itself, credited to {Find.Author}",
    };
    public string ActionGlyph => Find.Action switch { FindAction.Get => "", FindAction.Use => "", _ => "" };

    bool working;
    public bool Working { get => working; set { working = value; if (!value) progress = null; Changed(null); } }

    string? progress;
    public string? Progress { get => progress; set { progress = value; Changed(nameof(ActionText)); } }

    public string ActionText => progress ?? Find.Action switch { FindAction.Get => "Get", FindAction.Use => "Use", _ => "View" };

    void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A site whose results are seen in the app's browser, as a card among the results.</summary>
public sealed record SiteCard(ThemeSite Site, string Headline, string Body, string ButtonText, string Url)
{
    public double Height => 262;

    public static SiteCard DeviantArtFor(FindKind kind, string query)
    {
        var what = kind switch
        {
            FindKind.Themes => "Windows themes",
            FindKind.Cursors => "cursor sets",
            FindKind.Icons => "icon packs",
            _ => "wallpapers",
        };
        var url = ThemeSites.SearchUrl(ThemeSites.DeviantArt, kind, query);
        return query.Length == 0
            ? new(ThemeSites.DeviantArt, $"Most {what} are on DeviantArt",
                "Browse them here in the app. Downloads install by themselves and are credited to their author.",
                "Browse DeviantArt", url)
            : new(ThemeSites.DeviantArt, $"“{query}” on DeviantArt",
                $"Where most {what} are published. Downloads install by themselves and are credited to their author.",
                "Search DeviantArt", url);
    }
}
