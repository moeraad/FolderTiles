using System.Diagnostics;
using System.IO;
using System.Text.Json;

namespace FolderTiles;

/// <summary>
/// A saved tile: where it sits on the desktop host (device-independent pixels from its top-left corner) and the
/// name the user gave it, if any. A pinned tile is shown as its expanded panel at the given size, with X and Y as the
/// panel's top-left corner. Color is the name of a <see cref="TilePalette"/> colour (null for the default). Managed
/// marks a folder the app created (it may rename it and remove it with its tile); a folder the user pinned as a tile is
/// never touched. Transparency is how see-through this tile is, from 0 (solid) up (null: follow the default in the
/// settings). Files saved before titles, pinning, colours, the flag or transparency existed load without them.
/// </summary>
public sealed record TilePosition(
    double X, double Y, string? Title = null, bool Pinned = false, double PanelWidth = 0, double PanelHeight = 0,
    string? Color = null, bool Managed = false, double? Transparency = null);

/// <summary>Remembers tile positions (keyed by folder path) in layout.json, in the app's data folder (see <see cref="DataFiles"/>).</summary>
internal static class TileLayoutStore
{
    private static readonly string FilePath = DataFiles.PathOf("layout.json");

    private const int ReadAttempts = 5;
    private static readonly TimeSpan ReadRetryDelay = TimeSpan.FromMilliseconds(150);

    /// <summary>
    /// True when a layout file exists but couldn't be read. Saving is refused meanwhile: writing the (empty) layout
    /// we fell back on would replace the user's real one.
    /// </summary>
    public static bool LoadFailed { get; private set; }

    /// <summary>
    /// Saved positions. The file is retried briefly because antivirus, a sync client or a slow disk can hold it for a
    /// moment; if it still can't be read the layout is empty and <see cref="LoadFailed"/> is set.
    /// </summary>
    public static IReadOnlyDictionary<string, TilePosition> Load()
    {
        var empty = new Dictionary<string, TilePosition>(StringComparer.OrdinalIgnoreCase);
        LoadFailed = false;
        if (!File.Exists(FilePath)) return empty;

        for (var attempt = 1; ; attempt++)
        {
            try
            {
                var saved = JsonSerializer.Deserialize<Dictionary<string, TilePosition>>(File.ReadAllText(FilePath));
                return saved is null ? empty : new Dictionary<string, TilePosition>(saved, StringComparer.OrdinalIgnoreCase);
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or JsonException)
            {
                Trace.TraceWarning($"Folder Tiles: couldn't read layout file '{FilePath}' (attempt {attempt}): {ex.Message}");
                if (attempt < ReadAttempts)
                {
                    Thread.Sleep(ReadRetryDelay);
                    continue;
                }

                LoadFailed = true;
                return empty;
            }
        }
    }

    /// <summary>Writes the layout via a temp file so a crash can't leave a half-written file behind.</summary>
    public static void Save(IReadOnlyDictionary<string, TilePosition> layout)
    {
        if (LoadFailed)
        {
            Trace.TraceWarning("Folder Tiles: not saving the layout because the saved one couldn't be read.");
            return;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            var temp = FilePath + ".tmp";
            File.WriteAllText(temp, JsonSerializer.Serialize(layout, new JsonSerializerOptions { WriteIndented = true }));
            File.Move(temp, FilePath, overwrite: true);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Losing a position is not worth interrupting the user; the tile keeps working for this session.
            Trace.TraceWarning($"Folder Tiles: couldn't save layout to '{FilePath}': {ex.Message}");
        }
    }
}
