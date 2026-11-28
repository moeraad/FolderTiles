using System.Windows;

namespace FolderTiles;

/// <summary>
/// Pulls a tile being moved or resized into line. Moving a tile first looks for an edge of another tile (or of the
/// screen) within a few pixels and lines up with it; if there isn't one, the tile's top-left corner snaps to a grid.
/// Everything here works on the tiles' visible rectangles (the 96px square of a small tile, the whole of a pinned
/// panel), which is what the eye lines up, not the slightly larger controls that hold them. Nothing is drawn: the
/// tile just lands in line.
/// </summary>
internal static class TileSnapper
{
    /// <summary>Grid spacing in pixels. A small tile's square is 4 cells wide, so grid-aligned tiles also share edges.</summary>
    public const double GridSize = 24;

    /// <summary>How close (pixels) an edge has to come to another tile's edge before it jumps into line.</summary>
    public const double EdgeThreshold = 10;

    /// <summary>Whether the user is holding Alt, which turns snapping off for fine placement.</summary>
    public static bool IsDisabled => GlobalInput.IsAltDown;

    /// <summary>The nearest grid line to <paramref name="value"/>.</summary>
    public static double ToGrid(double value) => Math.Round(value / GridSize) * GridSize;

    /// <summary>How far to shift a rectangle so that it lines up.</summary>
    /// <param name="moving">The visible rectangle of the tile being moved, where it is now.</param>
    /// <param name="others">The visible rectangles of the tiles that aren't moving.</param>
    /// <param name="surface">The size of the area the tiles live in; its edges also count as edges to line up with.</param>
    public static Vector Snap(Rect moving, IReadOnlyList<Rect> others, Size surface)
    {
        var xLines = others.SelectMany(r => new[] { r.Left, r.Right }).Append(0).Append(surface.Width);
        var yLines = others.SelectMany(r => new[] { r.Top, r.Bottom }).Append(0).Append(surface.Height);

        return new Vector(SnapAxis(moving.Left, moving.Right, xLines), SnapAxis(moving.Top, moving.Bottom, yLines));
    }

    // The shift that lines the nearer of the two edges (lo, hi) up with the nearest line within the threshold; when no
    // line is close enough, the shift that puts the low edge on the grid.
    private static double SnapAxis(double lo, double hi, IEnumerable<double> lines)
    {
        var best = double.NaN;
        foreach (var line in lines)
        {
            foreach (var edge in new[] { lo, hi })
            {
                var delta = line - edge;
                if (Math.Abs(delta) <= EdgeThreshold && (double.IsNaN(best) || Math.Abs(delta) < Math.Abs(best)))
                    best = delta;
            }
        }

        return double.IsNaN(best) ? ToGrid(lo) - lo : best;
    }
}
