using System.Windows;
using System.Windows.Controls;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Threading;

namespace FolderTiles;

/// <summary>
/// A small bar above the launcher that says something was removed and offers to undo it, for a few seconds. It is
/// the desktop's counterpart to the app drawer's undo bar. It never takes focus, so it can't interrupt typing.
/// </summary>
internal sealed class UndoToast : Window
{
    private const double ShownSeconds = 8;
    private const double ShadowRoom = 14;       // the bar's margin all round, for its shadow
    private const double GapAboveLauncher = 12; // between the bar's visible edge and the launcher's disc

    private static UndoToast? current;

    private readonly Action undo;
    private readonly Action expired;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromSeconds(ShownSeconds) };
    private bool isFinished;

    /// <summary>
    /// Shows the bar. <paramref name="undo"/> runs if the user presses Undo; otherwise <paramref name="expired"/> runs when
    /// the bar goes away (it times out, or another bar replaces it), which is the moment the removal becomes final.
    /// </summary>
    public static void Show(string message, Action undo, Action expired)
    {
        current?.Finish(wasUndone: false); // a newer removal makes the older one final
        current = new UndoToast(message, undo, expired);
        current.Show();
    }

    private UndoToast(string message, Action undo, Action expired)
    {
        this.undo = undo;
        this.expired = expired;

        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        Topmost = true;
        SizeToContent = SizeToContent.WidthAndHeight;
        Content = Build(message);

        Loaded += (_, _) => PlaceAboveLauncher();
        Closed += (_, _) =>
        {
            timer.Stop();
            if (current == this) current = null;
        };
        timer.Tick += (_, _) => Finish(wasUndone: false);
        timer.Start();
        Motion.FadeWindowIn(this);
    }

    // Not an app window: no taskbar button, no Alt+Tab entry, and never activated by being shown.
    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DesktopLayer.AttachStyles(new WindowInteropHelper(this).Handle);
    }

    private FrameworkElement Build(string message)
    {
        var undoButton = new Button
        {
            Content = "Undo", Style = (Style)FindResource("DialogButton"), Height = 30, Padding = new Thickness(6, 0, 6, 0),
            Margin = new Thickness(16, 0, 0, 0),
        };
        undoButton.Click += (_, _) => Finish(wasUndone: true);

        var row = new StackPanel { Orientation = Orientation.Horizontal, Margin = new Thickness(16, 8, 8, 8) };
        row.Children.Add(new TextBlock
        {
            Text = message, Foreground = Brushes.White, FontSize = 13, VerticalAlignment = VerticalAlignment.Center,
            TextTrimming = TextTrimming.CharacterEllipsis, MaxWidth = 320,
        });
        row.Children.Add(undoButton);

        var surface = new Border { Style = (Style)FindResource("DialogSurfaceStyle"), Margin = new Thickness(14), Child = row };
        surface.CornerRadius = new CornerRadius(12);
        return surface;
    }

    private void PlaceAboveLauncher()
    {
        var area = SystemParameters.WorkArea;
        Left = area.Left + (area.Width - ActualWidth) / 2;
        Top = LauncherButton.Bounds().Top - ActualHeight + ShadowRoom - GapAboveLauncher;
    }

    // Runs exactly once: undoing, timing out and being replaced all end here.
    private void Finish(bool wasUndone)
    {
        if (isFinished) return;

        isFinished = true;
        timer.Stop();
        if (wasUndone) undo();
        else expired();
        Close();
    }
}
