using System.ComponentModel;
using System.IO;
using System.Windows;
using WTE.Core;

namespace WTE.App;

/// <summary>One theme in the themes folder, as a row with a tick.</summary>
public sealed class CleanRow(CleanupItem item) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public CleanupItem Item { get; } = item;

    bool selected;
    public bool Selected { get => selected; set { selected = value; PropertyChanged?.Invoke(this, new(nameof(Selected))); } }

    public string Line => (Item.Themes, Item.Folders.Count) switch
    {
        (0, _) => "A folder no theme uses",
        (var n, 0) => $"{n} theme file{(n == 1 ? "" : "s")}, without a folder of their own",
        (var n, _) => $"{n} theme file{(n == 1 ? "" : "s")} and its folder",
    };
    public string SizeText => CleanWindow.Size(Item.Bytes);
    public Visibility InUseVisibility => Item.InUse ? Visibility.Visible : Visibility.Collapsed;
}

/// <summary>
/// Clears out Windows' themes folder (C:\Windows\Resources\Themes): every theme added to it, or the ones picked, while
/// Windows' own themes always stay. One administrator prompt.
/// </summary>
public partial class CleanWindow : Window
{
    List<CleanRow> rows = [];

    /// <summary>Something was removed: the library should be read again.</summary>
    public bool Removed { get; private set; }

    public CleanWindow()
    {
        InitializeComponent();
        FolderText.Text = ThemeLibrary.SystemThemes;
        Loaded += async (_, _) => await Read();
    }

    public static string Size(long bytes) => bytes switch
    {
        >= 1L << 30 => $"{bytes / (double)(1L << 30):0.0} GB",
        >= 1L << 20 => $"{bytes / (double)(1L << 20):0.0} MB",
        >= 1L << 10 => $"{bytes / 1024.0:0} KB",
        _ => $"{bytes} bytes",
    };

    async Task Read()
    {
        Busy.Visibility = Visibility.Visible;
        StatusText.Text = "Reading the themes folder…";
        var current = ThemeApplier.CurrentThemePath();
        var items = await Task.Run(() => ThemeCleanup.Find(ThemeLibrary.SystemThemes, current));
        rows = items.Select(i => new CleanRow(i)).ToList();
        Items.ItemsSource = rows;
        Busy.Visibility = Visibility.Collapsed;
        StatusText.Text = rows.Count == 0 ? "Only Windows' own themes are here. Nothing to clean up." : "";
        Update();
    }

    void Update()
    {
        var picked = rows.Where(r => r.Selected).ToList();
        CountText.Text = rows.Count == 0 ? "" :
            $"{rows.Count} theme{(rows.Count == 1 ? "" : "s")} added, {Size(rows.Sum(r => r.Item.Bytes))} in all · {picked.Count} selected ({Size(picked.Sum(r => r.Item.Bytes))})";
        RemoveSelected.IsEnabled = picked.Count > 0;
        RemoveAll.IsEnabled = rows.Count > 0;
        RemoveSelectedText.Text = picked.Count == rows.Count || picked.Count == 0 ? "Remove selected" : $"Remove {picked.Count} selected";
    }

    void Row_Click(object sender, RoutedEventArgs e) => Update();
    void SelectAll_Click(object sender, RoutedEventArgs e) { foreach (var r in rows) r.Selected = true; Update(); }
    void SelectNone_Click(object sender, RoutedEventArgs e) { foreach (var r in rows) r.Selected = false; Update(); }

    async void RemoveAll_Click(object sender, RoutedEventArgs e) => await Remove(rows.Select(r => r.Item).ToList(), everything: true);
    async void RemoveSelected_Click(object sender, RoutedEventArgs e) => await Remove(rows.Where(r => r.Selected).Select(r => r.Item).ToList(), everything: false);

    async Task Remove(List<CleanupItem> items, bool everything)
    {
        if (items.Count == 0) return;
        var inUse = items.Any(i => i.InUse);
        var themes = items.Sum(i => i.Themes);
        var what = everything ? "every theme added to Windows' themes folder" : $"{items.Count} theme{(items.Count == 1 ? "" : "s")}";
        var ask = $"Remove {what} ({themes} theme file{(themes == 1 ? "" : "s")}, {Size(items.Sum(i => i.Bytes))})?\n\n" +
                  "Windows' own themes stay. Windows asks for administrator permission once." +
                  (inUse ? "\n\nThe theme you use now is among them: Windows switches to its own theme first." : "") +
                  "\n\nTo use one again later, import its pack again.";
        if (MessageBox.Show(this, ask, "Clean up the themes folder", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK) return;

        IsEnabled = false;
        Busy.Visibility = Visibility.Visible;
        var file = Path.Combine(Settings.Folder, $"clean-{Guid.NewGuid():N}.json");
        try
        {
            if (inUse)
            {
                // A style Windows is drawing with cannot be deleted: switch to Windows' own look first.
                StatusText.Text = "Switching to Windows' own theme…";
                var own = Path.Combine(ThemeLibrary.SystemThemes, WindowsLook.AppsLight ? "aero.theme" : "dark.theme");
                await Task.Run(() => ThemeApplier.Apply(own));
            }
            StatusText.Text = "Removing… (Windows asks for permission)";
            Directory.CreateDirectory(Settings.Folder);
            new RemovalPlan(items.SelectMany(i => i.Files).ToList(), items.SelectMany(i => i.Folders).ToList()).Save(file);
            var code = await ThemeActions.RunElevatedAsync($"--clean-themes \"{file}\"");
            if (code is null) { StatusText.Text = "Cancelled: removing them needs administrator permission."; return; }
            if (code != 0)
            {
                StatusText.Text = File.Exists(file + ".error.txt") ? $"Stopped: {File.ReadAllText(file + ".error.txt")}" : $"Removing stopped with code {code}.";
                return;
            }
            Removed = true;
            await Read();
            var left = rows.Count;
            StatusText.Text = left == 0 ? $"Done. Only Windows' own themes are left." : $"Removed. {left} theme{(left == 1 ? "" : "s")} left.";
        }
        catch (Exception ex) { StatusText.Text = $"Could not remove them: {ex.Message}"; }
        finally
        {
            try { File.Delete(file); File.Delete(file + ".error.txt"); } catch (Exception) { }
            Busy.Visibility = Visibility.Collapsed;
            IsEnabled = true;
        }
    }
}
