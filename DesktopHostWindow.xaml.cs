using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace FolderTiles;

/// <summary>Transparent window covering the work area that lives on the desktop layer and holds the folder tiles.</summary>
public partial class DesktopHostWindow : Window
{
    // Starting spots for tiles that have never been placed: columns down the right edge.
    private const double EdgeMargin = 40;
    private const double TileWidth = 112;
    private const double TidyGap = 16;     // between tiles when they are tidied into rows
    private const double RowPitch = 150;
    private const double ColumnPitch = 136;

    private static readonly TimeSpan[] RestoreRetryDelays =
        [TimeSpan.FromSeconds(1), TimeSpan.FromSeconds(3), TimeSpan.FromSeconds(8), TimeSpan.FromSeconds(20)];

    private const double TilePopStagger = 40;  // milliseconds between one restored tile and the next
    private const double MaxPopDelay = 600;    // so a desktop full of tiles still finishes quickly
    private readonly DispatcherTimer restoreTimer;
    private readonly List<string> startupFolders;
    private int restoreAttempts;
    private readonly List<FolderTile> tiles = new();
    private readonly List<FolderTile> stacking = new(); // bottom to top; a tile's ZIndex is its position here
    private int rowsPerColumn;
    private double areaWidth;
    private readonly TileSelection selection = new();
    private readonly MarqueeSelector marquee;
    private IReadOnlyDictionary<string, TilePosition> layout = TileLayoutStore.Load();
    private IntPtr handle;

    /// <summary>The title and folder of every tile, for the keyboard switcher.</summary>
    public IReadOnlyList<(string Title, string Folder)> TileList() =>
        tiles.Select(tile => (tile.DisplayTitle, tile.FolderPath)).ToList();

    public DesktopHostWindow(IEnumerable<string> folders)
    {
        InitializeComponent();
        marquee = new MarqueeSelector(Surface, selection, () => tiles);

        SizeToWorkArea();

        // Tiles are the folders named on the command line plus every tile saved from earlier sessions.
        startupFolders = folders.ToList();
        restoreTimer = new DispatcherTimer(DispatcherPriority.Background, Dispatcher);
        restoreTimer.Tick += (_, _) => RetryRestore();
        if (RestoreTiles() > 0) ScheduleRestoreRetry();

        // Saved positions may be off-screen if the resolution changed; pull them back once sizes are known.
        Loaded += (_, _) => tiles.ForEach(tile => PlaceInside(tile, new Point(Canvas.GetLeft(tile), Canvas.GetTop(tile))));

        Closed += (_, _) =>
        {
            restoreTimer.Stop();
            DesktopLayer.Unregister(handle);
            marquee.Stop();
            DisplayWatcher.WorkAreaChanged -= OnWorkAreaChanged;
        };
    }

    /// <summary>
    /// Adds a tile for every folder that should have one and doesn't yet. Returns how many couldn't be added
    /// (the layout file unreadable, or a folder not reachable), so the caller can try again shortly.
    /// </summary>
    private int RestoreTiles()
    {
        if (TileLayoutStore.LoadFailed) layout = TileLayoutStore.Load();

        var added = new List<FolderTile>();
        var notFound = 0;
        var index = tiles.Count;
        foreach (var folder in startupFolders.Concat(layout.Keys).Distinct(StringComparer.OrdinalIgnoreCase))
        {
            if (tiles.Any(tile => tile.FolderPath.Equals(folder, StringComparison.OrdinalIgnoreCase))) continue;
            if (!Directory.Exists(folder))
            {
                notFound++;
                continue;
            }

            added.Add(AddTile(folder, layout.TryGetValue(folder, out var saved) ? saved : DefaultPosition(index++)));
        }

        var failedLoad = TileLayoutStore.LoadFailed;

        // Tiles pop in one after another, so starting the app feels like the desktop being laid out.
        for (var i = 0; i < added.Count; i++)
            Motion.PopIn(added[i], TimeSpan.FromMilliseconds(Math.Min(i * TilePopStagger, MaxPopDelay)));

        // Folders from earlier versions live in Documents and may still be called "Folder 3"; put them on the desktop
        // and give them their tile's name. Not while the layout is unreadable: the moves couldn't be saved and the
        // layout would lose track of the folders.
        if (!failedLoad && added.Count > 0)
        {
            MoveLegacyFoldersToDesktop(added);
            SyncFolderNames(added);
        }

        Trace.TraceInformation($"Folder Tiles: tiles restored: {added.Count} added, {tiles.Count} shown, " +
                               $"{notFound} folders not found, layout unreadable: {failedLoad}, attempt {restoreAttempts}");

        // Tiles added after the window is up still have to be pulled inside the screen once they have a size.
        if (IsLoaded)
            Dispatcher.BeginInvoke(() => added.ForEach(tile => PlaceInside(tile, new Point(Canvas.GetLeft(tile), Canvas.GetTop(tile)))),
                DispatcherPriority.Loaded);

        return notFound + (failedLoad ? 1 : 0);
    }

    // A folder that is missing right at startup (a drive or sync client that isn't ready yet) may appear a moment
    // later, so look again a few times before giving up; a tile whose folder was really deleted just stays absent.
    private void ScheduleRestoreRetry()
    {
        if (restoreAttempts >= RestoreRetryDelays.Length) return;

        restoreTimer.Interval = RestoreRetryDelays[restoreAttempts++];
        restoreTimer.Start();
    }

    private void RetryRestore()
    {
        restoreTimer.Stop();
        if (RestoreTiles() > 0) ScheduleRestoreRetry();
    }

    private void SizeToWorkArea()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left;
        Top = area.Top;
        Width = area.Width;
        Height = area.Height;

        rowsPerColumn = Math.Max(1, (int)((area.Height - 2 * EdgeMargin) / RowPitch));
        areaWidth = area.Width;
    }

    /// <summary>
    /// Follows a resolution, DPI or taskbar change: resizes the window and pulls tiles back on screen. Saved positions
    /// are left alone, so tiles return to where they were if the old display setup comes back.
    /// </summary>
    private void OnWorkAreaChanged(object? sender, EventArgs e)
    {
        SizeToWorkArea();
        DesktopLayer.TryAttach(handle, PixelBounds());
        tiles.ForEach(tile => PlaceInside(tile, new Point(Canvas.GetLeft(tile), Canvas.GetTop(tile))));
    }

    private Int32Rect PixelBounds()
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        return new Int32Rect(
            (int)Math.Round(Left * dpi.DpiScaleX), (int)Math.Round(Top * dpi.DpiScaleY),
            (int)Math.Round(Width * dpi.DpiScaleX), (int)Math.Round(Height * dpi.DpiScaleY));
    }

    private TilePosition DefaultPosition(int index) => new(
        areaWidth - EdgeMargin - TileWidth - index / rowsPerColumn * ColumnPitch,
        EdgeMargin + index % rowsPerColumn * RowPitch);

    /// <summary>Creates a new empty folder tile in the first free starting slot.</summary>
    public void AddNewTile()
    {
        try
        {
            var folder = TileFolders.CreateNew();
            // Saving the entry is what makes the tile persistent; Managed records that the app made this folder.
            var tile = AddTile(folder, FirstFreePosition() with { Managed = true });
            Motion.PopIn(tile);
            Remember(tile);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            MessageBox.Show($"Couldn't create a tile:\n{ex.Message}", "Folder Tiles",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// Makes a tile for every folder on the desktop that doesn't have one yet: any folder whose name differs from all
    /// the existing tiles' names. With no tiles (a fresh install) that is every folder. These are the user's own
    /// folders, so the tiles are not marked as app-made: removing or renaming one never touches the folder itself.
    /// </summary>
    /// <returns>How many tiles were added.</returns>
    public int SyncFromDesktop()
    {
        var tileNames = tiles.SelectMany(tile => new[] { Path.GetFileName(tile.FolderPath.TrimEnd('\\', '/')), tile.DisplayTitle });
        var missing = TileFolders.FoldersWithoutTiles(TileFolders.DesktopFolders(), tileNames)
            .Where(folder => !tiles.Any(tile => tile.FolderPath.Equals(folder, StringComparison.OrdinalIgnoreCase)))
            .ToList();

        var added = new List<FolderTile>();
        foreach (var folder in missing)
        {
            // Each new tile takes the next free slot, so they fill in rather than pile up.
            var tile = AddTile(folder, FirstFreePosition());
            Motion.PopIn(tile, TimeSpan.FromMilliseconds(Math.Min(added.Count * TilePopStagger, MaxPopDelay)));
            added.Add(tile);
        }

        if (added.Count > 0) Remember(added); // one write for all of them
        return added.Count;
    }

    private TilePosition FirstFreePosition()
    {
        for (var index = 0; ; index++)
        {
            var candidate = DefaultPosition(index);
            var isTaken = tiles.Any(tile =>
                Math.Abs(Canvas.GetLeft(tile) - candidate.X) < TileWidth / 2 &&
                Math.Abs(Canvas.GetTop(tile) - candidate.Y) < RowPitch / 2);
            if (!isTaken) return candidate;
        }
    }

    private FolderTile AddTile(string folder, TilePosition entry)
    {
        var tile = new FolderTile
        {
            CustomTitle = entry.Title, ColorName = entry.Color, Transparency = entry.Transparency, FolderPath = folder,
            IsManaged = entry.Managed || TileFolders.IsLegacyLocation(folder), // anything in the old location was made by the app
        };
        if (entry.Pinned) tile.SetPinned(true, new Size(entry.PanelWidth, entry.PanelHeight));
        Canvas.SetLeft(tile, entry.X);
        Canvas.SetTop(tile, entry.Y);
        TileDrag.Enable(tile, tile.IsDragHandle, Surface, selection, Remember, tile.Expand);
        tile.LayoutChanged += (_, _) => Remember(tile);
        tile.RemoveRequested += async (_, _) =>
        {
            await Motion.FadeOutAsync(tile); // the tile shrinks away before its folder is emptied
            RemoveTile(tile);
        };
        tile.RenameRequested += (_, _) => RenameTile(tile);
        tile.ArrangeRequested += (_, command) => Arrange(command);

        // Pressing a tile brings it in front of any tile it overlaps. Presses on the tile's square or a pinned panel's
        // title row are handled by TileDrag first, so this has to listen to handled presses too.
        tile.AddHandler(PreviewMouseDownEvent, new MouseButtonEventHandler((_, _) => BringToFront(tile)),
            handledEventsToo: true);

        // Where a tile starts in the stack: saved pinned panels above the small tiles (they are big and would
        // otherwise cover them); after that, pressing a tile is what reorders things.
        tiles.Add(tile);
        stacking.Insert(entry.Pinned ? stacking.Count : stacking.FindLastIndex(other => !other.IsPinned) + 1, tile);
        Surface.Children.Add(tile);
        ApplyStacking();
        return tile;
    }

    /// <summary>Moves <paramref name="tile"/> to the top of the stack; the others keep their relative order.</summary>
    private void BringToFront(FolderTile tile)
    {
        if (stacking.Count > 0 && stacking[^1] == tile) return;

        stacking.Remove(tile);
        stacking.Add(tile);
        ApplyStacking();
    }

    // The ZIndex values are rewritten from the stack every time (0 for the bottom tile up to count - 1), so they
    // never grow however often tiles are brought forward, added or removed.
    private void ApplyStacking()
    {
        for (var i = 0; i < stacking.Count; i++) Panel.SetZIndex(stacking[i], i);
    }

    /// <summary>
    /// Lines every tile up in tidy rows, in one step, and offers to take it back. Tiles that show their contents are
    /// larger than plain ones, so the rows are packed by each tile's real size and nothing ends up overlapping.
    /// </summary>
    public void TidyTiles()
    {
        if (tiles.Count < 2) return;

        var before = tiles.Select(tile => new Point(Canvas.GetLeft(tile), Canvas.GetTop(tile))).ToList();
        var sizes = tiles.Select(tile => new Size(
            tile.ActualWidth > 0 ? tile.ActualWidth : ColumnPitch, tile.ActualHeight > 0 ? tile.ActualHeight : RowPitch)).ToList();
        var area = new Rect(EdgeMargin, EdgeMargin, Math.Max(ColumnPitch, areaWidth - 2 * EdgeMargin), ActualHeight);

        var tidied = TileArranger.Tidy(before, sizes, area, TidyGap, RowPitch);
        var snapshot = tiles.ToList();
        for (var i = 0; i < snapshot.Count; i++) PlaceInside(snapshot[i], tidied[i]);
        Remember(snapshot);

        UndoToast.Show("Tiles tidied",
            undo: () =>
            {
                for (var i = 0; i < snapshot.Count; i++) PlaceInside(snapshot[i], before[i]);
                Remember(snapshot);
            },
            expired: () => { });
    }

    /// <summary>Applies an alignment or spacing command to the selected tiles and saves where they ended up.</summary>
    private void Arrange(ArrangeCommand command)
    {
        var chosen = tiles.Where(selection.Contains).ToList();
        if (chosen.Count < 2) return;

        var positions = chosen.Select(tile => new Point(Canvas.GetLeft(tile), Canvas.GetTop(tile))).ToList();
        var arranged = TileArranger.Arrange(command, positions, new Size(ColumnPitch, RowPitch));
        for (var i = 0; i < chosen.Count; i++) PlaceInside(chosen[i], arranged[i]);

        Remember(chosen);
    }

    private void RenameTile(FolderTile tile)
    {
        var name = RenameWindow.Ask(tile.DisplayTitle);
        if (name is null) return;

        tile.CustomTitle = name;
        SyncFolderNames([tile]);
        Remember(tile);
    }

    /// <summary>Renames each app-made tile's folder to match its title.</summary>
    private void SyncFolderNames(IEnumerable<FolderTile> candidates) => RelocateFolders(
        candidates,
        tile => tile.IsManaged && !string.IsNullOrWhiteSpace(tile.CustomTitle),
        tile => TileFolders.Rename(tile.FolderPath, tile.CustomTitle!),
        "renamed to match their tile");

    /// <summary>Moves tile folders still in the old Documents location onto the desktop.</summary>
    private void MoveLegacyFoldersToDesktop(IEnumerable<FolderTile> candidates)
    {
        RelocateFolders(candidates, tile => TileFolders.IsLegacyLocation(tile.FolderPath),
            tile => TileFolders.MoveToDesktop(tile.FolderPath), "moved to the desktop");
        TileFolders.RemoveLegacyRootIfEmpty();
    }

    /// <summary>
    /// Moves or renames the folders of the eligible tiles and carries each tile's saved layout entry over to the new
    /// path. A tile whose folder can't be moved keeps working where it was and is reported.
    /// </summary>
    private void RelocateFolders(
        IEnumerable<FolderTile> candidates, Func<FolderTile, bool> isEligible,
        Func<FolderTile, TileFolders.RenameOutcome> relocate, string what)
    {
        var failures = new List<string>();
        var moved = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase); // old path -> new path

        foreach (var tile in candidates.ToList())
        {
            if (!isEligible(tile)) continue;

            var oldPath = tile.FolderPath;
            tile.ReleaseFolder(); // a watched folder can't be moved
            var outcome = relocate(tile);
            tile.RebindTo(outcome.Path);

            if (outcome.Failure is not null) failures.Add(outcome.Failure);
            else if (!outcome.Path.Equals(oldPath, StringComparison.OrdinalIgnoreCase)) moved[oldPath] = outcome.Path;
        }

        if (moved.Count > 0)
        {
            layout = new Dictionary<string, TilePosition>(
                layout.Where(entry => !moved.ContainsKey(entry.Key)), StringComparer.OrdinalIgnoreCase);
            Remember(tiles.Where(tile => moved.ContainsValue(tile.FolderPath)));
        }

        if (failures.Count > 0)
        {
            MessageBox.Show($"Some folders couldn't be {what}:\n\n{string.Join("\n", failures)}",
                "Folder Tiles", MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// Removes a tile. A folder the app created has its contents put back on the desktop first; a folder that was
    /// just pinned as a tile is left untouched.
    /// </summary>
    private void RemoveTile(FolderTile tile)
    {
        var folder = tile.FolderPath;
        var entry = EntryOf(tile);

        // Detach first so the tile stops watching the folder before it may be deleted.
        selection.Remove(tile);
        tiles.Remove(tile);
        stacking.Remove(tile);
        ApplyStacking();
        Surface.Children.Remove(tile);

        var failures = tile.IsManaged ? TileFolders.Dissolve(folder) : [];
        if (failures.Count > 0)
        {
            Motion.PopIn(AddTile(folder, entry)); // it comes back, since it couldn't be removed
            MessageBox.Show($"The tile wasn't removed because some items couldn't be moved back to the desktop:\n\n{string.Join("\n", failures)}",
                "Folder Tiles", MessageBoxButton.OK, MessageBoxImage.Warning);
            return;
        }

        layout = new Dictionary<string, TilePosition>(
            layout.Where(entry => !entry.Key.Equals(folder, StringComparison.OrdinalIgnoreCase)),
            StringComparer.OrdinalIgnoreCase);
        TileLayoutStore.Save(layout);
    }

    private void PlaceInside(FolderTile tile, Point position)
    {
        var inside = TileDrag.ClampToSurface(tile, Surface, position);
        Canvas.SetLeft(tile, inside.X);
        Canvas.SetTop(tile, inside.Y);
    }

    private static TilePosition EntryOf(FolderTile tile) => new(
        Canvas.GetLeft(tile), Canvas.GetTop(tile), tile.CustomTitle,
        tile.IsPinned, tile.IsPinned ? tile.PinnedSize.Width : 0, tile.IsPinned ? tile.PinnedSize.Height : 0,
        tile.ColorName, tile.IsManaged, tile.Transparency);

    private void Remember(FolderTile tile) => Remember([tile]);

    /// <summary>Saves where the tiles are and what they're called, in one write.</summary>
    private void Remember(IEnumerable<FolderTile> changed)
    {
        var next = new Dictionary<string, TilePosition>(layout, StringComparer.OrdinalIgnoreCase);
        foreach (var tile in changed) next[tile.FolderPath] = EntryOf(tile);

        layout = next;
        TileLayoutStore.Save(layout);
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);

        handle = new WindowInteropHelper(this).Handle;

        if (DesktopLayer.TryAttach(handle, PixelBounds()))
        {
            DesktopLayer.Register(handle);
            marquee.Start();
            DisplayWatcher.WorkAreaChanged += OnWorkAreaChanged;
            return;
        }

        MessageBox.Show("Couldn't pin the window to the desktop layer, so desktop mode can't start.\n" +
                        "Run without --desktop to use the preview window instead.", "Folder Tiles",
            MessageBoxButton.OK, MessageBoxImage.Warning);
        Application.Current.Shutdown();
    }
}
