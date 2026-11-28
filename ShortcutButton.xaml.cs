using System.Windows;
using System.Windows.Automation;
using System.Windows.Input;
using System.Windows.Threading;

namespace FolderTiles;

/// <summary>
/// A round desktop button, with a label, that opens a folder, file, program, web address or Windows location. It sits
/// on the desktop layer like the other buttons and can be dragged; where it was left is remembered.
/// </summary>
public partial class ShortcutButton : Window
{
    private const double DiscSize = RoundButton.DiscSize;
    private const double ScreenMargin = 24;   // from the left edge of the screen, for the first button
    private const double SlotPitch = 108;     // between one button's usual place and the next
    private const double StartupDelay = 700;  // milliseconds after launch: the buttons pop in after the tiles
    private const double StartupStagger = 70; // between one button popping in and the next

    private const double PressedScale = 0.86;           // the disc dips to this when clicked, then springs back
    private static readonly TimeSpan LaunchLock = TimeSpan.FromMilliseconds(1500);

    private ShortcutEntry entry;
    private int slot;
    private bool isLaunching;
    private readonly DispatcherTimer launchLockTimer;

    internal ShortcutButton(ShortcutEntry entry, int slot)
    {
        this.entry = entry;
        this.slot = slot;
        launchLockTimer = new DispatcherTimer(LaunchLock, DispatcherPriority.Background, (_, _) =>
        {
            launchLockTimer!.Stop();
            isLaunching = false;
        }, Dispatcher);
        launchLockTimer.Stop();
        InitializeComponent();
        MenuDismissal.Attach(Root.ContextMenu); // Esc or a click elsewhere closes it, even on the desktop layer
        Apply();
    }

    /// <summary>Identifies which of the user's buttons this window shows.</summary>
    internal string Id => entry.Id;

    private string PositionKey => $"shortcut:{entry.Id}";

    private static Vector DiscOffset => RoundButton.DiscOffset;

    /// <summary>Shows a changed label, target or icon, and moves the button if its place in the order changed.</summary>
    internal void Update(ShortcutEntry changed, int newSlot)
    {
        var moved = newSlot != slot;
        entry = changed;
        slot = newSlot;
        Apply();
        if (moved && IsLoaded) Reposition();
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

        // Each handler is removed when the window closes, or a removed button would keep being told about the screen.
        EventHandler onChange = (_, _) => Reposition();
        DisplayWatcher.WorkAreaChanged += onChange;
        AppSettings.ButtonPositionsReset += onChange;
        Closed += (_, _) =>
        {
            DisplayWatcher.WorkAreaChanged -= onChange;
            AppSettings.ButtonPositionsReset -= onChange;
        };

        FloatingButton.EnableDrag(this, Root, PositionKey, DiscSize, DiscOffset);
        Motion.PopIn(Disc, TimeSpan.FromMilliseconds(StartupDelay + slot * StartupStagger));
    }

    // Where the user left it, or a place along the bottom-left that depends on its order, level with the launcher.
    private void Reposition()
    {
        var area = SystemParameters.WorkArea;
        var usual = new Point(area.Left + ScreenMargin + slot * SlotPitch, LauncherButton.Bounds().Top);
        var button = FloatingButton.Place(PositionKey, usual, DiscSize);
        Left = button.X - DiscOffset.X;
        Top = button.Y - DiscOffset.Y;
    }

    // Shows the label, the tooltip and the icon: a glyph or letters in white on the button's tint, or a picture (the item's
    // own icon, or one the user chose) on a light plate, since pictures are full colour.
    private void Apply()
    {
        // A button may have no label; then only its icon shows, and the tooltip and screen readers use what it opens.
        var name = entry.Label.Length > 0 ? entry.Label : entry.Target;
        RoundButton.SetCaption(Caption, entry.Label);
        Root.ToolTip = entry.Label.Length > 0 ? $"{entry.Label}\n{entry.Target}" : entry.Target;
        AutomationProperties.SetName(Root, name);
        AutomationProperties.SetHelpText(Root, $"Opens {entry.Target}");

        var face = IconFaces.For(entry);
        RoundButton.Paint(Disc, entry, face, RoundButton.ColorOf(entry, slot));

        ItemImage.Source = face.Image;
        ItemImage.Visibility = face.Image is null ? Visibility.Collapsed : Visibility.Visible;
        Glyph.Visibility = face.Image is null ? Visibility.Visible : Visibility.Collapsed;
        Glyph.Text = face.Text;
        Glyph.FontFamily = face.Font;
        Glyph.FontSize = face.FontSize;
        Glyph.FontWeight = face.Weight;
    }

    private void OnClick(object sender, MouseButtonEventArgs e) => Launch();

    private void OnOpen(object sender, RoutedEventArgs e) => Launch();

    // A slow program or network folder can take seconds to appear, and with nothing to show for the click the natural
    // reaction is to click again and start it twice. So the button dips and springs back, and ignores clicks for a moment.
    private void Launch()
    {
        if (isLaunching) return;

        isLaunching = true;
        Motion.ScaleTo(Disc, PressedScale, Motion.Fast);
        Dispatcher.BeginInvoke(() => Motion.ScaleTo(Disc, 1, easing: Motion.Spring), DispatcherPriority.Background);
        launchLockTimer.Stop();
        launchLockTimer.Start();

        ShortcutButtons.Open(entry);
    }

    private void OnEdit(object sender, RoutedEventArgs e) => ShortcutButtons.Edit(entry);

    private void OnRemove(object sender, RoutedEventArgs e) => ShortcutButtons.Remove(entry);
}
