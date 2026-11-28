using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace FolderTiles;

/// <summary>
/// Rubber-band selection on the bare desktop. Explorer owns those mouse events (our window is see-through there), so
/// this watches the mouse by polling and draws its own band over the tiles; Explorer's selection of desktop icons
/// goes on alongside it, as it always does.
/// </summary>
internal sealed class MarqueeSelector
{
    private const double DragThreshold = 4;
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(16);
    private const int BandZIndex = 1000;

    private enum Phase { Idle, Pressed, Dragging }

    private readonly Canvas surface;
    private readonly TileSelection selection;
    private readonly Func<IReadOnlyList<FolderTile>> tiles;
    private readonly DispatcherTimer timer;
    private readonly Border band;

    private Phase phase = Phase.Idle;
    private bool wasDown;
    private bool isAdditive;
    private Point pressPoint; // screen pixels
    private IReadOnlySet<FolderTile> baseline = new HashSet<FolderTile>();

    public MarqueeSelector(Canvas surface, TileSelection selection, Func<IReadOnlyList<FolderTile>> tiles)
    {
        this.surface = surface;
        this.selection = selection;
        this.tiles = tiles;

        band = new Border
        {
            Background = Brush(0x33, 0x7F, 0xB2, 0xFF),
            BorderBrush = Brush(0xCC, 0x7F, 0xB2, 0xFF),
            BorderThickness = new Thickness(1),
            IsHitTestVisible = false,
            Visibility = Visibility.Collapsed,
        };
        Panel.SetZIndex(band, BandZIndex);
        surface.Children.Add(band);

        timer = new DispatcherTimer(PollInterval, DispatcherPriority.Input, (_, _) => Poll(), surface.Dispatcher);
        timer.Stop();
    }

    public void Start() => timer.Start();

    public void Stop()
    {
        timer.Stop();
        band.Visibility = Visibility.Collapsed;
        phase = Phase.Idle;
    }

    private static Brush Brush(byte a, byte r, byte g, byte b)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private void Poll()
    {
        var isDown = GlobalInput.IsLeftButtonDown;
        if (!GlobalInput.TryGetCursor(out var cursor)) return;

        switch (phase)
        {
            case Phase.Idle when isDown && !wasDown && DesktopHitTest.IsEmptyDesktopSpace(cursor):
                isAdditive = GlobalInput.IsControlDown;
                baseline = isAdditive ? selection.Items.ToHashSet() : new HashSet<FolderTile>();
                pressPoint = cursor;
                phase = Phase.Pressed;
                break;

            case Phase.Pressed when !isDown: // a plain click on the bare desktop
                if (!isAdditive) selection.Clear();
                phase = Phase.Idle;
                break;

            case Phase.Pressed when (cursor - pressPoint).Length >= DragThreshold:
                phase = Phase.Dragging;
                band.Visibility = Visibility.Visible;
                UpdateBand(cursor);
                break;

            case Phase.Dragging when !isDown:
                band.Visibility = Visibility.Collapsed;
                phase = Phase.Idle;
                break;

            case Phase.Dragging:
                UpdateBand(cursor);
                break;
        }

        wasDown = isDown;
    }

    private void UpdateBand(Point cursor)
    {
        var area = new Rect(surface.PointFromScreen(pressPoint), surface.PointFromScreen(cursor));
        Canvas.SetLeft(band, area.X);
        Canvas.SetTop(band, area.Y);
        band.Width = area.Width;
        band.Height = area.Height;

        var covered = tiles().Where(tile => area.IntersectsWith(BoundsOf(tile)));
        selection.Set(baseline.Union(covered));
    }

    private static Rect BoundsOf(FolderTile tile) =>
        new(Canvas.GetLeft(tile), Canvas.GetTop(tile), tile.ActualWidth, tile.ActualHeight);
}
