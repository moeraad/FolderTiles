using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Media;

namespace FolderTiles;

/// <summary>
/// A round Recycle Bin button on the desktop layer, level with the launcher button at the right-hand edge. Files
/// dropped on it go to the real Recycle Bin (so nothing is lost for good); clicking it opens the bin.
/// </summary>
public partial class RecycleBinButton : Window
{
    private const string PositionKey = "recycle";
    private const double ScreenMargin = 24;   // from the right edge of the screen
    private const double DiscSize = RoundButton.DiscSize;
    private const double StartupDelay = 600;  // milliseconds after launch: it pops in after the other buttons
    private const double DropScale = 1.22;    // the disc swells while files are held over it
    private const double DroppedScale = 0.86; // and dips as they go in

    private static readonly Brush DropBorder = Freeze(new SolidColorBrush(Color.FromRgb(0x7F, 0xB2, 0xFF)));

    private readonly ToolTip tip = new() { Content = "Recycle Bin" };

    public RecycleBinButton()
    {
        InitializeComponent();
        ApplyLook();
        AppSettings.ButtonLooksChanged += (_, _) => ApplyLook();
        Root.ToolTip = tip;
        MenuDismissal.Attach(Root.ContextMenu); // Esc or a click elsewhere closes it, even on the desktop layer
    }

    private const string DefaultLabel = ""; // no label until the user adds one; the tooltip still names the button
    private const string DefaultColor = RoundButton.BinColor;

    private void ApplyLook() => RoundButton.ApplyLook(PositionKey, Disc, Caption, DefaultLabel, DefaultColor);

    private void OnEditLook(object sender, RoutedEventArgs e) =>
        RoundButton.EditLook(PositionKey, "Edit the Recycle Bin button", DefaultLabel, DefaultColor);

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    // Lives on the desktop layer like the tiles and the other buttons: over the wallpaper, behind any app window.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DesktopLayer.Join(this);
    }

    private void OnLoaded(object sender, RoutedEventArgs e)
    {
        Reposition();
        DisplayWatcher.WorkAreaChanged += (_, _) => Reposition();
        AppSettings.ButtonPositionsReset += (_, _) => Reposition();
        FloatingButton.EnableDrag(this, Root, PositionKey, DiscSize, RoundButton.DiscOffset); // it can be dragged elsewhere
        Motion.PopIn(Disc, TimeSpan.FromMilliseconds(StartupDelay));
    }

    // Where the user left it, or bottom-right on the same row as the launcher button's usual place.
    private void Reposition()
    {
        var area = SystemParameters.WorkArea;
        var usual = new Point(area.Right - ScreenMargin - DiscSize, LauncherButton.Bounds().Top);
        var button = FloatingButton.Place(PositionKey, usual, DiscSize);
        Left = button.X - RoundButton.DiscOffset.X;
        Top = button.Y - RoundButton.DiscOffset.Y;
    }

    // The tooltip is worded when it opens, from what's in the bin right then.
    private void OnToolTipOpening(object sender, ToolTipEventArgs e) => tip.Content = RecycleBin.Describe();

    private void OnClick(object sender, MouseButtonEventArgs e) => OpenBin();

    private void OnOpen(object sender, RoutedEventArgs e) => OpenBin();

    /// <summary>Opens the Recycle Bin. Also what the keyboard switcher calls.</summary>
    public void OpenBin()
    {
        try
        {
            RecycleBin.Open();
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show($"Couldn't open the Recycle Bin:\n{ex.Message}", "Folder Tiles",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Windows asks "Are you sure?" itself, so there's nothing to confirm here.
    private void OnEmpty(object sender, RoutedEventArgs e) => RecycleBin.Empty(new WindowInteropHelper(this).Handle);

    // ------------------------------------------------------------------------------------------------ dropping

    private void OnDragOver(object sender, DragEventArgs e)
    {
        var canDrop = e.Data.GetDataPresent(DataFormats.FileDrop) && e.AllowedEffects.HasFlag(DragDropEffects.Move);
        e.Effects = canDrop ? DragDropEffects.Move : DragDropEffects.None;
        Highlight(canDrop);
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => Highlight(false);

    private void OnDrop(object sender, DragEventArgs e)
    {
        Highlight(false);
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        // The drag source is blocked until this handler returns, and deleting may show progress or prompts, so do it after.
        Dispatcher.BeginInvoke(() => Discard(paths));
    }

    private void Discard(IReadOnlyList<string> paths)
    {
        var failures = RecycleBin.Send(paths);

        // A small dip and spring back, as the files drop in.
        Motion.ScaleTo(Disc, DroppedScale, Motion.Fast);
        Dispatcher.BeginInvoke(() => Motion.ScaleTo(Disc, 1, easing: Motion.Spring), System.Windows.Threading.DispatcherPriority.Background);

        if (failures.Count == 0) return;

        MessageBox.Show($"Some items couldn't be moved to the Recycle Bin:\n\n{string.Join("\n", failures)}",
            "Folder Tiles", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    // The bin swells and its outline lights up while files are over it, so it's clear they will land here.
    private void Highlight(bool on)
    {
        // Off hands the outline back to the style, which lights it on hover like the other buttons.
        if (on) Disc.BorderBrush = DropBorder;
        else Disc.ClearValue(Border.BorderBrushProperty);
        Motion.ScaleTo(Disc, on ? DropScale : 1, easing: Motion.Spring);
    }
}
