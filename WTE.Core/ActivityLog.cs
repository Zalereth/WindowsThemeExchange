using System.Text.Json;
using System.Text.Json.Serialization;

namespace WTE.Core;

/// <summary>What kind of change an activity entry is.</summary>
[JsonConverter(typeof(JsonStringEnumConverter<ActivityKind>))]
public enum ActivityKind
{
    /// <summary>A theme was applied. Undo applies the one before it.</summary>
    Applied,
    /// <summary>A pack was installed or its parts kept.</summary>
    Installed,
    /// <summary>A theme was removed from this PC.</summary>
    Removed,
    /// <summary>An app in the Toolkit was installed, updated or removed.</summary>
    Tool,
    /// <summary>Back to Windows' own look, or changes undone.</summary>
    Restored,
}

/// <summary>One thing Theme Exchange did. <see cref="Theme"/> and <see cref="Previous"/> are .theme paths, for applied themes.</summary>
public sealed record ActivityEntry(DateTime At, ActivityKind Kind, string Title, string? Detail = null, string? Theme = null, string? Previous = null)
{
    /// <summary>Whether the theme in use before this one can be put back.</summary>
    [JsonIgnore]
    public bool CanUndo => Kind == ActivityKind.Applied && Previous is { } p && File.Exists(p)
        && !string.Equals(p, Theme, StringComparison.OrdinalIgnoreCase);

    /// <summary>Whether this theme can be applied again.</summary>
    [JsonIgnore]
    public bool CanApplyAgain => Kind == ActivityKind.Applied && Theme is { } t && File.Exists(t);
}

/// <summary>
/// The history of what Theme Exchange changed on this PC, newest first, kept in %LocalAppData%\WTE\activity.json.
/// Only the last <see cref="Limit"/> entries are kept.
/// </summary>
public sealed class ActivityLog
{
    public const int Limit = 300;
    public static string DefaultPath => Path.Combine(Settings.Folder, "activity.json");

    static readonly object gate = new();
    static ActivityLog? current;

    /// <summary>The app's own log.</summary>
    public static ActivityLog Current { get { lock (gate) return current ??= Load(); } }

    /// <summary>Raised after an entry is added (on the thread that added it).</summary>
    public static event Action<ActivityEntry>? Added;

    [JsonIgnore] public string Location { get; private set; } = DefaultPath;
    public List<ActivityEntry> Entries { get; set; } = [];

    public static ActivityLog Load(string? path = null)
    {
        path ??= DefaultPath;
        try
        {
            if (File.Exists(path) && JsonSerializer.Deserialize<ActivityLog>(File.ReadAllText(path)) is { } log)
            {
                log.Location = path;
                log.Entries.RemoveAll(e => e is null || string.IsNullOrEmpty(e.Title));
                return log;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException) { }
        return new ActivityLog { Location = path };
    }

    public void Save()
    {
        lock (gate)
        {
            try
            {
                Directory.CreateDirectory(System.IO.Path.GetDirectoryName(Location)!);
                File.WriteAllText(Location, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
        }
    }

    /// <summary>Adds an entry at the top and saves.</summary>
    public ActivityEntry Add(ActivityKind kind, string title, string? detail = null, string? theme = null, string? previous = null, DateTime? at = null)
    {
        var entry = new ActivityEntry(at ?? DateTime.Now, kind, title, detail, theme, previous);
        lock (gate)
        {
            Entries.Insert(0, entry);
            if (Entries.Count > Limit) Entries.RemoveRange(Limit, Entries.Count - Limit);
        }
        Save();
        Added?.Invoke(entry);
        return entry;
    }

    public void Clear()
    {
        lock (gate) Entries.Clear();
        Save();
    }

    /// <summary>"Today", "Yesterday", the weekday within a week, or the date: the heading an entry sits under.</summary>
    public static string DayOf(DateTime at, DateTime now)
    {
        var days = (now.Date - at.Date).Days;
        return days switch
        {
            <= 0 => "Today",
            1 => "Yesterday",
            < 7 => at.ToString("dddd"),
            _ => at.Year == now.Year ? at.ToString("MMMM d") : at.ToString("MMMM d, yyyy"),
        };
    }
}
