using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using Microsoft.Win32;
using WTE.Core;

namespace WTE.App;

/// <summary>Something found in a folder, as a row of the Scan a folder window.</summary>
public sealed class FoundPack(PackContents contents, bool installed)
{
    public PackContents Contents { get; } = contents;
    public bool Installed { get; } = installed;
    public string Title => Contents.Title;
    public string Line => Contents.Source.StartsWith(PackInspector.ScanFolder, StringComparison.OrdinalIgnoreCase)
        ? $"{Contents.Kind} · loose files, left where they are"
        : $"{Contents.Kind}{(Contents.Author is { } a ? $" by {a}" : "")} · {Path.GetFileName(Contents.Source.TrimEnd('\\'))}";
    public string Summary => Contents.Summary;
    public string Badge => Installed ? "Added" : "New";
    public Brush BadgeBrush => Installed ? Ui.Brush("#4DFFFFFF") : Ui.Brush("#CC5236C4");
    public Visibility NewVisibility => Installed ? Visibility.Collapsed : Visibility.Visible;
    public Visibility AddedVisibility => Installed ? Visibility.Visible : Visibility.Collapsed;
    public Brush GlyphBrush => Installed ? Ui.Brush("#14FFFFFF") : (Brush)Application.Current.FindResource("AccentGradient");
    public Brush GlyphForeground => Installed ? Ui.Brush("#A6FFFFFF") : Brushes.Black;

    /// <summary>Its kind, for the filter chips.</summary>
    public string Group => Contents.Themes.Count > 0 || Contents.HasKit && Contents.Kit.Fonts.Count + Contents.Kit.Skins.Count == 0 ? "themes"
        : Contents.Wallpapers.Count > 0 && Contents.IconSets.Count + Contents.CursorSets.Count == 0 ? "wallpapers"
        : Contents.IconSets.Count > 0 ? "icons"
        : Contents.CursorSets.Count > 0 ? "pointers"
        : "extras";

    public string Glyph => Group switch
    {
        "themes" => "",
        "wallpapers" => "",
        "icons" => "",
        "pointers" => "",
        _ => Contents.Kit.Skins.Count > 0 ? "" : "",
    };
}

/// <summary>
/// Scans a folder (Downloads, Desktop, Pictures or any other) for everything Theme Exchange can use and lists it; each one
/// opens the review, where the user sees and picks what it changes.
/// </summary>
public partial class ScanWindow : Window
{
    readonly Func<PackContents, bool> isInstalled;
    List<FoundPack> found = [];
    string folder;
    CancellationTokenSource? scan;
    bool ready;

    /// <summary>The pack the user chose to review, once the window closes.</summary>
    public string? Picked { get; private set; }

    public static string Downloads => Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads");
    static string Desktop => Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
    static string Pictures => Environment.GetFolderPath(Environment.SpecialFolder.MyPictures);

    public ScanWindow(Func<PackContents, bool> isInstalled, string? start = null)
    {
        InitializeComponent();
        this.isInstalled = isInstalled;
        folder = start ?? (App.Settings.LastScanFolder is { } last && Directory.Exists(last) ? last : Downloads);
        MarkPlace();
        ready = true;
        Loaded += async (_, _) => await Scan();
        Closing += (_, _) => scan?.Cancel();
    }

    /// <summary>Ticks the quick pick that is the folder, if one is.</summary>
    void MarkPlace()
    {
        static bool Same(string a, string b) => string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        PlaceDownloads.IsChecked = Same(folder, Downloads);
        PlaceDesktop.IsChecked = Same(folder, Desktop);
        PlacePictures.IsChecked = Same(folder, Pictures);
    }

    async Task Scan()
    {
        scan?.Cancel();
        var cts = scan = new CancellationTokenSource();
        FolderText.Text = folder;
        App.Settings.LastScanFolder = folder;
        App.Settings.Save();
        Items.ItemsSource = null;
        Busy.Visibility = Visibility.Visible;
        StatusText.Text = $"Looking through {Path.GetFileName(folder.TrimEnd('\\'))}…";
        try
        {
            var packs = await Task.Run(() => PackInspector.Find(folder, App.Machine.Release, cts.Token), cts.Token);
            found = packs.Select(p => new FoundPack(p, isInstalled(p)))
                .OrderBy(p => p.Installed).ThenBy(p => p.Group != "themes").ThenBy(p => p.Title).ToList();
            Show();
        }
        catch (OperationCanceledException) { }
        finally { if (scan == cts) Busy.Visibility = Visibility.Collapsed; }
    }

    string Kind => Kinds.Children.OfType<RadioButton>().FirstOrDefault(r => r.IsChecked == true)?.Tag as string ?? "";

    void Show()
    {
        var kind = Kind;
        var list = found.Where(f => (ShowAll.IsChecked == true || !f.Installed) && (kind.Length == 0 || f.Group == kind)).ToList();
        Items.ItemsSource = list;
        var fresh = found.Count(f => !f.Installed);
        StatusText.Text = found.Count == 0
            ? "Nothing here this app can use. Try another folder."
            : $"{found.Count} found, {fresh} new." + (list.Count == 0 ? " None of this kind: pick another above." : "")
              + (fresh < found.Count && ShowAll.IsChecked != true ? $" {found.Count - fresh} already added are hidden." : "");
    }

    void Filter_Changed(object sender, RoutedEventArgs e) { if (IsLoaded) Show(); }

    async void Place_Checked(object sender, RoutedEventArgs e)
    {
        if (!ready) return;
        var to = sender == PlaceDesktop ? Desktop : sender == PlacePictures ? Pictures : Downloads;
        if (string.Equals(to, folder, StringComparison.OrdinalIgnoreCase)) return;
        folder = to;
        await Scan();
    }

    async void Folder_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFolderDialog { Title = "Choose a folder to scan", InitialDirectory = folder };
        if (dlg.ShowDialog(this) != true) return;
        folder = dlg.FolderName;
        ready = false;
        MarkPlace();
        ready = true;
        await Scan();
    }

    void Review_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { Tag: FoundPack p }) return;
        Picked = p.Contents.Source;
        DialogResult = true;
    }
}
