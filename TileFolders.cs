using System.IO;
using System.Security;
using Microsoft.VisualBasic.FileIO;

namespace FolderTiles;

/// <summary>
/// Folders for tiles the app creates itself, and the moves that fill and empty them. They live directly on the
/// desktop, so each tile's folder is an ordinary desktop folder. Moves go through the shell file API so cross-drive
/// moves, progress and errors behave like Explorer. Which folders the app made (and so may rename or remove) is
/// recorded with each tile, not guessed from the location, because the desktop also holds the user's own folders.
/// </summary>
internal static class TileFolders
{
    private const string NewFolderName = "Folder";

    private static readonly string Root = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);

    // Tile folders used to live here; they are moved to the desktop the first time the app starts.
    private static readonly string LegacyRoot = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments), "Folder Tiles");

    /// <summary>Creates an empty folder on the desktop with a name that isn't taken yet and returns its path.</summary>
    public static string CreateNew()
    {
        var path = Path.Combine(Root, NewFolderName);
        for (var n = 2; Exists(path); n++) path = Path.Combine(Root, $"{NewFolderName} {n}");

        Directory.CreateDirectory(path);
        return path;
    }

    /// <summary>
    /// The folders sitting directly on the desktop, A to Z, leaving out hidden and system ones (the shell's own
    /// bookkeeping, not something a person put there). Shortcuts and files are not folders and don't count.
    /// </summary>
    public static IReadOnlyList<string> DesktopFolders()
    {
        try
        {
            return new DirectoryInfo(Root).EnumerateDirectories()
                .Where(folder => (folder.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .Select(folder => folder.FullName)
                .Order(StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    /// <summary>
    /// The folders that don't have a tile yet: those whose name matches none of <paramref name="tileNames"/> (the
    /// folder names and display titles of the existing tiles, in any letter case). With no tiles, every folder qualifies.
    /// </summary>
    public static IReadOnlyList<string> FoldersWithoutTiles(IEnumerable<string> folders, IEnumerable<string> tileNames)
    {
        var taken = new HashSet<string>(tileNames, StringComparer.CurrentCultureIgnoreCase);
        return folders.Where(folder => !taken.Contains(Path.GetFileName(Normalize(folder)))).ToList();
    }

    /// <summary>True for a folder in the old Documents\Folder Tiles location, which only the app ever created.</summary>
    public static bool IsLegacyLocation(string folder) =>
        IsSameLocation(Path.GetDirectoryName(Normalize(folder)), LegacyRoot);

    /// <summary>Moves a tile folder from the old Documents location onto the desktop. On failure it stays where it was.</summary>
    public static RenameOutcome MoveToDesktop(string folder)
    {
        if (!Directory.Exists(folder)) return new RenameOutcome(folder);

        try
        {
            return new RenameOutcome(Move(Normalize(folder), Root));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                       or OperationCanceledException or SecurityException)
        {
            return new RenameOutcome(folder, $"{Path.GetFileName(Normalize(folder))}: {ex.Message}");
        }
    }

    /// <summary>Deletes the old Documents\Folder Tiles folder once nothing is left in it. A folder with anything in it stays.</summary>
    public static void RemoveLegacyRootIfEmpty()
    {
        try
        {
            if (Directory.Exists(LegacyRoot) && !Directory.EnumerateFileSystemEntries(LegacyRoot).Any())
                Directory.Delete(LegacyRoot);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // An empty leftover folder is harmless.
        }
    }

    /// <summary>One item moved by a drop: where it came from and where it landed.</summary>
    private sealed record MovedItem(string From, string To);

    private static IReadOnlyList<MovedItem> lastDrop = [];

    /// <summary>True while the most recent drop into a tile can still be put back.</summary>
    public static bool CanUndoLastDrop => lastDrop.Any(item => Exists(item.To));

    /// <summary>
    /// Moves dropped items into a tile and remembers them, so <see cref="UndoLastDrop"/> can put them back.
    /// Returns one message per failure.
    /// </summary>
    public static IReadOnlyList<string> Drop(string destination, IEnumerable<string> sources)
    {
        var moved = new List<MovedItem>();
        var failures = MoveInto(destination, sources, moved);
        if (moved.Count > 0) lastDrop = moved;
        return failures;
    }

    /// <summary>
    /// Moves the items of the last drop back to the folders they came from. Items that were since moved, renamed or
    /// deleted are skipped. Returns one message per failure.
    /// </summary>
    public static IReadOnlyList<string> UndoLastDrop()
    {
        var failures = new List<string>();
        var remaining = new List<MovedItem>();

        foreach (var item in lastDrop)
        {
            if (!Exists(item.To)) continue;

            var origin = Path.GetDirectoryName(item.From);
            if (origin is null || !Directory.Exists(origin))
            {
                failures.Add($"{Path.GetFileName(item.To)}: its original folder no longer exists");
                remaining.Add(item);
                continue;
            }

            var errors = MoveInto(origin, [item.To]);
            failures.AddRange(errors);
            if (errors.Count > 0) remaining.Add(item);
        }

        lastDrop = remaining; // what couldn't be restored stays undoable
        return failures;
    }

    /// <summary>Where a folder ended up after <see cref="Rename"/>, and why it couldn't be renamed if it wasn't.</summary>
    public sealed record RenameOutcome(string Path, string? Failure = null);

    private const int MaxFolderNameLength = 100;
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>The folder name a tile title becomes: characters Windows forbids replaced, no trailing dots or spaces.</summary>
    /// <returns>The name, or null when nothing usable is left (the title was only forbidden characters).</returns>
    public static string? FolderNameFor(string title)
    {
        var invalid = Path.GetInvalidFileNameChars();
        var cleaned = new string(title.Select(c => invalid.Contains(c) ? '-' : c).ToArray());
        cleaned = string.Join(' ', cleaned.Split(' ', StringSplitOptions.RemoveEmptyEntries)); // tidy repeated spaces
        if (cleaned.Length > MaxFolderNameLength) cleaned = cleaned[..MaxFolderNameLength];
        cleaned = cleaned.TrimEnd('.', ' ');

        if (cleaned.Length == 0 || cleaned.All(c => c is '-' or '.')) return null;
        return ReservedNames.Contains(cleaned) ? cleaned + "_" : cleaned;
    }

    /// <summary>
    /// Renames a folder the app created, on the desktop, so that it is called <paramref name="title"/> (made safe as a
    /// folder name, and numbered if something on the desktop already has the name). Only call this for folders the app
    /// made. The caller should stop watching the folder first. On failure the folder is left as it was.
    /// </summary>
    public static RenameOutcome Rename(string folder, string title)
    {
        var current = Normalize(folder);
        var name = FolderNameFor(title);
        if (name is null || !Directory.Exists(current)) return new RenameOutcome(folder);

        // Keep the folder where it is: a folder still in the old location is moved to the desktop first, separately.
        var parent = Path.GetDirectoryName(current) ?? Root;
        var target = Path.Combine(parent, name);
        for (var n = 2; Exists(target) && !IsSameLocation(target, current); n++) target = Path.Combine(parent, $"{name} ({n})");

        if (Path.GetFileName(current).Equals(Path.GetFileName(target), StringComparison.Ordinal)) return new RenameOutcome(current);

        try
        {
            if (IsSameLocation(target, current))
            {
                // Only the capitalisation changes, which Directory.Move refuses to do in one step.
                var temporary = Path.Combine(parent, $"{name}.renaming-{Guid.NewGuid():N}");
                Directory.Move(current, temporary);
                Directory.Move(temporary, target);
            }
            else
            {
                Directory.Move(current, target);
            }
            return new RenameOutcome(target);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or SecurityException)
        {
            return new RenameOutcome(current, $"{Path.GetFileName(current)}: {ex.Message}");
        }
    }

    /// <summary>Moves <paramref name="sources"/> into <paramref name="destination"/>; returns one message per failure.</summary>
    public static IReadOnlyList<string> MoveInto(string destination, IEnumerable<string> sources) =>
        MoveInto(destination, sources, null);

    private static IReadOnlyList<string> MoveInto(string destination, IEnumerable<string> sources, List<MovedItem>? moved)
    {
        var failures = new List<string>();
        var target = Normalize(destination);

        foreach (var source in sources.Select(Normalize))
        {
            var name = Path.GetFileName(source);
            if (IsSameLocation(Path.GetDirectoryName(source), target)) continue; // already there

            if (IsSameOrInside(target, source))
            {
                failures.Add($"{name}: can't be moved into itself");
                continue;
            }

            try
            {
                var landedAt = Move(source, target); // must run even when nobody is recording the move
                moved?.Add(new MovedItem(source, landedAt));
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or OperationCanceledException or SecurityException)
            {
                failures.Add($"{name}: {ex.Message}");
            }
        }

        return failures;
    }

    /// <summary>
    /// Puts everything back on the desktop and deletes the then-empty folder. Nothing is deleted unless every item
    /// moved out first, so a failure leaves the folder and its remaining contents as they were.
    /// </summary>
    public static IReadOnlyList<string> Dissolve(string folder)
    {
        if (!Directory.Exists(folder)) return [];

        var desktop = Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory);
        var failures = MoveInto(desktop, Directory.EnumerateFileSystemEntries(folder).ToList());
        if (failures.Count > 0) return failures;

        try
        {
            Directory.Delete(folder); // non-recursive: refuses if anything is left
            return [];
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            return [$"{Path.GetFileName(folder)}: {ex.Message}"];
        }
    }

    /// <returns>The path the item ended up at.</returns>
    private static string Move(string source, string destinationFolder)
    {
        var isDirectory = Directory.Exists(source);
        if (!isDirectory && !File.Exists(source)) throw new FileNotFoundException("It no longer exists.", source);

        var target = UniqueDestination(destinationFolder, Path.GetFileName(source), isDirectory);
        if (isDirectory)
            FileSystem.MoveDirectory(source, target, UIOption.AllDialogs, UICancelOption.ThrowException);
        else
            FileSystem.MoveFile(source, target, UIOption.AllDialogs, UICancelOption.ThrowException);
        return target;
    }

    /// <summary>"name", then "name (2)", "name (3)", … keeping the extension last.</summary>
    private static string UniqueDestination(string folder, string name, bool isDirectory)
    {
        var stem = isDirectory ? name : Path.GetFileNameWithoutExtension(name);
        var extension = isDirectory ? string.Empty : Path.GetExtension(name);

        var candidate = Path.Combine(folder, name);
        for (var n = 2; Exists(candidate); n++) candidate = Path.Combine(folder, $"{stem} ({n}){extension}");
        return candidate;
    }

    private static bool Exists(string path) => File.Exists(path) || Directory.Exists(path);

    private static string Normalize(string path) =>
        Path.GetFullPath(path).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);

    private static bool IsSameLocation(string? a, string? b) =>
        a is not null && b is not null && Normalize(a).Equals(Normalize(b), StringComparison.OrdinalIgnoreCase);

    private static bool IsSameOrInside(string candidate, string container) =>
        candidate.Equals(container, StringComparison.OrdinalIgnoreCase) ||
        candidate.StartsWith(container + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
}
