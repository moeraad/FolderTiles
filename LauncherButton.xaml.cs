using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Input;

namespace FolderTiles;

/// <summary>Small floating button just above the taskbar that opens the app drawer.</summary>
public partial class LauncherButton : Window
{
    private const string PositionKey = "launcher";
    private const double BottomGap = 110; // clear space between the button and the taskbar
    private const double StartupDelay = 450; // milliseconds after launch, once the tiles are mostly in
    private const long ReopenGuardMilliseconds = 250;

    private readonly Action? createTile;
    private readonly Func<int>? syncTiles;
    private readonly Action? openSwitcher;
    private readonly Action? tidyTiles;
    private bool isOpening;
    private AppDrawerWindow? openDrawer;

    /// <param name="createTile">Adds a new folder tile; when null the menu doesn't offer it.</param>
    /// <param name="syncTiles">Makes tiles from the desktop folders that lack one, returning how many; null hides the item.</param>
    /// <param name="openSwitcher">Opens the keyboard list of buttons and tiles; when null the menu doesn't offer it.</param>
    /// <param name="tidyTiles">Lines every tile up in rows, with undo; when null the menu doesn't offer it.</param>
    public LauncherButton(Action? createTile = null, Func<int>? syncTiles = null, Action? openSwitcher = null,
        Action? tidyTiles = null)
    {
        this.tidyTiles = tidyTiles;
        this.createTile = createTile;
        this.syncTiles = syncTiles;
        this.openSwitcher = openSwitcher;
        InitializeComponent();
        NewTileItem.Visibility = createTile is null ? Visibility.Collapsed : Visibility.Visible;
        SyncTilesItem.Visibility = syncTiles is null ? Visibility.Collapsed : Visibility.Visible;
        FindButtonItem.Visibility = openSwitcher is null ? Visibility.Collapsed : Visibility.Visible;
        TidyTilesItem.Visibility = tidyTiles is null ? Visibility.Collapsed : Visibility.Visible;
        ApplyLook();
        AppSettings.ButtonLooksChanged += (_, _) => ApplyLook();
        MenuDismissal.Attach(Root.ContextMenu); // Esc or a click elsewhere closes it, even on the desktop layer
    }

    private const double ButtonSize = RoundButton.DiscSize;

    /// <summary>Where the disc sits on screen unless the user moved it: centred horizontally, a set distance above the taskbar.</summary>
    public static Rect Bounds()
    {
        // WorkArea excludes the taskbar, so its bottom edge is the line just above it.
        var area = SystemParameters.WorkArea;
        return new Rect(area.Left + (area.Width - ButtonSize) / 2, area.Bottom - ButtonSize - BottomGap,
            ButtonSize, ButtonSize);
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
        FloatingButton.EnableDrag(this, Root, PositionKey, ButtonSize, RoundButton.DiscOffset); // it can be dragged elsewhere
        Motion.PopIn(Disc, TimeSpan.FromMilliseconds(StartupDelay)); // the buttons pop in after the tiles have
        FirstRunHint.ShowOnce(this);

        _ = AppCatalog.LoadAsync(); // warm the icon cache so the first open is quick
    }

    // Where the user left the button, or its usual place; the window extends past the round button for the shadow and label.
    private void Reposition()
    {
        var button = FloatingButton.Place(PositionKey, Bounds().TopLeft, ButtonSize);
        (Left, Top) = (button.X - RoundButton.DiscOffset.X, button.Y - RoundButton.DiscOffset.Y);
    }

    // Shows the button again after the drawer, fading it back in. Showing it first matters: a hidden window can't fade.
    private void ComeBack()
    {
        Opacity = 0;
        Show();
        Motion.FadeTo(this, 1, Motion.Normal);
    }

    private void OnNewTile(object sender, RoutedEventArgs e) => createTile?.Invoke();

    private const string DefaultLabel = ""; // no label until the user adds one; the tooltip still names the button
    private const string DefaultColor = RoundButton.LauncherColor;

    private void ApplyLook() => RoundButton.ApplyLook(PositionKey, Disc, Caption, DefaultLabel, DefaultColor);

    private void OnEditLook(object sender, RoutedEventArgs e) =>
        RoundButton.EditLook(PositionKey, "Edit the app drawer button", DefaultLabel, DefaultColor);

    private void OnNewButton(object sender, RoutedEventArgs e) => ShortcutButtons.CreateNew();

    // The tiles popping in are the answer when something was added; the message is only for "nothing to do".
    private void OnSyncTiles(object sender, RoutedEventArgs e)
    {
        if (syncTiles?.Invoke() != 0) return;

        MessageBox.Show("Every folder on your desktop already has a tile.", "Folder Tiles",
            MessageBoxButton.OK, MessageBoxImage.Information);
    }

    // The item says what a click will do, so it is worded when the menu opens, from the desktop's current state.
    private void OnMenuOpening(object sender, System.Windows.Controls.ContextMenuEventArgs e) =>
        DesktopIconsItem.Header = DesktopIcons.AreVisible ? "Hide desktop icons" : "Show desktop icons";

    private void OnToggleDesktopIcons(object sender, RoutedEventArgs e)
    {
        if (!DesktopIcons.Toggle())
        {
            MessageBox.Show("Couldn't reach the desktop to change its icons.", "Folder Tiles",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    // Sends the launcher, the bell and the Recycle Bin button back to where they start, in case one ends up somewhere awkward.
    private void OnResetPositions(object sender, RoutedEventArgs e) => AppSettings.ResetButtonPositions();

    // Desktop mode has no window of its own to close, so quitting lives on the button's right-click menu.
    private void OnExit(object sender, RoutedEventArgs e) => Application.Current.Shutdown();

    private async void OnClick(object sender, MouseButtonEventArgs e) => await OpenDrawerAsync();

    /// <summary>Opens the app drawer, or closes it if it's already open. This is what the hotkey calls.</summary>
    public void ToggleDrawer()
    {
        if (openDrawer is not null) openDrawer.Dismiss();
        else _ = OpenDrawerAsync();
    }

    /// <summary>
    /// Says which keys open the drawer and the keyboard list of buttons (null if a combination was taken by another
    /// program): beside their rows in the right-click menu, and in the button's tooltip.
    /// </summary>
    public void ShowHotkeys(string drawerHotkey, bool isDrawerAvailable, string switcherHotkey, bool isSwitcherAvailable)
    {
        // A key that another program already owns is said so, rather than left blank to be puzzled over.
        AllAppsItem.InputGestureText = isDrawerAvailable ? drawerHotkey : $"{drawerHotkey} is used by another app";
        FindButtonItem.InputGestureText = isSwitcherAvailable ? switcherHotkey : $"{switcherHotkey} is used by another app";
        Root.ToolTip = (isDrawerAvailable ? $"All apps ({drawerHotkey})" : "All apps") + "\nRight-click for more";
    }

    private void OnTidyTiles(object sender, RoutedEventArgs e) => tidyTiles?.Invoke();

    private void OnOpenDrawer(object sender, RoutedEventArgs e) => ToggleDrawer();

    private void OnOpenSwitcher(object sender, RoutedEventArgs e) => openSwitcher?.Invoke();

    private async Task OpenDrawerAsync()
    {
        // The press that dismissed an open drawer already closed it; the release must not reopen it.
        if (isOpening || openDrawer is not null
            || Environment.TickCount64 - AppDrawerWindow.LastClosedTick < ReopenGuardMilliseconds) return;

        isOpening = true;
        try
        {
            var apps = await AppCatalog.LoadAsync();
            var drawer = new AppDrawerWindow(apps);
            openDrawer = drawer;
            drawer.Closed += (_, _) =>
            {
                openDrawer = null;
                ComeBack(); // the button returns when the drawer goes away
            };
            drawer.Show();
            drawer.Activate();

            // The drawer covers the screen, so the button fades away while it's open. Checked after Activate because
            // a drawer that closes at once (it closes when it loses focus) has already brought the button back.
            if (drawer.IsVisible) Motion.FadeTo(this, 0, Motion.Fast, completed: () => { if (Opacity == 0) Hide(); });
            AppCatalog.Refresh(); // pick up newly installed apps for the next open
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or COMException)
        {
            MessageBox.Show($"Couldn't list apps:\n{ex.Message}", "Folder Tiles",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            isOpening = false;
        }
    }
}
