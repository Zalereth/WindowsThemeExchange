using System.IO;
using System.Windows;
using System.Windows.Controls;
using Microsoft.Web.WebView2.Core;
using Microsoft.Web.WebView2.Wpf;
using WTE.Core;

namespace WTE.App;

/// <summary>
/// The app's own browser. It is a full browser that stays signed in, so comments, favourites and follows work. Sign-in
/// pop-ups open in a small window of this app, other apps are never launched, and a theme pack downloaded here is
/// installed straight away, credited to the page it came from.
/// </summary>
public partial class BrowserPage : UserControl
{
    /// <summary>Raised when a theme pack finished downloading: its file, and the page it came from. Returns a status line.</summary>
    public event Func<string, Credit?, Task<string>>? Downloaded;
    /// <summary>Raised by the bar's "Open Library" button.</summary>
    public event Action? OpenLibrary;
    /// <summary>Raised by "Use in a new theme" after a picture was downloaded: the file, and the page it came from.</summary>
    public event Action<string, string?>? UsePicture;

    static readonly string[] PictureTypes = [".jpg", ".jpeg", ".png", ".webp", ".bmp"];
    /// <summary>Where downloaded wallpapers are kept.</summary>
    public static string PictureFolder => Path.Combine(Settings.Folder, "Wallpapers");
    string? lastPicture, lastPictureSource;

    internal static string DownloadFolder => Path.Combine(Settings.Folder, "Downloads");
    static Task<CoreWebView2Environment>? environment;

    /// <summary>One browser profile for the whole app (sign-ins are shared with pop-ups).</summary>
    public static Task<CoreWebView2Environment> Environment =>
        environment ??= CoreWebView2Environment.CreateAsync(null, Path.Combine(Settings.Folder, "Browser"));

    Task? init;
    string? wantUrl;

    public BrowserPage() => InitializeComponent();

    Task Init() => init ??= InitCore();

    async Task InitCore()
    {
        try { await Web.EnsureCoreWebView2Async(await Environment); }
        catch (Exception ex)
        {
            LoadError.Text = $"The built-in browser could not start ({ex.Message}). It needs the Microsoft Edge WebView2 runtime, which Windows 11 includes.";
            LoadError.Visibility = Visibility.Visible;
            return;
        }
        var core = Web.CoreWebView2;
        core.Settings.IsStatusBarEnabled = false;
        core.NewWindowRequested += OnNewWindow;
        core.LaunchingExternalUriScheme += (_, e) => e.Cancel = true; // never start another app
        core.SourceChanged += (_, _) => { ShowAddress(); ShowArtBar(); };
        core.NavigationCompleted += (_, _) => ShowArtBar();
        core.DocumentTitleChanged += (_, _) => ShowArtBar();
        core.HistoryChanged += (_, _) => ShowAddress();
        core.DownloadStarting += OnDownloadStarting;
    }

    /// <summary>Shows a page.</summary>
    public async void Open(string url)
    {
        wantUrl = url;
        Address.Text = url;
        await Init();
        if (Web.CoreWebView2 is null || wantUrl != url) return;
        Web.CoreWebView2.Navigate(url);
    }

    void ShowAddress()
    {
        Address.Text = Web.Source?.ToString() ?? "";
        BackButton.IsEnabled = Web.CanGoBack;
        ForwardButton.IsEnabled = Web.CanGoForward;
    }

    /// <summary>
    /// Sign-in pop-ups ("Sign in with Google") need a real second window that can talk back to the page: give them one,
    /// inside this app. Other "open in new window" links load here.
    /// </summary>
    async void OnNewWindow(object? sender, CoreWebView2NewWindowRequestedEventArgs e)
    {
        if (!e.IsUserInitiated || e.WindowFeatures.HasSize || e.WindowFeatures.HasPosition)
        {
            var deferral = e.GetDeferral();
            try
            {
                var popup = new PopupWindow { Owner = Window.GetWindow(this) };
                popup.Show();
                await popup.Ready;
                e.NewWindow = popup.Web.CoreWebView2;
                e.Handled = true;
            }
            finally { deferral.Complete(); }
            return;
        }
        e.Handled = true;
        Web.CoreWebView2.Navigate(e.Uri);
    }

    void OnDownloadStarting(object? sender, CoreWebView2DownloadStartingEventArgs e)
    {
        var name = Path.GetFileName(e.ResultFilePath);
        if (PictureTypes.Contains(Path.GetExtension(name).ToLowerInvariant()))
        {
            DownloadPicture(e, name);
            return;
        }
        if (!ThemePack.IsArchive(name) && !ThemePack.IsWindowsPack(name))
        {
            e.Cancel = true;
            ShowBar("", $"{name} is not a theme pack or a picture, so it was not downloaded. Theme Exchange takes .zip, .7z, .rar and .themepack files, and pictures.", null, false);
            return;
        }
        // The post the download was started from gets the credit.
        var credit = Credit.FromPage(Web.Source?.ToString(), Web.CoreWebView2.DocumentTitle)
                     ?? App.Credits.RecentPending(DateTime.Now);
        Directory.CreateDirectory(DownloadFolder);
        e.ResultFilePath = Unique(Path.Combine(DownloadFolder, name));
        e.Handled = true; // no browser download panel
        var op = e.DownloadOperation;
        ShowBar("", $"Downloading {name}…", 0, false);
        op.BytesReceivedChanged += (_, _) =>
        {
            if (op.TotalBytesToReceive is { } total && total > 0) DownloadProgress.Value = 100.0 * op.BytesReceived / total;
        };
        op.StateChanged += async (_, _) =>
        {
            if (op.State == CoreWebView2DownloadState.Interrupted) { ShowBar("", $"The download of {name} stopped ({op.InterruptReason}).", null, false); return; }
            if (op.State != CoreWebView2DownloadState.Completed) return;
            ShowBar("", $"Downloaded {name}. Installing…", null, false);
            var message = Downloaded is null ? "" : await Downloaded(op.ResultFilePath, credit);
            ShowBar("", message, null, true);
        };
    }

    // ---- Thank the artist: favourite, then download ----

    /// <summary>Finds DeviantArt's own buttons by what they say (their markup changes, their words rarely do).</summary>
    const string FindButtons = """
        const vis = e => e && e.offsetParent !== null;
        const say = e => ((e.getAttribute('aria-label') || '') + ' ' + (e.getAttribute('title') || '') + ' ' + (e.innerText || '')).trim().toLowerCase();
        const all = Array.from(document.querySelectorAll('button, a, [role=button]')).filter(vis);
        // Buttons only: the site's header also has a "Favourites" link to the user's own gallery.
        const buttons = all.filter(e => e.tagName === 'BUTTON' || e.getAttribute('role') === 'button');
        const faved = buttons.find(e => /^(remove from favou?rites|favou?rited|unfavou?rite)$/.test(say(e))
            || (/^(add to favou?rites|favou?rite)$/.test(say(e)) && e.getAttribute('aria-pressed') === 'true'));
        const fav = buttons.find(e => /^(add to favou?rites|favou?rite)$/.test(say(e)) && e.getAttribute('aria-pressed') !== 'true');
        const dl = all.find(e => e.getAttribute('data-hook') === 'download_button' || /^download(\s+[\d.,]+\s*[kmg]b)?$/.test(say(e)));
        """;

    Credit? art;

    async void ShowArtBar()
    {
        art = Credit.FromDeviantArtPage(Web.Source?.ToString(), Web.CoreWebView2?.DocumentTitle);
        if (art is null) { ArtBar.Visibility = Visibility.Collapsed; return; }
        ArtBar.Visibility = Visibility.Visible;
        ArtTitle.Text = $"{art.Title} by {art.Author}";
        ArtHint.Text = $"Downloads here install by themselves. A favourite is the easiest way to thank {art.Author} for it.";
        FavText.Text = "Favourite & download";
        // The page builds its buttons after it loads: look a few times.
        for (int i = 0; i < 4; i++)
        {
            var state = await Script(FindButtons + "return faved ? 'faved' : fav ? 'fav' : 'none';");
            if (state == "faved") { FavText.Text = "Favourited · Download"; ArtHint.Text = $"You favourited this. Thank you for supporting {art.Author}."; return; }
            if (state == "fav") return;
            await Task.Delay(1000);
        }
    }

    async void FavDownload_Click(object sender, RoutedEventArgs e)
    {
        if (art is null) return;
        App.Credits.SetPending(art, DateTime.Now);
        App.Credits.Save();
        var state = await Script(FindButtons + "if (faved) return 'already'; if (!fav) return 'missing'; fav.click(); return 'clicked';");
        if (state == "clicked")
        {
            await Task.Delay(1500);
            // Signed out, DeviantArt asks to sign in instead of favouriting: let that happen first.
            var after = await Script(FindButtons + "return faved ? 'faved' : 'not';");
            if (after != "faved")
            {
                ShowBar("\uE77B", "Sign in to DeviantArt on this page to favourite it, then press Favourite & download again.", null, false);
                return;
            }
            FavText.Text = "Favourited · Download";
            ArtHint.Text = $"Favourited. Thank you for supporting {art.Author}.";
        }
        else if (state == "missing")
            ShowBar("\uE735", $"Use the ★ on the page to favourite it. Downloading now.", null, false);
        await StartDownload();
    }

    async void DownloadOnly_Click(object sender, RoutedEventArgs e)
    {
        if (art is not null) { App.Credits.SetPending(art, DateTime.Now); App.Credits.Save(); }
        await StartDownload();
    }

    async Task StartDownload()
    {
        var r = await Script(FindButtons + "if (!dl) return 'missing'; dl.click(); return 'clicked';");
        if (r != "clicked")
            ShowBar("\uE896", "This post's download button was not found. Some posts link to the download in their description instead.", null, false);
    }

    /// <summary>Runs a script in the page and returns its string result (null when it failed).</summary>
    async Task<string?> Script(string body)
    {
        if (Web.CoreWebView2 is null) return null;
        try
        {
            var json = await Web.CoreWebView2.ExecuteScriptAsync($"(() => {{ {body} }})()");
            return System.Text.Json.JsonSerializer.Deserialize<string>(json);
        }
        catch (Exception) { return null; }
    }

    /// <summary>A wallpaper: kept in the app's picture folder, ready for the Create page.</summary>
    void DownloadPicture(CoreWebView2DownloadStartingEventArgs e, string name)
    {
        var source = Web.Source?.ToString();
        Directory.CreateDirectory(PictureFolder);
        e.ResultFilePath = Unique(Path.Combine(PictureFolder, name));
        e.Handled = true;
        var op = e.DownloadOperation;
        ShowBar("", $"Downloading {name}…", 0, false);
        op.BytesReceivedChanged += (_, _) =>
        {
            if (op.TotalBytesToReceive is { } total && total > 0) DownloadProgress.Value = 100.0 * op.BytesReceived / total;
        };
        op.StateChanged += (_, _) =>
        {
            if (op.State == CoreWebView2DownloadState.Interrupted) { ShowBar("", $"The download of {name} stopped ({op.InterruptReason}).", null, false); return; }
            if (op.State != CoreWebView2DownloadState.Completed) return;
            lastPicture = op.ResultFilePath;
            lastPictureSource = source;
            ShowBar("", $"Saved {Path.GetFileName(op.ResultFilePath)} to your wallpapers.", null, false);
            CreateButton.Visibility = Visibility.Visible;
        };
    }

    void Create_Click(object sender, RoutedEventArgs e)
    {
        if (lastPicture is not null) UsePicture?.Invoke(lastPicture, lastPictureSource);
    }

    void ShowBar(string glyph, string text, double? progress, bool libraryButton)
    {
        CreateButton.Visibility = Visibility.Collapsed;
        DownloadBar.Visibility = Visibility.Visible;
        DownloadGlyph.Text = glyph;
        DownloadText.Text = text;
        DownloadProgress.Visibility = progress is null ? Visibility.Collapsed : Visibility.Visible;
        if (progress is { } p) DownloadProgress.Value = p;
        LibraryButton.Visibility = libraryButton ? Visibility.Visible : Visibility.Collapsed;
    }

    internal static string Unique(string path)
    {
        if (!File.Exists(path)) return path;
        var dir = Path.GetDirectoryName(path)!;
        var stem = Path.GetFileNameWithoutExtension(path);
        var ext = Path.GetExtension(path);
        for (int i = 2; ; i++)
        {
            var p = Path.Combine(dir, $"{stem} ({i}){ext}");
            if (!File.Exists(p)) return p;
        }
    }

    void HideBar_Click(object sender, RoutedEventArgs e) => DownloadBar.Visibility = Visibility.Collapsed;
    void Library_Click(object sender, RoutedEventArgs e) => OpenLibrary?.Invoke();
    void Back_Click(object sender, RoutedEventArgs e) { if (Web.CanGoBack) Web.GoBack(); }
    void Forward_Click(object sender, RoutedEventArgs e) { if (Web.CanGoForward) Web.GoForward(); }
    void Reload_Click(object sender, RoutedEventArgs e) => Web.Reload();
}

/// <summary>A small window of this app for sign-in pop-ups. Closes itself when the page closes it.</summary>
public sealed class PopupWindow : Window
{
    public WebView2 Web { get; } = new();
    public Task Ready { get; }

    public PopupWindow()
    {
        Title = "Sign in";
        Width = 520;
        Height = 680;
        WindowStartupLocation = WindowStartupLocation.CenterOwner;
        ShowInTaskbar = false;
        Content = Web;
        Ready = Setup();
    }

    async Task Setup()
    {
        await Web.EnsureCoreWebView2Async(await BrowserPage.Environment);
        Web.CoreWebView2.WindowCloseRequested += (_, _) => Close();
        Web.CoreWebView2.LaunchingExternalUriScheme += (_, e) => e.Cancel = true;
        Web.CoreWebView2.DocumentTitleChanged += (_, _) => Title = Web.CoreWebView2.DocumentTitle;
    }
}
