using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Input;

namespace FolderTiles;

/// <summary>The list of notifications other apps have sent; opens below the bell and closes when you click away.</summary>
public partial class NotificationPanel : Window
{
    private const double GapBelowBell = 8;
    private const double SlideFrom = 14; // pixels above its resting place that the list starts
    private const string NoAccessText =
        "Windows hasn't let Folder Tiles read notifications.\nTurn it on in Settings > Privacy & security > Notifications.";

    private readonly NotificationFeed feed;
    private readonly Rect bell;

    internal NotificationPanel(NotificationFeed feed, Rect bell)
    {
        this.feed = feed;
        this.bell = bell;
        InitializeComponent();

        // Slides down from the bell as it fades in.
        Loaded += (_, _) => Motion.Appear(Card, -SlideFrom);

        feed.Changed += OnFeedChanged;
        Render();
        feed.MarkAllSeen(); // looking at the list counts as having seen it
    }

    /// <summary>Tick count when any panel last closed; the bell uses it to ignore the click that dismissed it.</summary>
    public static long LastClosedTick { get; private set; }

    private void OnFeedChanged(object? sender, EventArgs e)
    {
        Render();
        feed.MarkAllSeen(); // anything arriving while the panel is open is seen at once
    }

    private void Render()
    {
        List.ItemsSource = feed.Items;
        ClearAll.Visibility = feed.Items.Count > 0 ? Visibility.Visible : Visibility.Collapsed;
        Message.Text = !feed.HasAccess ? NoAccessText : feed.Items.Count == 0 ? "No notifications" : string.Empty;
    }

    // The height follows the content, so the list is placed again whenever it changes: just below the bell, or just above
    // it when the bell has been moved low on the screen and there isn't room underneath.
    private void OnSizeChanged(object sender, SizeChangedEventArgs e)
    {
        var area = SystemParameters.WorkArea;
        Left = Math.Clamp(bell.X + bell.Width / 2 - Width / 2, area.Left, area.Right - Width);

        var below = bell.Bottom + GapBelowBell;
        var fitsBelow = below + ActualHeight <= area.Bottom;
        Top = fitsBelow ? below : Math.Max(area.Top, bell.Top - GapBelowBell - ActualHeight);
    }

    private async void OnDismiss(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true; // the card behind must not also open the app
        if (((FrameworkElement)sender).DataContext is AppNotification item) await feed.DismissAsync(item.Id);
    }

    private async void OnClearAll(object sender, MouseButtonEventArgs e) => await feed.DismissAllAsync();

    private async void OnOpenApp(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not AppNotification item) return;

        CloseAnimated();
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{item.AppUserModelId}"));
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            MessageBox.Show($"Couldn't open \"{item.AppName}\":\n{ex.Message}", "Folder Tiles",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        await feed.DismissAsync(item.Id);
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape) CloseAnimated();
    }

    // Fades out before closing. The close time is noted now, not when the fade ends, so the click that dismissed the
    // list isn't mistaken for a click that opens it again.
    private void CloseAnimated()
    {
        LastClosedTick = Environment.TickCount64;
        Motion.CloseWithFade(this);
    }

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (IsVisible) CloseAnimated();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        feed.Changed -= OnFeedChanged;
        LastClosedTick = Environment.TickCount64;
    }
}
