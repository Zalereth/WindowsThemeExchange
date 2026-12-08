using System.Collections.ObjectModel;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Ellipse = System.Windows.Shapes.Ellipse;
using Microsoft.Win32;
using WTE.Core;

namespace WTE.App;

/// <summary>A picture in the theme being made.</summary>
public sealed record PictureItem(string Path)
{
    public string Name => System.IO.Path.GetFileName(Path);
}

/// <summary>A choice of where to take pointers, icons or sounds from: a theme, or nothing (keep what is there).</summary>
public sealed record ExtraOption(string Label, ThemeFile? Theme);

/// <summary>The Create page: a guided, step-by-step builder for a theme, with a live preview of it.</summary>
public partial class CreatePage : UserControl
{
    /// <summary>Raised with the .theme file's path after saving.</summary>
    public event Action<string>? Saved;
    public event Action? OpenPatcher;

    /// <summary>Windows' own accent palette (Settings › Personalization › Colors).</summary>
    static readonly string[] Palette =
    [
        "#FFB900", "#FF8C00", "#CA5010", "#DA3B01", "#E81123", "#EA005E", "#E3008C", "#C239B3",
        "#9A0089", "#0078D4", "#0063B1", "#8E8CD8", "#6B69D6", "#8764B8", "#744DA9", "#B146C2",
        "#0099BC", "#2D7D9A", "#00B7C3", "#038387", "#00B294", "#018574", "#00CC6A", "#10893E",
        "#7A7574", "#5D5A58", "#68768A", "#515C6B", "#567C73", "#486860", "#498205", "#847545",
    ];

    const int Steps = 6;
    static readonly string[] PictureTypes = [".jpg", ".jpeg", ".png", ".bmp", ".gif", ".webp"];

    /// <summary>The theme's pictures: one is a wallpaper, several make a slideshow.</summary>
    readonly ObservableCollection<PictureItem> pictures = [];
    string? Wallpaper => pictures.Count > 0 ? pictures[0].Path : null;
    string accent = "#0078D4";
    string? baseText;
    /// <summary>Credit line for the theme this one starts from.</summary>
    string? baseCredit;
    int step = 1;
    bool ready;

    public CreatePage()
    {
        InitializeComponent();
        PicturesList.ItemsSource = pictures;
        pictures.CollectionChanged += (_, _) => UpdatePreview();
        foreach (var hex in Palette)
        {
            var sw = new Border
            {
                Width = 28, Height = 28, CornerRadius = new CornerRadius(4), Margin = new Thickness(0, 0, 6, 6),
                Background = Ui.Brush(hex), Cursor = Cursors.Hand, ToolTip = hex, Tag = hex,
            };
            sw.MouseLeftButtonUp += (_, _) => SetAccent(hex);
            Swatches.Children.Add(sw);
        }
        ShowStep(1);
    }

    /// <summary>Called when the page is shown: lists the installed styles and extras the first time.</summary>
    public void Enter()
    {
        if (ready) return;
        LoadStyles();
        LoadExtras();
        ready = true;
        UpdatePreview();
    }

    void LoadStyles(string? select = null)
    {
        var styles = ThemeLibrary.Styles();
        if (!styles.Any(s => s.Path.Equals(ThemeWriter.DefaultStyle, StringComparison.OrdinalIgnoreCase)))
            styles.Insert(0, new InstalledStyle(ThemeWriter.DefaultStyle, "aero", "Aero"));
        StyleBox.ItemsSource = styles;
        StyleBox.SelectedItem = styles.FirstOrDefault(s => s.Path.Equals(select ?? ThemeWriter.DefaultStyle, StringComparison.OrdinalIgnoreCase)) ?? styles[0];
    }

    /// <summary>Fills the pointer, icon and sound pickers with the installed themes that have them.</summary>
    void LoadExtras()
    {
        List<ThemeFile> themes;
        try { themes = ThemeLibrary.Scan().ToList(); } catch (Exception) { themes = []; }
        List<ExtraOption> Options(Func<ThemeFile, bool> has) =>
            [new("Keep as they are", null), .. themes.Where(has).OrderBy(t => t.Name).Select(t => new ExtraOption(t.Name, t))];
        CursorsBox.ItemsSource = Options(t => t.HasCursors);
        IconsBox.ItemsSource = Options(t => t.HasIcons);
        SoundsBox.ItemsSource = Options(t => t.HasSounds);
        CursorsBox.SelectedIndex = IconsBox.SelectedIndex = SoundsBox.SelectedIndex = 0;
        ExtrasNote.Text = themes.Any(t => t.HasCursors || t.HasIcons || t.HasSounds) ? ""
            : "None of your installed themes has pointers, icons or sounds yet. Find some on Discover (try the Cursors and Icons chips).";
    }

    // ----- Steps -----

    void ShowStep(int n)
    {
        step = Math.Clamp(n, 1, Steps);
        var panels = new[] { Step1, Step2, Step3, Step4, Step5, Step6 };
        var tabs = new[] { Tab1, Tab2, Tab3, Tab4, Tab5, Tab6 };
        for (int i = 0; i < Steps; i++) panels[i].Visibility = i + 1 == step ? Visibility.Visible : Visibility.Collapsed;
        tabs[step - 1].IsChecked = true;
        BackButton.Visibility = step > 1 ? Visibility.Visible : Visibility.Hidden;
        NextButton.Visibility = step < Steps ? Visibility.Visible : Visibility.Collapsed;
        NextButton.Content = step == Steps - 1 ? "Finish" : "Next";
    }

    void Tab_Checked(object sender, RoutedEventArgs e)
    {
        if (Step6 is null) return; // during InitializeComponent
        if (sender is RadioButton { Tag: string s } && int.TryParse(s, out var n) && n != step) ShowStep(n);
    }

    void Back_Click(object sender, RoutedEventArgs e) => ShowStep(step - 1);
    void Next_Click(object sender, RoutedEventArgs e) => ShowStep(step + 1);

    // ----- Starting points -----

    /// <summary>Starts a new theme from an existing one, keeping its cursors, icons and sounds.</summary>
    public void StartFrom(ThemeFile t, Credit? credit = null)
    {
        Enter();
        ready = false;
        try { baseText = File.ReadAllText(t.Path); } catch (Exception) { baseText = null; }
        baseCredit = credit is null ? null : $"{t.Name} by {credit.Author}{(credit.Url is { } u ? " " + u : "")}";
        NameBox.Text = t.Name + " (custom)";
        if (t.VisualStyle is not null) LoadStyles(t.VisualStyle);
        pictures.Clear();
        if (t.Wallpaper is not null && File.Exists(t.Wallpaper)) pictures.Add(new(t.Wallpaper));
        accent = t.Accent ?? "#0078D4";
        HexBox.Text = accent;
        (t.AppMode == "Light" ? AppsLight : AppsDark).IsChecked = true;
        (t.SystemMode == "Light" ? SysLight : SysDark).IsChecked = true;
        BaseNote.Text = baseText is null ? "" : $"Starting from {t.Name}{(credit is null ? "" : " by " + credit.Author)}: its pointers, icons and sounds are kept, and exported packs credit {(credit is null ? "its author" : credit.Author)}.";
        ready = true;
        ShowStep(1);
        UpdatePreview();
    }

    void New_Click(object sender, RoutedEventArgs e)
    {
        ready = false;
        baseText = baseCredit = null;
        pictures.Clear();
        NameBox.Text = "My theme";
        AuthorBox.Text = SourceBox.Text = "";
        LoadStyles();
        LoadExtras();
        SetAccentQuiet("#0078D4");
        AppsDark.IsChecked = SysDark.IsChecked = true;
        IntervalBox.SelectedIndex = 2;
        ShuffleBox.IsChecked = true;
        BaseNote.Text = Status.Text = "";
        ready = true;
        ShowStep(1);
        UpdatePreview();
    }

    InstalledStyle? SelectedStyle => StyleBox.SelectedItem as InstalledStyle;

    static string? TextOf(ComboBox box)
    {
        if (box.SelectedItem is not ExtraOption { Theme: { } t }) return null;
        try { return File.ReadAllText(t.Path); } catch (Exception) { return null; }
    }

    ThemeDraft Draft()
    {
        // Credit whoever made the parts this theme builds on.
        var credits = new List<string>();
        if (baseCredit is not null) credits.Add(baseCredit);
        foreach (var p in pictures)
            if (pictureSources.TryGetValue(p.Path, out var src)) credits.Add($"Picture {p.Name} from {src}");
        foreach (var box in new[] { CursorsBox, IconsBox, SoundsBox })
        {
            if (box.SelectedItem is not ExtraOption { Theme: { } t }) continue;
            var fam = ThemeLibrary.Families([t]).FirstOrDefault();
            if (fam is not null && App.Credits.For(fam) is { } c)
                credits.Add($"{t.Name} by {c.Author}{(c.Url is { } u ? " " + u : "")}");
        }
        return new()
        {
            Name = string.IsNullOrWhiteSpace(NameBox.Text) ? "My theme" : NameBox.Text.Trim(),
            Author = AuthorBox.Text,
            VisualStyle = SelectedStyle?.Path,
            Wallpapers = pictures.Select(p => p.Path).ToList(),
            SlideshowMinutes = IntervalBox.SelectedItem is ComboBoxItem { Tag: string m } && int.TryParse(m, out var mins) ? mins : 30,
            SlideshowShuffle = ShuffleBox.IsChecked == true,
            Accent = accent,
            DarkApps = AppsDark.IsChecked == true,
            DarkSystem = SysDark.IsChecked == true,
            BaseText = baseText,
            CursorsFrom = TextOf(CursorsBox),
            IconsFrom = TextOf(IconsBox),
            SoundsFrom = TextOf(SoundsBox),
            SourceUrl = SourceBox.Text,
            Credits = credits.Distinct().ToList(),
        };
    }

    void Any_Changed(object sender, RoutedEventArgs e) => UpdatePreview();

    void Hex_Changed(object sender, TextChangedEventArgs e)
    {
        var t = HexBox.Text.Trim();
        if (!t.StartsWith('#')) t = "#" + t;
        if (t.Length == 7 && uint.TryParse(t[1..], System.Globalization.NumberStyles.HexNumber, null, out _))
        {
            accent = t.ToUpperInvariant();
            UpdatePreview();
        }
    }

    void SetAccent(string hex) => HexBox.Text = hex; // Hex_Changed takes it from there

    void SetAccentQuiet(string hex)
    {
        accent = hex;
        HexBox.Text = hex;
    }

    // ----- Pictures -----

    void Browse_Click(object sender, RoutedEventArgs e)
    {
        var dlg = new OpenFileDialog
        {
            Title = "Choose pictures (several make a slideshow)",
            Filter = "Pictures (*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp)|*.jpg;*.jpeg;*.png;*.bmp;*.gif;*.webp",
            Multiselect = true,
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        AddPictures(dlg.FileNames);
    }

    /// <summary>Pages that downloaded pictures came from, by file: credited in exported packs.</summary>
    readonly Dictionary<string, string> pictureSources = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Adds a picture downloaded in Discover and shows the pictures step.</summary>
    public void AddPicture(string file, string? source)
    {
        Enter();
        if (Credit.IsWebLink(source)) pictureSources[file] = source!;
        AddPictures([file]);
        ShowStep(2);
        Status.Text = $"Added {Path.GetFileName(file)}.";
    }

    void AddPictures(IEnumerable<string> files)
    {
        foreach (var f in files.Where(f => PictureTypes.Contains(Path.GetExtension(f).ToLowerInvariant())))
            if (!pictures.Any(p => p.Path.Equals(f, StringComparison.OrdinalIgnoreCase))) pictures.Add(new(f));
    }

    void RemovePicture_Click(object sender, RoutedEventArgs e)
    {
        foreach (var p in PicturesList.SelectedItems.Cast<PictureItem>().ToList()) pictures.Remove(p);
    }

    void MoveUp_Click(object sender, RoutedEventArgs e)
    {
        if (PicturesList.SelectedItem is not PictureItem p) return;
        var i = pictures.IndexOf(p);
        if (i <= 0) return;
        pictures.Move(i, i - 1);
        PicturesList.SelectedItem = p;
    }

    void CurrentWallpaper_Click(object sender, RoutedEventArgs e)
    {
        var file = Registry.GetValue(@"HKEY_CURRENT_USER\Control Panel\Desktop", "WallPaper", null) as string;
        if (string.IsNullOrEmpty(file) || !File.Exists(file))
        {
            // Windows' own copy, for when the original was moved or came from Spotlight.
            var transcoded = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Windows", "Themes", "TranscodedWallpaper");
            if (!File.Exists(transcoded)) { Status.Text = "Could not find your current wallpaper."; return; }
            Directory.CreateDirectory(Settings.Folder);
            file = Path.Combine(Settings.Folder, $"wallpaper-{DateTime.Now:yyyyMMdd-HHmmss}.jpg");
            File.Copy(transcoded, file, true);
        }
        AddPictures([file]);
    }

    void MatchWallpaper_Click(object sender, RoutedEventArgs e)
    {
        if (Wallpaper is null) { Status.Text = "Add a picture first (step 2)."; return; }
        var c = VividColor(Wallpaper);
        if (c is null) { Status.Text = "Could not read colors from the picture."; return; }
        SetAccent(Ui.Hex(c.Value));
        Status.Text = "Accent picked from your first picture.";
    }

    /// <summary>The wallpaper's most common vivid hue, averaged: a good accent color for it.</summary>
    static Color? VividColor(string file)
    {
        try
        {
            var img = new BitmapImage();
            img.BeginInit();
            img.UriSource = new Uri(file);
            img.DecodePixelWidth = 96;
            img.CacheOption = BitmapCacheOption.OnLoad;
            img.EndInit();
            var bmp = new FormatConvertedBitmap(img, PixelFormats.Bgra32, null, 0);
            int w = bmp.PixelWidth, h = bmp.PixelHeight;
            var px = new byte[w * h * 4];
            bmp.CopyPixels(px, w * 4, 0);

            const int bins = 36;
            var weight = new double[bins];
            var sum = new double[bins, 3];
            for (int i = 0; i < px.Length; i += 4)
            {
                double b = px[i] / 255.0, g = px[i + 1] / 255.0, r = px[i + 2] / 255.0;
                double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
                if (max < 0.25 || d / max < 0.3) continue; // too dark or too grey
                double hue = d == 0 ? 0 : max == r ? (g - b) / d % 6 : max == g ? (b - r) / d + 2 : (r - g) / d + 4;
                int bin = (int)((hue < 0 ? hue + 6 : hue) / 6 * bins) % bins;
                double wgt = d / max * max;
                weight[bin] += wgt;
                sum[bin, 0] += r * wgt; sum[bin, 1] += g * wgt; sum[bin, 2] += b * wgt;
            }
            int best = Array.IndexOf(weight, weight.Max());
            if (weight[best] == 0) return null;
            return Color.FromRgb((byte)(sum[best, 0] / weight[best] * 255), (byte)(sum[best, 1] / weight[best] * 255), (byte)(sum[best, 2] / weight[best] * 255));
        }
        catch (Exception) { return null; }
    }

    // ----- Finish -----

    string? Save()
    {
        try
        {
            var path = ThemeWriter.Save(Draft(), App.Machine.Release);
            Thumbs.Forget(path);
            Saved?.Invoke(path);
            Status.Text = $"Saved to your library as {Path.GetFileName(path)}.";
            return path;
        }
        catch (Exception ex)
        {
            Status.Text = $"Could not save it: {ex.Message}";
            return null;
        }
    }

    void Save_Click(object sender, RoutedEventArgs e) => Save();

    async void SaveApply_Click(object sender, RoutedEventArgs e)
    {
        if (Save() is not { } path) return;
        var msg = await ThemeActions.ApplyAsync(Window.GetWindow(this), ThemeFile.Load(path));
        if (msg is not null) Status.Text = msg;
    }

    void Export_Click(object sender, RoutedEventArgs e)
    {
        var d = Draft();
        var dlg = new SaveFileDialog
        {
            Title = "Export a theme pack",
            FileName = ThemeWriter.SafeName(d.Name) + ".zip",
            Filter = "Theme pack (*.zip)|*.zip",
        };
        if (dlg.ShowDialog(Window.GetWindow(this)) != true) return;
        try
        {
            var needs = ThemeWriter.Export(d, dlg.FileName, App.Machine.Release,
                folder => App.Credits.Credits.GetValueOrDefault(CreditStore.KeyForStyle(folder)));
            Status.Text = needs.Count == 0
                ? $"Exported {Path.GetFileName(dlg.FileName)}. Anyone can import it with Theme Exchange."
                : $"Exported {Path.GetFileName(dlg.FileName)}. It uses {string.Join(", ", needs)}: whoever imports it needs that installed too.";
        }
        catch (Exception ex) { Status.Text = $"Could not export it: {ex.Message}"; }
    }

    void Publish_Click(object sender, RoutedEventArgs e) => ThemeActions.OpenUrl("https://www.deviantart.com/submit");

    // ----- Preview -----

    void UpdatePreview()
    {
        if (!ready) return;
        bool darkApps = AppsDark.IsChecked == true, darkSys = SysDark.IsChecked == true;
        var acc = Ui.ColorOf(accent);
        var accBrush = new SolidColorBrush(acc);

        AccentChip.Background = accBrush;
        foreach (Border sw in Swatches.Children)
        {
            var on = string.Equals((string)sw.Tag, accent, StringComparison.OrdinalIgnoreCase);
            sw.BorderBrush = on ? Brushes.White : null;
            sw.BorderThickness = new Thickness(on ? 2 : 0);
        }

        // Pictures
        WallpaperName.Text = pictures.Count switch
        {
            0 => "No pictures yet: the desktop shows a gradient in your accent color.",
            1 => "One picture: a still wallpaper.",
            var n => $"{n} pictures: a slideshow. The first one is shown on the theme's card.",
        };
        SlideshowPanel.Visibility = pictures.Count > 1 ? Visibility.Visible : Visibility.Collapsed;
        PreviewBackdrop.Fill = Ui.Gradient(accent);
        var wantWall = Wallpaper;
        if (wantWall is null) PreviewWallpaper.Source = null;
        else _ = Thumbs.LoadAsync(wantWall, 1280).ContinueWith(t => { if (Wallpaper == wantWall) PreviewWallpaper.Source = t.Result; },
            TaskScheduler.FromCurrentSynchronizationContext());

        // Window, in the apps' mode
        var ink = darkApps ? Colors.White : Color.FromRgb(0x1B, 0x1B, 0x1B);
        Brush Ink(double a) => new SolidColorBrush(Color.FromArgb((byte)(a * 255), ink.R, ink.G, ink.B));
        PWindow.Background = Ui.Brush(darkApps ? "#F2202020" : "#F2F3F3F3");
        PPane.Background = Ui.Brush(darkApps ? "#0DFFFFFF" : "#B3FFFFFF");
        PTitle.Text = string.IsNullOrWhiteSpace(NameBox.Text) ? "My theme" : NameBox.Text;
        PTitle.Foreground = PHeading.Foreground = PButton2Text.Foreground = Ink(1);
        foreach (var t in new[] { PCtl1, PCtl2, PCtl3 }) t.Foreground = Ink(0.8);
        foreach (var r in new[] { PLine1, PLine2, PLine3, PLine4 }) r.Fill = Ink(0.3);
        foreach (var r in new[] { PNav0, PNav1, PNav2, PNav3 }) r.Fill = Ink(0.6);
        PNavSel.Background = Ink(0.06);
        // Windows shows the accent lighter in dark mode and darker in light mode.
        var shown = darkApps ? Mix(acc, Colors.White, 0.35) : Mix(acc, Colors.Black, 0.1);
        var shownBrush = new SolidColorBrush(shown);
        PNavPill.Background = PButton.Background = PToggle.Background = PAppIcon.Background = shownBrush;
        ((TextBlock)PButton.Child).Foreground = Luma(shown) > 0.55 ? Brushes.Black : Brushes.White;
        ((Ellipse)PToggle.Child).Fill = Luma(shown) > 0.55 ? Brushes.Black : Brushes.White;
        PButton2.Background = Ui.Brush(darkApps ? "#2DFFFFFF" : "#FBFBFB");
        PButton2.BorderBrush = Ink(0.1);

        // Taskbar, in the Windows mode
        PTaskbar.Background = Ui.Brush(darkSys ? "#E6202020" : "#E6F0F0F0");
        PClock.Foreground = darkSys ? Brushes.White : Brushes.Black;
        PStart.Background = accBrush;
        foreach (var b in new[] { PTask1, PTask2, PTask3, PTask4 }) b.Background = Ui.Brush(darkSys ? "#59FFFFFF" : "#40000000");

        // Notes on the style and where it will work
        var style = SelectedStyle;
        var running = App.Machine.Release;
        if (style is null || style.IsWindows)
        {
            StyleNote.Text = "Windows' own style: works on every Windows 11 release, nothing else needed.";
            FitGlyph.Text = ""; FitGlyph.Foreground = FitText.Foreground = Ui.Brush("#6CCB5F");
            FitText.Text = "Works on every Windows 11 release.";
        }
        else
        {
            StyleNote.Text = $"Aftermarket style from {style.Family}. It is not copied into exported packs: whoever imports yours needs {style.Family} installed.";
            var patched = App.Patcher.CanLoadAftermarket;
            FitGlyph.Text = "";
            FitGlyph.Foreground = FitText.Foreground = Ui.Brush("#A6FFFFFF");
            FitText.Text = (patched ? "" : "SecureUxTheme is set up for you when you apply it. ")
                + $"Will be labelled as made for {running?.Name ?? "this Windows"}: aftermarket styles are tied to a Windows release.";
        }
    }

    static Color Mix(Color a, Color b, double t) =>
        Color.FromRgb((byte)(a.R + (b.R - a.R) * t), (byte)(a.G + (b.G - a.G) * t), (byte)(a.B + (b.B - a.B) * t));

    static double Luma(Color c) => (0.2126 * c.R + 0.7152 * c.G + 0.0722 * c.B) / 255;
}
