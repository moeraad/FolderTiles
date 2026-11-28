using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace FolderTiles;

/// <summary>
/// Settings that apply to the whole app, kept in settings.json in the app's data folder (see <see cref="DataFiles"/>): the default tile transparency
/// (each tile can have its own) and which apps the user took out of the app drawer.
/// </summary>
internal static class AppSettings
{
    public const double MaxTransparency = 0.7; // beyond this the tiles get hard to see at all
    private const double DefaultTransparency = 0.2;

    private sealed record Stored(
        double TileTransparency = DefaultTransparency, string[]? RemovedApps = null, string[]? AppOrder = null,
        Dictionary<string, double[]>? ButtonPositions = null, ShortcutEntry[]? Shortcuts = null, bool HintSeen = false,
        Dictionary<string, ButtonLook>? ButtonLooks = null, string[]? PinnedApps = null);

    private static readonly string FilePath = DataFiles.PathOf("settings.json");

    private static Stored stored = Load();
    private static IReadOnlySet<string> removedApps = ToSet(stored.RemovedApps);

    /// <summary>
    /// How see-through a tile is when it has no setting of its own, from 0 (solid) to <see cref="MaxTransparency"/>.
    /// It used to be the one setting for every tile; now it only fills in for tiles never set individually, and is read
    /// from the settings file but no longer changed by the app.
    /// </summary>
    public static double TileTransparency => stored.TileTransparency;

    /// <summary>
    /// Apps (by their Apps-folder id) the user removed from the app drawer. Apps installed later are not in it, so
    /// they appear in the drawer on their own. Replaced, never changed in place, so a copy taken earlier stays valid.
    /// </summary>
    public static IReadOnlySet<string> RemovedApps => removedApps;

    /// <summary>
    /// The order the user gave the drawer's apps (by Apps-folder id), first to last. Apps not in it, such as ones
    /// installed later, come after these in alphabetical order. Empty until the user rearranges something.
    /// </summary>
    public static IReadOnlyList<string> AppOrder => stored.AppOrder ?? [];

    /// <summary>Saves the order of the drawer's apps; see <see cref="AppOrder"/>.</summary>
    public static void SetAppOrder(IEnumerable<string> appIds)
    {
        stored = stored with { AppOrder = appIds.Distinct(StringComparer.OrdinalIgnoreCase).ToArray() };
        Save();
    }

    /// <summary>
    /// Where the user dragged one of the round desktop buttons ("launcher", "bell", "recycle"): the top-left corner of the
    /// round button in device-independent pixels, or null if it was never moved and sits in its usual place.
    /// </summary>
    public static System.Windows.Point? ButtonPosition(string key) =>
        stored.ButtonPositions is { } positions && positions.TryGetValue(key, out var xy) && xy.Length == 2
            ? new System.Windows.Point(xy[0], xy[1])
            : null;

    public static void SetButtonPosition(string key, System.Windows.Point position)
    {
        var positions = new Dictionary<string, double[]>(stored.ButtonPositions ?? [], StringComparer.OrdinalIgnoreCase)
        {
            [key] = [position.X, position.Y],
        };
        stored = stored with { ButtonPositions = positions };
        Save();
    }

    /// <summary>The apps (by Apps-folder id) the user pinned to the top row of the drawer, in the order they were pinned.</summary>
    public static IReadOnlyList<string> PinnedApps => stored.PinnedApps ?? [];

    public static bool IsPinned(string appId) => PinnedApps.Contains(appId, StringComparer.OrdinalIgnoreCase);

    /// <summary>Pins the app to the drawer's top row, or takes it off again if it is already there.</summary>
    public static void TogglePinned(string appId)
    {
        var pinned = IsPinned(appId)
            ? PinnedApps.Where(id => !id.Equals(appId, StringComparison.OrdinalIgnoreCase))
            : PinnedApps.Append(appId);
        stored = stored with { PinnedApps = pinned.ToArray() };
        Save();
    }

    /// <summary>
    /// How the user changed the label and colour of one of the app's own round buttons ("launcher", "bell", "recycle"),
    /// or null when it still looks as it came.
    /// </summary>
    public static ButtonLook? ButtonLookOf(string key) =>
        stored.ButtonLooks is { } looks && looks.TryGetValue(key, out var look) ? look : null;

    /// <summary>Saves a button's look, or with null puts it back as it came.</summary>
    public static void SetButtonLook(string key, ButtonLook? look)
    {
        var looks = new Dictionary<string, ButtonLook>(stored.ButtonLooks ?? [], StringComparer.OrdinalIgnoreCase);
        if (look is null) looks.Remove(key);
        else looks[key] = look;
        stored = stored with { ButtonLooks = looks.Count == 0 ? null : looks };
        Save();
        ButtonLooksChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Raised on the UI thread after <see cref="SetButtonLook"/>, so the buttons can redraw.</summary>
    public static event EventHandler? ButtonLooksChanged;

    /// <summary>Whether the one-time "right-click the launcher" hint has been shown.</summary>
    public static bool HintSeen => stored.HintSeen;

    public static void MarkHintSeen()
    {
        stored = stored with { HintSeen = true };
        Save();
    }

    /// <summary>Puts every round button back in its usual place.</summary>
    public static void ResetButtonPositions()
    {
        stored = stored with { ButtonPositions = null };
        Save();
        ButtonPositionsReset?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>
    /// The user's own round buttons, in the order they were made. Before anything has been saved this is the two that
    /// come with the app: This PC and Documents. They are ordinary buttons, and once the list has been saved (after any
    /// add, edit or removal) it is the whole truth, so removing one means it stays gone.
    /// </summary>
    public static IReadOnlyList<ShortcutEntry> Shortcuts => stored.Shortcuts ?? DefaultShortcuts;

    private static readonly ShortcutEntry[] DefaultShortcuts =
    [
        new("this-pc", "This PC", "shell:MyComputerFolder", "computer", Color: "Blue"),
        new("documents", "Documents", "shell:Personal", "document", Color: "Green"),
    ];

    public static void SaveShortcuts(IEnumerable<ShortcutEntry> shortcuts)
    {
        stored = stored with { Shortcuts = shortcuts.ToArray() };
        Save();
        ShortcutsChanged?.Invoke(null, EventArgs.Empty);
    }

    /// <summary>Raised on the UI thread after the buttons were added to, changed or removed.</summary>
    public static event EventHandler? ShortcutsChanged;

    /// <summary>Raised on the UI thread after <see cref="ResetButtonPositions"/>, so the buttons can move back.</summary>
    public static event EventHandler? ButtonPositionsReset;

    /// <summary>Raised on the UI thread after an app is removed from or put back in the drawer.</summary>
    public static event EventHandler? RemovedAppsChanged;

    /// <summary>Takes an app out of the app drawer. It stays installed; <see cref="RestoreApp"/> puts it back.</summary>
    public static void RemoveApp(string appId) => RemoveApps([appId]);

    public static void RestoreApp(string appId) => RestoreApps([appId]);

    /// <summary>Takes several apps out of the drawer at once: one save and one change notification, however many.</summary>
    public static void RemoveApps(IEnumerable<string> appIds) => SetRemoved(removedApps.Concat(appIds));

    /// <summary>Puts several apps back into the drawer at once.</summary>
    public static void RestoreApps(IEnumerable<string> appIds)
    {
        var restored = new HashSet<string>(appIds, StringComparer.OrdinalIgnoreCase);
        SetRemoved(removedApps.Where(id => !restored.Contains(id)));
    }

    private static void SetRemoved(IEnumerable<string> ids)
    {
        removedApps = ToSet(ids);
        stored = stored with { RemovedApps = removedApps.Order(StringComparer.OrdinalIgnoreCase).ToArray() };
        Save();
        RemovedAppsChanged?.Invoke(null, EventArgs.Empty);
    }

    private static IReadOnlySet<string> ToSet(IEnumerable<string>? ids) =>
        new HashSet<string>(ids ?? [], StringComparer.OrdinalIgnoreCase);

    private static Stored Load()
    {
        try
        {
            if (!File.Exists(FilePath)) return new Stored();
            var loaded = JsonSerializer.Deserialize<Stored>(File.ReadAllText(FilePath)) ?? new Stored();
            return loaded with { TileTransparency = Math.Clamp(loaded.TileTransparency, 0, MaxTransparency) };
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
        {
            Trace.TraceWarning($"Folder Tiles: ignoring unreadable settings file '{FilePath}': {ex.Message}");
            return new Stored();
        }
    }

    private static void Save()
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(stored));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Folder Tiles: couldn't save settings to '{FilePath}': {ex.Message}");
        }
    }
}
