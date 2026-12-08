using System.ComponentModel;
using System.Runtime.CompilerServices;
using System.Windows;
using System.Windows.Media;
using WTE.Core;

namespace WTE.App;

/// <summary>One variant in a card's picker.</summary>
public sealed record VariantItem(string Label, ThemeFile Theme);

/// <summary>What one card in the library shows: a theme family and the variant picked in it.</summary>
public sealed class FamilyCard : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public ThemeFamily Family { get; }
    public List<VariantItem> Variants { get; }
    public string Name => Family.Name;
    public ThemeSource Source => Family.Source;

    Credit? credit;
    /// <summary>Who made it and where it is published.</summary>
    public Credit? Credit { get => credit; set { credit = value; Changed(null); } }

    public string CreditText => credit is not null
        ? $"by {credit.Author}{(credit.SiteName is { } site ? $" · {site}" : "")}"
        : Source == ThemeSource.Windows ? "by Microsoft" : "Who made this? Add credit";
    public Brush CreditBrush => credit is not null ? Ui.Brush("#C6B8FF") : Ui.Brush("#73FFFFFF");
    public string CreditTip => credit?.Url ?? (credit is not null ? credit.ProfileOrSearch : "Credit the author and link to their page");
    public Visibility PageVisibility => credit?.Url is not null ? Visibility.Visible : Visibility.Collapsed;
    public string Key => CreditStore.KeyFor(Family);

    public FamilyCard(ThemeFamily family, Credit? credit = null)
    {
        Family = family;
        this.credit = credit;
        Variants = family.Variants
            .Select(v => new VariantItem(family.Source == ThemeSource.Aftermarket ? ThemeLibrary.VariantName(family.Name, v) : v.Name, v))
            .ToList();
        // Start on a full variant ("Dark") rather than a "NA" one (NA: no address bar, a style option in many packs).
        selected = Variants.FirstOrDefault(v => !v.Label.EndsWith(" NA", StringComparison.OrdinalIgnoreCase)) ?? Variants[0];
        LoadThumb();
    }

    VariantItem selected;
    public VariantItem Selected
    {
        get => selected;
        set
        {
            if (value is null || value == selected) return;
            selected = value;
            Changed(null); // everything below depends on it
            LoadThumb();
        }
    }

    public ThemeFile Theme => selected.Theme;

    VariantItem? applied;
    /// <summary>Marks which variant Windows is using now (<paramref name="current"/> is Windows' current theme file).</summary>
    public void MarkApplied(string? current)
    {
        applied = Variants.FirstOrDefault(v => ThemeApplier.IsCurrent(v.Theme.Path, current));
        if (applied is not null && applied != selected) { selected = applied; LoadThumb(); }
        Changed(null);
    }

    public bool IsApplied => applied is not null;
    public Visibility AppliedVisibility => IsApplied ? Visibility.Visible : Visibility.Collapsed;
    public string ApplyText => applied == selected ? "Apply again" : "Apply";

    public string SourceLabel => Source switch
    {
        // The artist who made it, by name; "Aftermarket" only until it is credited.
        ThemeSource.Aftermarket => credit?.Author ?? "Aftermarket",
        ThemeSource.Mine => "Mine",
        _ => "Windows",
    };

    public Brush SourceBrush => Source switch
    {
        ThemeSource.Aftermarket => Ui.Brush("#B794FF"),
        ThemeSource.Mine => Ui.Brush("#6CCB5F"),
        _ => Ui.Brush("#60CDFF"),
    };

    /// <summary>The tools and fonts its instructions recommend, and how many are on this PC ("Toolkit: 3 of 5 ready").</summary>
    public PackReadme? Instructions => instructions ??= ReadmeStore.For(Key);
    PackReadme? instructions;
    public void ForgetInstructions() { instructions = null; kit = null; kitRead = false; Changed(null); }

    /// <summary>The pack's parts for its tools (StartAllBack style, Windhawk mods, icons, skins), kept when it was installed.</summary>
    public PackKit? Kit { get { if (!kitRead) { kit = KitStore.For(Key); kitRead = true; } return kit; } }
    PackKit? kit;
    bool kitRead;

    /// <summary>What the setup window works from: its instructions, or an empty set when only the pack's parts are known.</summary>
    public PackReadme? SetupNotes => Instructions ?? (Kit is not null ? PackReadme.Read("") : null);

    /// <summary>The variant in use looks light (StartAllBack then gets the author's light style).</summary>
    public bool LooksLight => System.Text.RegularExpressions.Regex.IsMatch(Selected.Label, @"light|white|day", System.Text.RegularExpressions.RegexOptions.IgnoreCase);

    public (int Ready, int All)? Readiness
    {
        get
        {
            if (Instructions is not { HasSetup: true } && Kit is null) return null;
            var r = Instructions ?? PackReadme.Read("");
            var tools = r.Tools.ToList();
            foreach (var id in Kit?.ToolIds() ?? []) if (Companions.ById(id) is { } c && !tools.Contains(c)) tools.Add(c);
            tools.RemoveAll(t => t.IsOptional && !CompanionInstaller.IsInstalled(t)); // not having xoblite is not "missing"
            // Alternatives count once: one of "StartAllBack or ExplorerPatcher" is enough.
            var grouped = tools.GroupBy(t => r.Choices.FirstOrDefault(g => g.Contains(t.Id)) is { } g ? string.Join("|", g) : t.Id).ToList();
            var ready = grouped.Count(g => g.Any(t => t.Way == InstallWay.PageOnly || CompanionInstaller.IsInstalled(t)))
                        + r.Fonts.Count(CompanionInstaller.IsFontInstalled);
            // The pack's own parts count once, set or not.
            var kitSet = Kit is null ? 0 : App.Settings.ActiveKit == Key ? 1 : 0;
            return (ready + kitSet, grouped.Count + r.Fonts.Count + (Kit is null ? 0 : 1));
        }
    }

    public string ToolkitText => Readiness is { } x ? x.Ready == x.All ? $"Toolkit ready: {x.All} apps and fonts" : $"Toolkit: {x.Ready} of {x.All} ready · finish setup" : "";
    public Brush ToolkitBrush => Readiness is { } x && x.Ready == x.All ? Ui.Brush("#6CCB5F") : Ui.Brush("#C6B8FF");
    public Visibility ToolkitVisibility => Readiness is null ? Visibility.Collapsed : Visibility.Visible;

    public Visibility VariantPickerVisibility => Variants.Count > 1 ? Visibility.Visible : Visibility.Collapsed;

    public string Summary
    {
        get
        {
            var parts = new List<string>();
            if (Variants.Count > 1) parts.Add($"{Variants.Count} variants");
            if (Theme.AppMode is not null) parts.Add(Theme.AppMode == "Dark" ? "Dark" : "Light");
            if (Theme.HasCursors) parts.Add("cursors");
            if (Theme.HasIcons) parts.Add("icons");
            if (Theme.HasSounds) parts.Add("sounds");
            return parts.Count == 0 ? "Wallpaper and colors" : string.Join(" · ", parts);
        }
    }

    bool DarkApps => Theme.AppMode is null or "Dark";
    bool DarkSystem => Theme.SystemMode is null or "Dark";

    public Brush AccentBrush => Ui.Brush(Theme.Accent ?? "#0078D4");
    public Brush WindowBrush => Ui.Brush(DarkApps ? "#F0202020" : "#F0F9F9F9");
    public Brush InkBrush => Ui.Brush(DarkApps ? "#FFFFFF" : "#1A1A1A");
    public Brush TaskbarBrush => Ui.Brush(DarkSystem ? "#E61C1C1C" : "#E6F0F0F0");
    public Brush Backdrop => Ui.Gradient(Theme.Accent ?? "#0078D4");

    ImageSource? thumb;
    public ImageSource? Thumb { get => thumb; private set { thumb = value; Changed(); Changed(nameof(MockVisibility)); } }

    /// <summary>The little window and taskbar drawn over the picture. Aftermarket packs ship screenshots of the style itself
    /// as their wallpaper, so it is hidden there.</summary>
    public Visibility MockVisibility => Theme.IsAftermarket && thumb is not null ? Visibility.Collapsed : Visibility.Visible;

    async void LoadThumb()
    {
        var t = Theme;
        var img = await Thumbs.LoadAsync(t.Wallpaper, 600);
        if (t == Theme) Thumb = img;
    }

    /// <summary>Whether the picked variant will work here, as a line of text with an icon and a color.</summary>
    (string Text, string Glyph, string Color) Fit
    {
        get
        {
            var t = Theme;
            var running = App.Machine.Release;
            if (t.StyleMissing) return ("Its visual style file is missing", "", "#FF99A4");
            if (t.MadeFor is not null)
            {
                var fit = Compatibility.Check(t.MadeFor, running);
                var ok = fit is Core.Fit.Same or Core.Fit.SameFamily;
                return (Compatibility.Describe(fit, t.MadeFor), ok ? "" : "", ok ? "#6CCB5F" : "#FCE100");
            }
            if (t.IsAftermarket && !App.Patcher.CanLoadAftermarket) return ("Apply sets up SecureUxTheme for you", "", "#A6FFFFFF");
            if (t.IsAftermarket) return ($"Check that it supports {running?.Name ?? "your Windows"}", "", "#A6FFFFFF");
            if (Source == ThemeSource.Windows) return ("Built into Windows", "", "#6CCB5F");
            return ("Uses Windows' own style: works on any release", "", "#6CCB5F");
        }
    }

    /// <summary>
    /// The pill on the card, only when there is something to know: the release it was made for, or a problem. Themes that use
    /// Windows' own style, and styles that don't say which release they are for, show nothing.
    /// </summary>
    public string FitShort
    {
        get
        {
            var t = Theme;
            if (t.StyleMissing) return "Style file missing";
            if (t.MadeFor is null) return "";
            return Compatibility.Check(t.MadeFor, App.Machine.Release) switch
            {
                Core.Fit.Same or Core.Fit.SameFamily => $"Made for {t.MadeFor.Name}",
                Core.Fit.Older => $"Made for {t.MadeFor.Name} · may break",
                Core.Fit.Newer => $"For newer Windows ({t.MadeFor.Name})",
                _ => "",
            };
        }
    }
    public Visibility FitVisibility => FitShort.Length > 0 ? Visibility.Visible : Visibility.Collapsed;

    public string ToolkitShort => Readiness is { } x ? x.Ready == x.All ? "Toolkit ready" : $"Toolkit {x.Ready} of {x.All} · finish" : "";

    /// <summary>"Delta · Dark" for the banner of the theme in use.</summary>
    public string HeroTitle => Variants.Count > 1 && !Selected.Label.Equals(Name, StringComparison.OrdinalIgnoreCase) ? $"{Name} · {Selected.Label}" : Name;

    public string FitText => Fit.Text;
    public string FitGlyph => Fit.Glyph;
    public Brush FitBrush => Ui.Brush(Fit.Color);

    void Changed([CallerMemberName] string? name = null) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}
