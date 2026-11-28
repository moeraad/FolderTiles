using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;

namespace FolderTiles;

/// <summary>Round bell in the top-right corner of the screen; shows how many new notifications there are and opens the list.</summary>
public partial class NotificationBell : Window
{
    private const string PositionKey = "bell";
    private const double ScreenMargin = 10; // from the top and right edges of the screen
    private const long ReopenGuardMilliseconds = 250;
    private const int MaxShownCount = 99;
    private const double DiscSize = RoundButton.DiscSize;

    private const double RingMilliseconds = 750;
    private const double StartupDelay = 500; // popping in just after the launcher button

    private readonly NotificationFeed feed;
    private int lastUnread;

    internal NotificationBell(NotificationFeed feed)
    {
        this.feed = feed;
        InitializeComponent();
        ApplyLook();
        AppSettings.ButtonLooksChanged += (_, _) => ApplyLook();
        MenuDismissal.Attach(Root.ContextMenu); // Esc or a click elsewhere closes it, even on the desktop layer
        feed.Changed += (_, _) => UpdateBadge();
        UpdateBadge();
    }

    // Lives on the desktop layer like the tiles: visible over the wallpaper, hidden behind any app window.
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

    private void Reposition()
    {
        // The disc sits in the top-right corner of the work area; the window extends past it for the shadow and label,
        // and the badge overhangs the disc's top-right inside that room.
        var area = SystemParameters.WorkArea;
        var usual = new Point(area.Right - ScreenMargin - DiscSize, area.Top + ScreenMargin);
        var button = FloatingButton.Place(PositionKey, usual, DiscSize); // where the user left it, if they moved it
        Left = button.X - RoundButton.DiscOffset.X;
        Top = button.Y - RoundButton.DiscOffset.Y;
    }

    private void UpdateBadge()
    {
        var unread = feed.UnreadCount;
        Badge.Visibility = unread > 0 ? Visibility.Visible : Visibility.Collapsed;
        BadgeText.Text = unread > MaxShownCount ? $"{MaxShownCount}+" : unread.ToString();

        // Something new arrived: the badge pops and the bell rings.
        if (unread > lastUnread)
        {
            Motion.PopIn(Badge, from: 0.4);
            Ring();
        }
        lastUnread = unread;
    }

    // Swings the bell side to side, each swing smaller than the last, like a bell settling.
    private void Ring()
    {
        if (!Motion.Enabled) return;

        var swing = new DoubleAnimationUsingKeyFrames { Duration = TimeSpan.FromMilliseconds(RingMilliseconds) };
        double[] angles = [0, 16, -13, 9, -5, 2, 0];
        for (var i = 0; i < angles.Length; i++)
        {
            swing.KeyFrames.Add(new EasingDoubleKeyFrame(angles[i],
                KeyTime.FromPercent(i / (double)(angles.Length - 1)),
                new SineEase { EasingMode = EasingMode.EaseInOut }));
        }
        BellSwing.BeginAnimation(RotateTransform.AngleProperty, swing);
    }

    private const string DefaultLabel = ""; // no label until the user adds one; the tooltip still names the button
    private const string DefaultColor = RoundButton.BellColor;

    private void ApplyLook() => RoundButton.ApplyLook(PositionKey, Disc, Caption, DefaultLabel, DefaultColor);

    private void OnEditLook(object sender, RoutedEventArgs e) =>
        RoundButton.EditLook(PositionKey, "Edit the notifications button", DefaultLabel, DefaultColor);

    private void OnOpenPanel(object sender, RoutedEventArgs e) => ShowPanel();

    private void OnClick(object sender, MouseButtonEventArgs e) => ShowPanel();

    /// <summary>Opens the list of notifications under (or over) the bell. Also what the keyboard switcher calls.</summary>
    public void ShowPanel()
    {
        // The press that dismissed an open panel already closed it; the release must not reopen it.
        if (Environment.TickCount64 - NotificationPanel.LastClosedTick < ReopenGuardMilliseconds) return;

        var disc = new Rect(Left + RoundButton.DiscOffset.X, Top + RoundButton.DiscOffset.Y, DiscSize, DiscSize);
        var panel = new NotificationPanel(feed, disc);
        panel.Show();
        panel.Activate();
    }
}
