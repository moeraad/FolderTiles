using System.Windows;

namespace FolderTiles;

public enum ArrangeCommand
{
    AlignLeft,
    AlignTop,
    SpaceHorizontally,
    SpaceVertically,
    Grid,
}

/// <summary>
/// Pure layout maths for a group of tiles: takes each tile's top-left corner and returns the new corners, in the
/// same order. Callers pass at least two tiles.
/// </summary>
internal static class TileArranger
{
    public static IReadOnlyList<Point> Arrange(ArrangeCommand command, IReadOnlyList<Point> positions, Size pitch) =>
        command switch
        {
            ArrangeCommand.AlignLeft => positions.Select(p => new Point(positions.Min(q => q.X), p.Y)).ToList(),
            ArrangeCommand.AlignTop => positions.Select(p => new Point(p.X, positions.Min(q => q.Y))).ToList(),
            ArrangeCommand.SpaceHorizontally => Space(positions, p => p.X, (p, x) => new Point(x, p.Y)),
            ArrangeCommand.SpaceVertically => Space(positions, p => p.Y, (p, y) => new Point(p.X, y)),
            ArrangeCommand.Grid => Grid(positions, pitch),
            _ => throw new ArgumentOutOfRangeException(nameof(command), command, null),
        };

    /// <summary>
    /// Lays every tile out in rows from the top-left of the area, left to right, in the order they are in now (rows
    /// first, then across), with an even gap and no overlaps. A row is as tall as its tallest tile, and a tile that
    /// won't fit across starts the next row. Tiles can differ in size: a tile showing its contents is much larger than
    /// a plain one. Returns the new top-left corners in the same order as the arguments.
    /// </summary>
    public static IReadOnlyList<Point> Tidy(
        IReadOnlyList<Point> positions, IReadOnlyList<Size> sizes, Rect area, double gap, double rowPitch)
    {
        var order = Enumerable.Range(0, positions.Count)
            .OrderBy(i => Math.Round(positions[i].Y / rowPitch))
            .ThenBy(i => positions[i].X)
            .ToList();

        var result = new Point[positions.Count];
        var (x, y, rowHeight) = (area.Left, area.Top, 0.0);
        foreach (var i in order)
        {
            if (x > area.Left && x + sizes[i].Width > area.Right)
            {
                x = area.Left;
                y += rowHeight + gap;
                rowHeight = 0;
            }

            result[i] = new Point(x, y);
            x += sizes[i].Width + gap;
            rowHeight = Math.Max(rowHeight, sizes[i].Height);
        }
        return result;
    }

    /// <summary>Keeps the outermost tiles where they are and spreads the ones between them at equal steps.</summary>
    private static IReadOnlyList<Point> Space(
        IReadOnlyList<Point> positions, Func<Point, double> axis, Func<Point, double, Point> withAxis)
    {
        var order = Enumerable.Range(0, positions.Count).OrderBy(i => axis(positions[i])).ToList();
        var first = axis(positions[order[0]]);
        var step = (axis(positions[order[^1]]) - first) / (positions.Count - 1);

        var result = positions.ToArray();
        for (var rank = 0; rank < order.Count; rank++)
            result[order[rank]] = withAxis(positions[order[rank]], first + rank * step);
        return result;
    }

    /// <summary>Lays the tiles out in rows, in reading order, from the top-left of the group's bounds.</summary>
    private static IReadOnlyList<Point> Grid(IReadOnlyList<Point> positions, Size pitch)
    {
        var origin = new Point(positions.Min(p => p.X), positions.Min(p => p.Y));
        var columns = (int)Math.Ceiling(Math.Sqrt(positions.Count));

        // Tiles that are roughly on the same row count as one row, so a slightly crooked row stays in order.
        var order = Enumerable.Range(0, positions.Count)
            .OrderBy(i => Math.Round(positions[i].Y / pitch.Height))
            .ThenBy(i => positions[i].X)
            .ToList();

        var result = new Point[positions.Count];
        for (var rank = 0; rank < order.Count; rank++)
        {
            result[order[rank]] = new Point(
                origin.X + rank % columns * pitch.Width,
                origin.Y + rank / columns * pitch.Height);
        }
        return result;
    }
}
