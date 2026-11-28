using System.Diagnostics;
using System.IO;

namespace FolderTiles;

/// <summary>
/// Where the app keeps what it must remember: the tile layout and the settings. They live in a folder under Documents
/// rather than in AppData: a program that runs with a private, redirected copy of AppData (as happens when it is
/// started from inside another packaged app) would otherwise see different files from the same program started
/// normally, and the tiles would seem to vanish. Documents is the same for everyone, is backed up with it, and the
/// files there are easy to find and copy. Logs stay in AppData, which is the right place for them.
/// </summary>
internal static class DataFiles
{
    private static readonly string[] Names = ["layout.json", "settings.json"];

    private static readonly string OldFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FolderTiles");

    /// <summary>The folder holding the layout and settings.</summary>
    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Folder Tiles Settings");

    // Runs once, the first time any file is asked for, so nothing can read before the move has been done.
    private static readonly Lazy<bool> MovedFromAppData = new(MoveFromAppData);

    /// <summary>The full path of one of the data files (such as "layout.json").</summary>
    public static string PathOf(string fileName)
    {
        _ = MovedFromAppData.Value;
        return Path.Combine(Folder, fileName);
    }

    // Brings the files from their old home across the first time the new folder doesn't have them. The old files stay
    // where they were, as a backup. A file already in the new folder is never replaced.
    private static bool MoveFromAppData()
    {
        try
        {
            Directory.CreateDirectory(Folder);
            foreach (var name in Names)
            {
                var from = Path.Combine(OldFolder, name);
                var to = Path.Combine(Folder, name);
                if (File.Exists(from) && !File.Exists(to))
                {
                    File.Copy(from, to);
                    Trace.TraceInformation($"Folder Tiles: moved {name} to {Folder}");
                }
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Folder Tiles: couldn't set up the data folder '{Folder}': {ex.Message}");
        }
        return true;
    }
}
