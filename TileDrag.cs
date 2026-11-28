using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace FolderTiles;

/// <summary>
/// Lets a tile be dragged around a <see cref="Canvas"/> by its square. If the tile is part of a selection the whole
/// selection moves together. The tile captures the mouse on press so a fast drag can't outrun it; a press that never
/// moves past a small threshold is reported as a click instead. Ctrl+press toggles the tile in the selection.
/// </summary>
internal static class TileDrag
{
    private const double DragThreshold = 4;
    private const double LiftedScale = 1.08;
    private const double LiftedPinnedScale = 1.02; // a pinned panel is big, so it lifts less

    /// <summary>Keeps <paramref name="position"/> inside the canvas so a tile can't be dropped off-screen.</summary>
    public static Point ClampToSurface(FrameworkElement tile, Canvas surface, Point position) => new(
        Math.Clamp(position.X, 0, Math.Max(0, surface.ActualWidth - tile.ActualWidth)),
        Math.Clamp(position.Y, 0, Math.Max(0, surface.ActualHeight - tile.ActualHeight)));

    /// <param name="isHandle">Whether a press on the given element starts a drag; the expanded panel's items must not.</param>
    /// <param name="onDropped">Called with every tile that moved, after a drag ends.</param>
    /// <param name="onClick">Called when the press is released over the handle without having been dragged.</param>
    public static void Enable(
        FolderTile tile, Func<object?, bool> isHandle, Canvas surface, TileSelection selection,
        Action<IReadOnlyList<FolderTile>> onDropped, Action onClick)
    {
        var pressStart = new Point();
        IReadOnlyList<(FolderTile Tile, Point Start)> movers = [];
        var isPressed = false;
        var isDragging = false;

        void ReportDropped() => onDropped(movers.Select(mover => mover.Tile).ToList());

        tile.PreviewMouseLeftButtonDown += (_, e) =>
        {
            if (!isHandle(e.OriginalSource)) return;
            e.Handled = true;

            if (GlobalInput.IsControlDown)
            {
                selection.Toggle(tile);
                return;
            }

            // Pressing a tile outside the selection drops the selection, like Explorer.
            if (!selection.Contains(tile)) selection.Clear();
            var moving = selection.Contains(tile) ? selection.Items.ToList() : [tile];

            pressStart = e.GetPosition(surface);
            movers = moving.Select(t => (t, new Point(Canvas.GetLeft(t), Canvas.GetTop(t)))).ToList();
            isPressed = true;
            isDragging = false;
            tile.CaptureMouse();
        };

        tile.PreviewMouseMove += (_, e) =>
        {
            if (!isPressed) return;

            var wanted = e.GetPosition(surface) - pressStart;
            if (!isDragging && wanted.Length >= DragThreshold)
            {
                isDragging = true;
                SetLifted(movers, true);
            }
            if (!isDragging) return;

            var delta = ClampMove(movers, surface, wanted);
            if (!TileSnapper.IsDisabled) delta = SnapMove(tile, movers, surface, delta);
            foreach (var (mover, start) in movers)
            {
                Canvas.SetLeft(mover, start.X + delta.X);
                Canvas.SetTop(mover, start.Y + delta.Y);
            }
        };

        tile.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!isPressed) return;

            // Clear the flags before releasing capture, which raises LostMouseCapture.
            var wasDragging = isDragging;
            isPressed = false;
            isDragging = false;
            tile.ReleaseMouseCapture();
            e.Handled = true;

            if (wasDragging)
            {
                SetLifted(movers, false);
                ReportDropped();
                return;
            }

            selection.Clear();
            if (isHandle(Mouse.DirectlyOver)) onClick();
        };

        // If capture is lost mid-drag (e.g. another window grabs the mouse), finish the gesture where it stands.
        tile.LostMouseCapture += (_, _) =>
        {
            if (!isPressed || !isDragging) return;
            isPressed = false;
            isDragging = false;
            SetLifted(movers, false);
            ReportDropped();
        };
    }

    // Lines the carried tile up: with another tile's edge if one is close, otherwise with the grid. The tile that was
    // pressed is the one that is snapped; a selection moves together, so the others take the same shift.
    private static Vector SnapMove(
        FolderTile primary, IReadOnlyList<(FolderTile Tile, Point Start)> movers, Canvas surface, Vector delta)
    {
        var start = movers.First(mover => mover.Tile == primary).Start;
        var moving = primary.VisibleBoundsAt(new Point(start.X + delta.X, start.Y + delta.Y));
        var others = surface.Children.OfType<FolderTile>()
            .Where(other => movers.All(mover => mover.Tile != other))
            .Select(other => other.VisibleBoundsAt(new Point(Canvas.GetLeft(other), Canvas.GetTop(other))))
            .ToList();

        var shift = TileSnapper.Snap(moving, others, new Size(surface.ActualWidth, surface.ActualHeight));

        // Snapping must not push a tile off the screen, so the result is held inside it like any other move.
        return ClampMove(movers, surface, delta + shift);
    }

    // A tile being carried grows a little, as if lifted off the desktop, and settles back when dropped.
    private static void SetLifted(IEnumerable<(FolderTile Tile, Point Start)> movers, bool lifted)
    {
        foreach (var (tile, _) in movers)
            Motion.ScaleTo(tile, lifted ? (tile.IsPinned ? LiftedPinnedScale : LiftedScale) : 1, easing: Motion.Spring);
    }

    /// <summary>The move closest to <paramref name="wanted"/> that keeps every moving tile on the canvas.</summary>
    private static Vector ClampMove(
        IReadOnlyList<(FolderTile Tile, Point Start)> movers, Canvas surface, Vector wanted)
    {
        var minX = movers.Max(m => -m.Start.X);
        var maxX = movers.Min(m => surface.ActualWidth - m.Tile.ActualWidth - m.Start.X);
        var minY = movers.Max(m => -m.Start.Y);
        var maxY = movers.Min(m => surface.ActualHeight - m.Tile.ActualHeight - m.Start.Y);

        // A group wider than the canvas can't fit; pin it to the top-left instead of throwing.
        return new Vector(
            Math.Clamp(wanted.X, minX, Math.Max(minX, maxX)),
            Math.Clamp(wanted.Y, minY, Math.Max(minY, maxY)));
    }

    /// <summary>Whether <paramref name="source"/> is <paramref name="ancestor"/> or somewhere inside it.</summary>
    internal static bool IsInside(object? source, DependencyObject ancestor)
    {
        for (var node = source as DependencyObject; node is not null; node = node is Visual or Visual3D
                 ? VisualTreeHelper.GetParent(node) : LogicalTreeHelper.GetParent(node))
        {
            if (node == ancestor) return true;
        }
        return false;
    }
}
