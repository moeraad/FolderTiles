using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;

namespace FolderTiles;

/// <summary>
/// The one-time note above the launcher that says where everything is kept. It lives on the desktop layer like the
/// buttons, so it never covers an app, and it stays until "Got it" is pressed: a note that fades on its own is
/// gone before anyone has read it. If the app is closed first, it shows again next time.
/// </summary>
internal sealed class FirstRunHint : Window
{
    private const double ShowDelayMilliseconds = 1800; // after the buttons have popped in
    private const double ShadowRoom = 14;              // the note's margin all round, for its shadow
    private const double GapAboveDisc = 10;

    private readonly Window launcher;

    /// <summary>Shows the note above the launcher's window, unless it has been shown and dismissed before.</summary>
    public static void ShowOnce(Window launcher)
    {
        if (AppSettings.HintSeen) return;

        var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(ShowDelayMilliseconds) };
        timer.Tick += (_, _) =>
        {
            timer.Stop();
            new FirstRunHint(launcher).Show();
        };
        timer.Start();
    }

    private FirstRunHint(Window launcher)
    {
        this.launcher = launcher;
        WindowStyle = WindowStyle.None;
        AllowsTransparency = true;
        Background = Brushes.Transparent;
        ShowInTaskbar = false;
        ShowActivated = false;
        ResizeMode = ResizeMode.NoResize;
        SizeToContent = SizeToContent.WidthAndHeight;
        Content = Build();
        Loaded += (_, _) => Place();
    }

    protected override void OnSourceInitialized(EventArgs e)
    {
        base.OnSourceInitialized(e);
        DesktopLayer.Join(this);
    }

    private FrameworkElement Build()
    {
        var gotIt = new Button
        {
            Content = "Got it", Style = (Style)FindResource("DialogButton"), Width = 80, Height = 30,
            HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0),
        };
        gotIt.Click += (_, _) =>
        {
            AppSettings.MarkHintSeen();
            Close();
        };

        var body = new StackPanel { Margin = new Thickness(16, 14, 16, 14), Width = 300 };
        body.Children.Add(new TextBlock
        {
            Text = "Right-click this button for everything else", Foreground = Brushes.White, FontSize = 14,
            FontWeight = FontWeights.SemiBold, TextWrapping = TextWrapping.Wrap,
        });
        body.Children.Add(new TextBlock
        {
            Text = "Add tiles and buttons, and change how buttons look. Press Ctrl+Alt+A for all your apps, "
                   + "or Ctrl+Alt+B to find any button or tile from the keyboard.",
            Foreground = (Brush)FindResource("DialogSecondary"), FontSize = 12, TextWrapping = TextWrapping.Wrap,
            Margin = new Thickness(0, 6, 0, 0),
        });
        body.Children.Add(gotIt);

        return new Border { Style = (Style)FindResource("DialogSurfaceStyle"), Child = body };
    }

    // Centred over the launcher's disc, kept inside the work area wherever the launcher was dragged to.
    private void Place()
    {
        var area = SystemParameters.WorkArea;
        var discCenter = launcher.Left + RoundButton.DiscOffset.X + RoundButton.DiscSize / 2;
        var discTop = launcher.Top + RoundButton.DiscOffset.Y;

        Left = Math.Clamp(discCenter - ActualWidth / 2, area.Left, Math.Max(area.Left, area.Right - ActualWidth));
        Top = Math.Max(area.Top, discTop - ActualHeight + ShadowRoom - GapAboveDisc);
    }
}
