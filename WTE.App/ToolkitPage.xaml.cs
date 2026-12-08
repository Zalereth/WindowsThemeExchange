using System.ComponentModel;
using System.Diagnostics;
using System.Net.Http;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using WTE.Core;
using ActivityKind = WTE.Core.ActivityKind;

namespace WTE.App;

/// <summary>
/// The Toolkit: every companion app themes pair with, managed from here (install, update, open its settings, remove), and
/// the fonts the installed themes use. One place instead of five programs to look after.
/// </summary>
public partial class ToolkitPage : UserControl
{
    static readonly HttpClient http = ThemeSearchClient.CreateHttp();
    readonly Toolkit toolkit = new(http);
    readonly CompanionInstaller installer = new(http, InstallRecord.Current);
    List<ToolCard> cards = [];
    IReadOnlyList<FamilyCard> library = [];
    DateTime? checkedAt;
    bool checking;

    /// <summary>Raised after a check: how many tools have an update (for the badge in the navigation).</summary>
    public event Action<int>? UpdatesFound;

    public ToolkitPage()
    {
        InitializeComponent();
        AutoSetupBox.IsChecked = App.Settings.AutoSetup;
        AutoUpdateBox.IsChecked = App.Settings.AutoUpdate;
        IsVisibleChanged += (_, _) => { AutoSetupBox.IsChecked = App.Settings.AutoSetup; AutoUpdateBox.IsChecked = App.Settings.AutoUpdate; };
    }

    void AutoUpdate_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.AutoUpdate = AutoUpdateBox.IsChecked == true;
        App.Settings.Save();
    }

    /// <summary>
    /// The daily update, in the background: every installed app with a newer version (installers without their windows; a
    /// tool that was running is started again), then Windhawk's mods in one administrator step. Returns what to tell the user,
    /// or null when everything was already up to date.
    /// </summary>
    public async Task<string?> AutoUpdateAsync(Action<string> status)
    {
        var states = await Task.Run(() => toolkit.CheckAsync());
        var updated = new List<string>();
        var failed = new List<string>();
        foreach (var s in states.Where(s => s.HasUpdate && s.Tool.Way != InstallWay.PageOnly))
        {
            status($"Updating {s.Tool.Name} to {s.Latest}…");
            var wasRunning = ToolControl.KindOf(s.Tool) == ToolKind.Background && ToolControl.IsRunning(s.Tool);
            string? error;
            try { error = await toolkit.UpdateAsync(s, installer, null, silent: true); }
            catch (Exception ex) { error = ex.Message; }
            if (error is null)
            {
                updated.Add($"{s.Tool.Name} {s.Latest}");
                ActivityLog.Current.Add(ActivityKind.Tool, s.Tool.Name, $"Updated by itself{(s.Version is { } from ? $" from {from}" : "")} to {s.Latest}");
                if (wasRunning && !ToolControl.IsRunning(s.Tool)) ToolControl.Start(s.Tool);
            }
            else failed.Add($"{s.Tool.Name} ({error})");
        }

        List<ModStep> mods = [];
        try { mods = await KitInstaller.ModUpdatesAsync(http); }
        catch (Exception) { } // offline: next time
        if (mods.Count > 0)
        {
            status($"Updating {mods.Count} Windhawk mod{(mods.Count == 1 ? "" : "s")}… Windows asks for permission.");
            var file = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"wte-update-{Guid.NewGuid():N}.json");
            new KitPlan { Mods = mods, RestartWindhawk = true }.Save(file);
            var code = await ThemeActions.RunElevatedAsync($"--apply-kit \"{file}\"");
            if (code is null) failed.Add("Windhawk mods (permission was not given)");
            else
            {
                var done = System.IO.File.Exists(file) ? KitPlan.Load(file) : new KitPlan();
                if (System.IO.File.Exists(file + ".error.txt")) failed.Add("Windhawk mods (" + System.IO.File.ReadAllText(file + ".error.txt") + ")");
                foreach (var m in mods)
                    if (done.Problems.FirstOrDefault(p => p.StartsWith(m.Id + ":")) is { } p) failed.Add(p);
                    else if (code == 0) updated.Add($"{m.Id} {m.Version}");
            }
            try { System.IO.File.Delete(file); System.IO.File.Delete(file + ".error.txt"); } catch (Exception) { }
        }

        await CheckAsync(); // the cards and the badge
        if (updated.Count == 0 && failed.Count == 0) return null;
        return (updated.Count > 0 ? "Updated: " + string.Join(", ", updated) + "." : "")
             + (failed.Count > 0 ? (updated.Count > 0 ? "  " : "") + "Not updated: " + string.Join("; ", failed) + "." : "");
    }

    /// <summary>Shows the page: tools and fonts with what the installed themes use, then a fresh check when the last is old.</summary>
    public void Show(IReadOnlyList<FamilyCard> themes)
    {
        library = themes;
        ShowFonts();
        if (cards.Count == 0 || checkedAt is null || DateTime.Now - checkedAt > TimeSpan.FromMinutes(10)) _ = CheckAsync();
        else Render(cards.Select(c => c.State).ToList());
    }

    /// <summary>Checks every tool (also called quietly at start, for the update badge).</summary>
    void AutoSetup_Click(object sender, RoutedEventArgs e)
    {
        App.Settings.AutoSetup = AutoSetupBox.IsChecked == true;
        App.Settings.Save();
    }

    public async Task CheckAsync()
    {
        if (checking) return;
        checking = true;
        Busy.Visibility = Visibility.Visible;
        CheckButton.IsEnabled = false;
        Summary.Text = "Checking what is installed and what has updates…";
        try
        {
            var states = await Task.Run(() => toolkit.CheckAsync());
            checkedAt = DateTime.Now;
            Render(states);
        }
        catch (Exception ex) { Summary.Text = $"Could not check: {ex.Message}"; }
        finally
        {
            checking = false;
            Busy.Visibility = Visibility.Collapsed;
            CheckButton.IsEnabled = true;
        }
    }

    void Render(IReadOnlyList<ToolState> states)
    {
        // Which installed themes recommend each tool.
        var uses = new Dictionary<string, List<string>>();
        foreach (var card in library)
            if (ReadmeStore.For(card.Key) is { } r)
                foreach (var t in r.Tools)
                    (uses.TryGetValue(t.Id, out var l) ? l : uses[t.Id] = []).Add(card.Name);

        cards = states
            .Select(s => new ToolCard(s, uses.GetValueOrDefault(s.Tool.Id) ?? []))
            // Updates first, then what your themes use, then the rest.
            .OrderByDescending(c => c.State.HasUpdate).ThenByDescending(c => c.UsedBy.Count > 0).ThenByDescending(c => c.State.Installed)
            .ToList();
        Tools.ItemsSource = cards;
        ShowSummary();
    }

    void ShowSummary()
    {
        var installed = cards.Count(c => c.State.Installed);
        var updates = cards.Count(c => c.State.HasUpdate);
        var missing = cards.Count(c => !c.State.Installed && c.UsedBy.Count > 0 && !c.State.Tool.IsOptional);
        Summary.Text = $"{installed} of {cards.Count} installed" +
                       (updates > 0 ? $"  ·  {updates} update{(updates == 1 ? "" : "s")} ready" : "  ·  everything is up to date") +
                       (missing > 0 ? $"  ·  {missing} your themes use {(missing == 1 ? "is" : "are")} not installed yet" : "") +
                       (checkedAt is { } at ? $"  ·  checked {at:t}" : "");
        UpdateAllButton.Visibility = updates > 0 ? Visibility.Visible : Visibility.Collapsed;
        UpdateAllText.Text = updates > 1 ? $"Update all ({updates})" : "Update";
        UpdatesFound?.Invoke(updates);
    }

    void ShowFonts()
    {
        var fonts = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        foreach (var card in library)
            if (ReadmeStore.For(card.Key) is { } r)
                foreach (var f in r.Fonts)
                    (fonts.TryGetValue(f, out var l) ? l : fonts[f] = []).Add(card.Name);
        Fonts.ItemsSource = fonts.Select(f => new FontCard(Companions.FontFor(f.Key), f.Value)).ToList();
        FontsPanel.Visibility = fonts.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
    }

    void Check_Click(object sender, RoutedEventArgs e) => _ = CheckAsync();

    async void Main_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ToolCard c || !c.Idle) return;
        var t = c.State.Tool;
        if (t.Way == InstallWay.PageOnly) { ThemeActions.OpenUrl(t.Page); return; }
        if (!c.State.Installed && t.Paid && MessageBox.Show(Window.GetWindow(this),
                $"{t.Name} is paid software with a free trial. Install the trial?", t.Name, MessageBoxButton.OKCancel, MessageBoxImage.Question) != MessageBoxResult.OK)
            return;
        await Run(c, async p => c.State.Installed ? await toolkit.UpdateAsync(c.State, installer, p) : await installer.InstallAsync(t, p));
        // A portable tool only works while it runs (Tacky Borders lives in the tray): start it.
        if (t.IsPortable && Toolkit.ProgramOf(t) is { } exe)
            try { Process.Start(new ProcessStartInfo(exe) { UseShellExecute = true, WorkingDirectory = System.IO.Path.GetDirectoryName(exe) }); } catch (Exception) { }
    }

    async void UpdateAll_Click(object sender, RoutedEventArgs e)
    {
        UpdateAllButton.IsEnabled = false;
        foreach (var c in cards.Where(c => c.State.HasUpdate).ToList())
            await Run(c, p => toolkit.UpdateAsync(c.State, installer, p));
        UpdateAllButton.IsEnabled = true;
    }

    /// <summary>Runs an install or update on a card, then reads that tool's state again.</summary>
    async Task Run(ToolCard c, Func<IProgress<string>, Task<string?>> work)
    {
        c.Idle = false;
        c.SetStatus("Starting…", false);
        string? error;
        try { error = await work(new Progress<string>(s => c.SetStatus(s, false))); }
        catch (Exception ex) { error = ex.Message; }
        var was = c.State;
        var fresh = (await Task.Run(() => toolkit.CheckAsync())).First(s => s.Tool.Id == c.State.Tool.Id);
        if (error is null && (was.Installed != fresh.Installed || was.Version != fresh.Version))
            ActivityLog.Current.Add(ActivityKind.Tool, was.Tool.Name,
                !fresh.Installed ? "Removed from this PC"
                : !was.Installed ? $"Installed{(fresh.Version is { } v ? $" version {v}" : "")}"
                : $"Updated{(was.Version is { } from ? $" from {from}" : "")}{(fresh.Version is { } to ? $" to {to}" : "")}");
        c.Update(fresh);
        c.SetStatus(error ?? (fresh.Installed ? $"Done: {c.State.Tool.Name} {fresh.Version} is ready." : "Done."), error is not null);
        c.Idle = true;
        ShowSummary();
    }

    /// <summary>Controls the tool from the app: start, stop, start with Windows, and its own parts.</summary>
    void Open_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not ToolCard c) return;
        new ToolControlWindow(c) { Owner = Window.GetWindow(this) }.ShowDialog();
        c.Refresh();
    }

    void More_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not Button { Tag: ToolCard c } b) return;
        // A menu takes its font from the button that opens it, and "…" buttons use the icon font: its letters are squares.
        var menu = new ContextMenu { PlacementTarget = b, FontFamily = Window.GetWindow(b).FontFamily, FontSize = 14 };
        void Add(string text, Action act, bool enabled = true)
        {
            var mi = new MenuItem { Header = text, IsEnabled = enabled };
            mi.Click += (_, _) => act();
            menu.Items.Add(mi);
        }
        Add($"{c.State.Tool.Name}'s page", () => ThemeActions.OpenUrl(c.State.Tool.Page));
        if (c.State.Installed && c.State.Tool.Way != InstallWay.PageOnly)
            Add("Remove from this PC…", () => _ = Remove(c), c.Idle);
        menu.IsOpen = true;
    }

    async Task Remove(ToolCard c)
    {
        var t = c.State.Tool;
        var users = c.UsedBy.Count == 0 ? "" : $"\n\n{string.Join(", ", c.UsedBy)} {(c.UsedBy.Count == 1 ? "uses" : "use")} it.";
        if (MessageBox.Show(Window.GetWindow(this), $"Remove {t.Name}?{users}", "Remove", MessageBoxButton.OKCancel, MessageBoxImage.Warning) != MessageBoxResult.OK)
            return;
        await Run(c, async p => { p.Report($"Removing {t.Name}…"); return await Toolkit.RemoveAsync(t); });
    }

    async void Font_Click(object sender, RoutedEventArgs e)
    {
        if ((sender as FrameworkElement)?.Tag is not FontCard f || !f.Idle) return;
        f.Idle = false;
        string? error;
        try { error = await installer.InstallFontAsync(f.Font, new Progress<string>(s => f.ButtonText = "…")); }
        catch (Exception ex) { error = ex.Message; }
        f.Done(error);
    }
}

/// <summary>One tool on the Toolkit page.</summary>
public sealed class ToolCard : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public ToolState State { get; private set; }
    public Companion Tool => State.Tool;
    public IReadOnlyList<string> UsedBy { get; }

    public ToolCard(ToolState state, IReadOnlyList<string> usedBy)
    {
        State = state;
        UsedBy = usedBy;
        LoadIcon();
        Refresh();
    }

    public void Update(ToolState s) { State = s; LoadIcon(); Refresh(); }

    /// <summary>Reads again whether it runs (or how many mods are on), after it was controlled.</summary>
    public void Refresh()
    {
        RunText = !State.Installed ? "" : ToolControl.KindOf(Tool) switch
        {
            ToolKind.Background => ToolControl.IsRunning(Tool) ? "Running" : "Not running",
            ToolKind.Mods => ToolControl.WindhawkMods() is { Count: > 0 } m ? $"{m.Count(x => x.Enabled)} of {m.Count} mods on" : "No mods yet",
            ToolKind.InExplorer => "On inside Explorer",
            ToolKind.InWindows => ToolControl.IsRunning(Tool) ? "On" : "Starts when you sign in",
            _ => "",
        };
        Changed(null);
    }

    public string RunText { get; private set; } = "";
    public Visibility RunVisibility => RunText.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
    public Brush RunBrush => Ui.Brush(RunText == "Not running" ? "#73FFFFFF" : "#6CCB5F");

    ImageSource? icon;
    public ImageSource? Icon { get => icon; private set { icon = value; Changed(); Changed(nameof(GlyphVisibility)); } }
    public Visibility GlyphVisibility => icon is null ? Visibility.Visible : Visibility.Collapsed;
    public Brush TileBrush => icon is null ? Ui.Gradient(Tool.Paid ? "#B8862B" : "#7A5CFF") : Ui.Brush("#14FFFFFF");
    public string Glyph => Tool.Id switch
    {
        "startallback" or "explorerpatcher" => "",
        "windhawk" => "",
        "micaforeveryone" => "",
        "rainmeter" => "",
        "winmacdock" => "",
        "tackyborders" => "",
        "winaerotweaker" => "",
        "lively" => "",
        "translucenttb" => "",
        "dwmblurglass" => "",
        "explorerblurmica" => "",
        "nilesoftshell" => "",
        _ => "",
    };

    void LoadIcon() => Icon = State.Program is { } p ? ProgramIcons.For(p) : null;

    public string ByText => $"by {Tool.Author}";
    public string UsedByText => UsedBy.Count == 0 ? "" : $"Used by {string.Join(", ", UsedBy.Distinct())}";
    public Visibility UsedByVisibility => UsedBy.Count == 0 ? Visibility.Collapsed : Visibility.Visible;

    public string PillText => State.HasUpdate ? "Update ready"
        : State.Installed ? (State.Version is { } v ? $"v{v}" : "Installed")
        : Tool.Way == InstallWay.PageOnly ? "By hand"
        : Tool.Paid ? "Paid · trial" : "Free";
    public Brush PillBrush => Ui.Brush(State.HasUpdate ? "#CC5236C4" : State.Installed ? "#B3107C10" : Tool.Paid ? "#B38A5A00" : "#33FFFFFF");

    public string MainText => State.HasUpdate ? $"Update to {State.Latest}"
        : Tool.Way == InstallWay.PageOnly ? "Get it from its page" : "Install";
    public string MainGlyph => Tool.Way == InstallWay.PageOnly ? "" : "";
    public Visibility MainVisibility => !State.Installed || State.HasUpdate ? Visibility.Visible : Visibility.Collapsed;
    /// <summary>"Settings" in words when there is room (no Install or Update button beside it).</summary>
    public Visibility OpenLabelVisibility => MainVisibility == Visibility.Visible ? Visibility.Collapsed : Visibility.Visible;
    public Visibility OpenVisibility => State.Installed && Tool.Way != InstallWay.PageOnly ? Visibility.Visible : Visibility.Collapsed;

    bool idle = true;
    public bool Idle { get => idle; set { idle = value; Changed(); } }

    string? status;
    bool statusBad;
    public string? Status => status;
    public Brush StatusBrush => Ui.Brush(statusBad ? "#FF99A4" : "#A6FFFFFF");
    public Visibility StatusVisibility => status is null ? Visibility.Collapsed : Visibility.Visible;
    public void SetStatus(string text, bool bad) { status = text; statusBad = bad; Changed(nameof(Status)); Changed(nameof(StatusBrush)); Changed(nameof(StatusVisibility)); }

    void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>One font the installed themes use.</summary>
public sealed class FontCard(FontSource font, IReadOnlyList<string> usedBy) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;
    public FontSource Font { get; } = font;
    public string Name => Font.Name;
    public string UsedBy { get; } = $"for {string.Join(", ", usedBy.Distinct())}";
    bool installed = CompanionInstaller.IsFontInstalled(font.Name);
    public Visibility InstallVisibility => installed ? Visibility.Collapsed : Visibility.Visible;
    public Visibility DoneVisibility => installed ? Visibility.Visible : Visibility.Collapsed;
    bool idle = true;
    public bool Idle { get => idle; set { idle = value; Changed(); } }
    string buttonText = "Install";
    public string ButtonText { get => buttonText; set { buttonText = value; Changed(); } }

    public void Done(string? error)
    {
        if (error is null) installed = true;
        else ButtonText = "Retry";
        Idle = true;
        Changed(null);
        if (error is not null) MessageBox.Show(error, Name, MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>A program's own icon, for its tile.</summary>
public static class ProgramIcons
{
    public static ImageSource? For(string exe)
    {
        var info = new SHFILEINFO();
        if (SHGetFileInfoW(exe, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), 0x100 /* ICON */ | 0x0 /* LARGE */) == 0 || info.hIcon == 0) return null;
        try
        {
            var img = Imaging.CreateBitmapSourceFromHIcon(info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            img.Freeze();
            return img;
        }
        catch (Exception) { return null; }
        finally { DestroyIcon(info.hIcon); }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    struct SHFILEINFO
    {
        public nint hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    static extern nint SHGetFileInfoW(string path, uint attributes, ref SHFILEINFO info, uint size, uint flags);
    [DllImport("user32.dll")] static extern bool DestroyIcon(nint icon);
}
