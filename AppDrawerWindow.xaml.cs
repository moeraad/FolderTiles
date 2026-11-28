using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Shapes;
using System.Windows.Threading;

namespace FolderTiles;

/// <summary>Full-screen overlay listing every app in pages; navigate with wheel, swipe, arrows or the dots.</summary>
public partial class AppDrawerWindow : Window
{
    private const double CellWidth = 146;  // an app tile (136 wide) plus breathing room
    private const double CellHeight = 138; // an app tile (128 tall) plus breathing room
    private const double SideMargin = 80;
    private const double ChromeHeight = 200; // search box above and page dots below, with their margins
    private const double SwipeThreshold = 60;
    private const double ActiveDotOpacity = 0.9;
    private const double IdleDotOpacity = 0.35;
    private static readonly Duration SlideDuration = new(TimeSpan.FromMilliseconds(260));
    private static readonly TimeSpan UndoVisibleFor = TimeSpan.FromSeconds(8);
    private const double OpenStartScale = 0.94; // the grid of apps zooms up from this size when the drawer opens
    private const double ActiveDotScale = 1.35;
    private const double CrossfadeFrom = 0.35;
    private const double UndoRise = 18; // pixels the undo bar slides up as it appears
    private const double AddCardStartScale = 0.94;
    private const double CarriedIconOpacity = 0.35; // an icon's place in the grid while it is being carried
    private const double MarkerInset = 22;           // gap above and below the drop marker within a cell
    private const double EdgeZone = 90;              // pixels from the grid's left or right edge that flip the page
    private static readonly TimeSpan EdgePageDelay = TimeSpan.FromMilliseconds(650);

    /// <summary>One screenful of apps laid out as a grid of the given size.</summary>
    public sealed record DrawerPage(IReadOnlyList<AppEntry> Apps, int Columns, int Rows, double Width, double Height);

    private readonly IReadOnlyList<AppEntry> apps;
    private readonly int columns;
    private int rows = 1; // fewer when the pinned row is showing, since it takes room from the grid
    private IReadOnlyList<AppEntry> shownApps = [];
    private ICollectionView? pickerView;

    // Rearranging: an icon pressed (possible drag), the one being carried, and where it would land.
    private AppEntry? pressedApp;
    private Point appPressPoint;
    private bool isDraggingApp;
    private AppEntry? draggedApp;
    private FrameworkElement? draggedCell;
    private int dropIndex;
    private int edgeDirection;
    private readonly DispatcherTimer edgeTimer;
    private IReadOnlyList<AppPickerItem> pickerItems = [];
    private IReadOnlyList<string> lastRemovedIds = [];
    private readonly DispatcherTimer undoTimer;
    private int pageIndex;
    private int pageCount;
    private double swipeStartX;
    private bool isSwiping;

    public AppDrawerWindow(IReadOnlyList<AppEntry> apps)
    {
        InitializeComponent();

        var area = SystemParameters.WorkArea;
        (Left, Top, Width, Height) = (area.Left, area.Top, area.Width, area.Height);

        // The grid takes whatever room the screen leaves after the search box, the page dots and the margins (and the
        // pinned row, when it shows: the number of rows is worked out each time the apps are laid out).
        var availableWidth = Math.Max(CellWidth, area.Width - 2 * SideMargin);
        columns = Math.Max(1, (int)(availableWidth / CellWidth));

        undoTimer = new DispatcherTimer(UndoVisibleFor, DispatcherPriority.Background, (_, _) => HideUndo(), Dispatcher);
        undoTimer.Stop();
        edgeTimer = new DispatcherTimer(EdgePageDelay, DispatcherPriority.Background, (_, _) => OnEdgePagingTick(), Dispatcher);
        edgeTimer.Stop();

        this.apps = apps;
        ApplyFilter();

        // The drawer fades in while the grid of apps zooms up to size.
        Motion.FadeWindowIn(this);
        Loaded += (_, _) =>
        {
            SearchBox.Focus();
            Motion.PopIn(Viewport, from: OpenStartScale);
        };
    }

    /// <summary>Closes the drawer with its fade; used by the hotkey, which toggles it.</summary>
    public void Dismiss() => CloseAnimated();

    // The drawer fades out before closing. The close time is noted now, not when the fade ends, so the click that
    // dismissed the drawer isn't mistaken for a click that opens it again.
    private void CloseAnimated()
    {
        LastClosedTick = Environment.TickCount64;
        Motion.CloseWithFade(this);
    }

    // Lays the given apps out in pages and shows the given one (the first, unless told otherwise).
    private void ShowApps(IReadOnlyList<AppEntry> shown, int page = 0, bool crossfade = false)
    {
        shownApps = shown;
        var pages = shown.Chunk(columns * rows)
            .Select(chunk => new DrawerPage(chunk, columns, rows, Viewport.Width, Viewport.Height))
            .ToList();
        pageCount = pages.Count;
        pageIndex = Math.Clamp(page, 0, Math.Max(pageCount - 1, 0));
        PagesShift.BeginAnimation(TranslateTransform.XProperty, null);
        PagesShift.X = -pageIndex * Viewport.Width;
        PagesHost.ItemsSource = pages;
        EmptyText.Visibility = pageCount == 0 ? Visibility.Visible : Visibility.Collapsed;
        BuildDots();

        // After an app is removed or put back, the new grid fades in over the old one instead of snapping.
        if (crossfade)
        {
            PagesHost.Opacity = CrossfadeFrom;
            Motion.FadeTo(PagesHost, 1, Motion.Fast);
        }
    }

    // What the grid shows: every app the user hasn't removed, narrowed by the search text.
    private void ApplyFilter(bool keepPage = false)
    {
        var query = SearchBox.Text.Trim();
        var removed = AppSettings.RemovedApps;
        ShowPinned(query.Length == 0, removed);
        var matches = OrderedApps()
            .Where(app => !removed.Contains(app.AppId))
            .Where(app => query.Length == 0 || app.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase))
            .ToList();

        EmptyText.Text = query.Length > 0 ? "No apps found" : "No apps in the drawer. Use + to add some.";
        ShowApps(matches, keepPage ? pageIndex : 0, crossfade: keepPage);

        // The button removes what is on show, so it names how many when a search has narrowed that down.
        RemoveAllButton.Visibility = matches.Count == 0 ? Visibility.Collapsed : Visibility.Visible;
        RemoveAllText.Text = query.Length == 0 ? "Remove all" : $"Remove {matches.Count} {(matches.Count == 1 ? "app" : "apps")}";
    }

    private void OnSearchChanged(object sender, TextChangedEventArgs e) => ApplyFilter();

    // ---------------------------------------------------------------------------------------------- pinned apps

    private const double PinnedStripHeight = 118; // the pinned row with its heading and margin

    // Shows the pinned row when nothing is being searched for and something is pinned, and sizes the grid to the room
    // that is left, so the rows of apps never run under the page dots.
    private void ShowPinned(bool isShown, IReadOnlySet<string> removed)
    {
        var pinned = isShown
            ? AppSettings.PinnedApps
                .Select(id => apps.FirstOrDefault(app => app.AppId.Equals(id, StringComparison.OrdinalIgnoreCase)))
                .OfType<AppEntry>()
                .Where(app => !removed.Contains(app.AppId))
                .ToList()
            : [];

        PinnedList.ItemsSource = pinned;
        PinnedSection.Visibility = pinned.Count > 0 ? Visibility.Visible : Visibility.Collapsed;

        var availableHeight = Math.Max(CellHeight,
            SystemParameters.WorkArea.Height - ChromeHeight - (pinned.Count > 0 ? PinnedStripHeight : 0));
        rows = Math.Max(1, (int)(availableHeight / CellHeight));
        (Viewport.Width, Viewport.Height) = (columns * CellWidth, rows * CellHeight);
    }

    // Right-click on an app: the first item pins it to the top row or takes it off again, so it is worded to match.
    private void OnAppMenuOpening(object sender, ContextMenuEventArgs e)
    {
        if (sender is FrameworkElement { DataContext: AppEntry app, ContextMenu: { } menu } && menu.Items[0] is MenuItem pin)
            pin.Header = AppSettings.IsPinned(app.AppId) ? "Unpin from top" : "Pin to top";
    }

    private void OnTogglePin(object sender, RoutedEventArgs e)
    {
        if (((MenuItem)sender).Parent is not ContextMenu { PlacementTarget: FrameworkElement { DataContext: AppEntry app } }) return;

        AppSettings.TogglePinned(app.AppId);
        ApplyFilter(keepPage: true);
    }

    private void OnPinnedClick(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is AppEntry app) Launch(app);
    }

    // The user's own order first; anything they haven't placed (apps installed later) follows, alphabetically as before.
    private IEnumerable<AppEntry> OrderedApps()
    {
        var saved = AppSettings.AppOrder;
        if (saved.Count == 0) return apps;

        var rank = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (var i = 0; i < saved.Count; i++) rank[saved[i]] = i;
        return apps.OrderBy(app => rank.TryGetValue(app.AppId, out var position) ? position : int.MaxValue);
    }

    // ---------------------------------------------------------------------------------------------- rearranging

    // Pressing an icon starts a possible drag; letting go without moving is a click that launches it.
    private void OnAppPress(object sender, MouseButtonEventArgs e)
    {
        pressedApp = ((FrameworkElement)sender).DataContext as AppEntry;
        appPressPoint = e.GetPosition(this);
    }

    private void OnAppMove(object sender, MouseEventArgs e)
    {
        if (isDraggingApp)
        {
            ContinueDrag(e);
            return;
        }

        // With a search active the grid shows only some of the apps, so "where it goes" has no clear meaning.
        if (pressedApp is null || e.LeftButton != MouseButtonState.Pressed || SearchBox.Text.Trim().Length > 0) return;

        var moved = e.GetPosition(this) - appPressPoint;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        StartDrag((FrameworkElement)sender, pressedApp, e);
    }

    private void StartDrag(FrameworkElement cell, AppEntry app, MouseEventArgs e)
    {
        draggedApp = app;
        draggedCell = cell;
        isDraggingApp = true;
        pressedApp = null; // this press is a drag now, so its release must not launch the app
        isSwiping = false; // and must not turn the page either

        cell.CaptureMouse(); // keeps the drag going wherever the pointer travels
        cell.Opacity = CarriedIconOpacity;
        DragGhostImage.Source = app.Icon;
        DragGhost.Visibility = Visibility.Visible;
        Motion.PopIn(DragGhost, from: 0.8);
        ContinueDrag(e);
    }

    // Moves the floating icon with the pointer, works out which slot it is over, and pages if it's at an edge.
    private void ContinueDrag(MouseEventArgs e)
    {
        var window = e.GetPosition(this);
        DragGhost.Margin = new Thickness(window.X - DragGhost.Width / 2, window.Y - DragGhost.Height / 2, 0, 0);

        dropIndex = SlotAt(e.GetPosition(Viewport));
        ShowDropMarker();
        UpdateEdgePaging(window.X);
    }

    // The position, in the whole list, of the cell under a point in the viewport (clamped to the cells that exist).
    private int SlotAt(Point inViewport)
    {
        var column = Math.Clamp((int)(inViewport.X / CellWidth), 0, columns - 1);
        var row = Math.Clamp((int)(inViewport.Y / CellHeight), 0, rows - 1);
        return Math.Clamp(pageIndex * columns * rows + row * columns + column, 0, Math.Max(shownApps.Count - 1, 0));
    }

    // A bar at the edge of the slot the icon would take: its left edge if it moves earlier, its right if later.
    private void ShowDropMarker()
    {
        var from = draggedApp is null ? -1 : IndexOfApp(draggedApp);
        if (from < 0 || dropIndex == from)
        {
            DropMarker.Visibility = Visibility.Collapsed;
            return;
        }

        var onPage = dropIndex - pageIndex * columns * rows;
        var column = onPage % columns;
        var row = onPage / columns;
        DropMarker.Height = CellHeight - MarkerInset * 2;
        Canvas.SetLeft(DropMarker, column * CellWidth + (dropIndex < from ? 0 : CellWidth) - DropMarker.Width / 2);
        Canvas.SetTop(DropMarker, row * CellHeight + MarkerInset);
        DropMarker.Visibility = Visibility.Visible;
    }

    private int IndexOfApp(AppEntry app)
    {
        for (var i = 0; i < shownApps.Count; i++)
            if (shownApps[i].AppId == app.AppId) return i;
        return -1;
    }

    // Holding the icon at the left or right edge flips pages, so it can be carried to a page that isn't showing.
    private void UpdateEdgePaging(double windowX)
    {
        var viewportLeft = Viewport.TranslatePoint(new Point(0, 0), this).X;
        var direction = windowX < viewportLeft + EdgeZone ? -1 : windowX > viewportLeft + Viewport.Width - EdgeZone ? 1 : 0;
        if (direction == edgeDirection) return;

        edgeDirection = direction;
        edgeTimer.Stop();
        if (direction != 0) edgeTimer.Start();
    }

    private void OnEdgePagingTick()
    {
        if (!isDraggingApp || edgeDirection == 0) return;

        GoToPage(pageIndex + edgeDirection);
        dropIndex = SlotAt(Mouse.GetPosition(Viewport)); // the slot under the pointer is a different one on the new page
        ShowDropMarker();
    }

    // Ends the drag. When committed the app takes the slot it was dropped on and the others shift to make room.
    private void FinishDrag(bool commit)
    {
        if (!isDraggingApp) return;

        var app = draggedApp;
        var cell = draggedCell;
        isDraggingApp = false;
        draggedApp = null;
        draggedCell = null;
        edgeTimer.Stop();
        edgeDirection = 0;
        DragGhost.Visibility = Visibility.Collapsed;
        DropMarker.Visibility = Visibility.Collapsed;
        if (cell is not null)
        {
            cell.Opacity = 1;
            cell.ReleaseMouseCapture();
        }

        var from = app is null ? -1 : IndexOfApp(app);
        if (!commit || app is null || from < 0 || dropIndex == from) return;

        var order = shownApps.ToList();
        order.RemoveAt(from);
        order.Insert(dropIndex, app);
        SaveOrder(order);
        ApplyFilter(keepPage: true);
    }

    // The new order covers the apps shown; removed apps follow them, so putting one back adds it at the end.
    private void SaveOrder(IReadOnlyList<AppEntry> shownInOrder)
    {
        var removed = AppSettings.RemovedApps;
        var hidden = apps.Where(app => removed.Contains(app.AppId));
        AppSettings.SetAppOrder(shownInOrder.Concat(hidden).Select(app => app.AppId));
    }

    // If the capture is taken away mid-drag (another window grabs the mouse), the drag is cancelled.
    private void OnAppLostCapture(object sender, MouseEventArgs e)
    {
        if (isDraggingApp && ReferenceEquals(sender, draggedCell)) FinishDrag(commit: false);
    }

    // Right-click > Remove from drawer: hides the app here without uninstalling it. Stays on the same page.
    private void OnRemoveApp(object sender, RoutedEventArgs e)
    {
        if (((MenuItem)sender).Parent is not ContextMenu { PlacementTarget: FrameworkElement { DataContext: AppEntry app } }) return;

        RemoveFromDrawer([app], $"Removed {app.Name}");
    }

    // Removes every app currently shown: all of them, or just the ones matching the search.
    private void OnRemoveAllClick(object sender, MouseButtonEventArgs e)
    {
        if (shownApps.Count == 0) return;

        RemoveFromDrawer(shownApps, $"Removed {shownApps.Count} {(shownApps.Count == 1 ? "app" : "apps")}");
    }

    private void RemoveFromDrawer(IReadOnlyList<AppEntry> removing, string message)
    {
        var ids = removing.Select(app => app.AppId).ToList();
        AppSettings.RemoveApps(ids);
        ApplyFilter(keepPage: true);
        ShowUndo(message, ids);
    }

    // The bar offers to put the last removal back, then goes away on its own.
    private void ShowUndo(string message, IReadOnlyList<string> removedIds)
    {
        lastRemovedIds = removedIds;
        UndoText.Text = message;
        UndoBar.Visibility = Visibility.Visible;
        Motion.Appear(UndoBar, riseFrom: UndoRise); // slides up from the bottom edge
        undoTimer.Stop();
        undoTimer.Start();
    }

    private void HideUndo()
    {
        undoTimer.Stop();
        Motion.FadeOutAndCollapse(UndoBar);
    }

    private void OnUndoClick(object sender, MouseButtonEventArgs e)
    {
        AppSettings.RestoreApps(lastRemovedIds);
        HideUndo();
        ApplyFilter(keepPage: true);
    }

    private void OnAddAppsClick(object sender, MouseButtonEventArgs e)
    {
        var removed = AppSettings.RemovedApps;
        pickerItems = apps.Select(app => new AppPickerItem(app, !removed.Contains(app.AppId))).ToList();

        pickerView = CollectionViewSource.GetDefaultView(pickerItems);
        pickerView.Filter = row => PickerMatches((AppPickerItem)row);
        PickerList.ItemsSource = pickerView;
        PickerSearch.Clear();
        AddPanel.Visibility = Visibility.Visible;
        AddPanel.Opacity = 0;
        Motion.FadeTo(AddPanel, 1, Motion.Fast);           // the backdrop dims in
        Motion.PopIn(AddCard, from: AddCardStartScale);    // and the card pops up
        PickerSearch.Focus();
        UpdateAddAll();
    }

    private bool PickerMatches(AppPickerItem row)
    {
        var query = PickerSearch.Text.Trim();
        return query.Length == 0 || row.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase);
    }

    private void OnPickerSearchChanged(object sender, TextChangedEventArgs e)
    {
        pickerView?.Refresh();
        UpdateAddAll();
    }

    // The rows the list shows that aren't in the drawer yet: what "Add all" would add.
    private List<AppPickerItem> Addable() => pickerItems.Where(PickerMatches).Where(row => !row.IsInDrawer).ToList();

    private void UpdateAddAll()
    {
        var count = Addable().Count;
        AddAllButton.Visibility = count == 0 ? Visibility.Collapsed : Visibility.Visible;
        AddAllText.Text = PickerSearch.Text.Trim().Length == 0 ? $"Add all ({count})" : $"Add {count}";
    }

    // Clicking an app in the list puts it into the drawer. The list stays open so several can be added.
    private void OnPickApp(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not AppPickerItem row || row.IsInDrawer) return;

        AppSettings.RestoreApp(row.App.AppId);
        row.IsInDrawer = true;
        ApplyFilter(keepPage: true);
        UpdateAddAll();
    }

    private void OnAddAllClick(object sender, MouseButtonEventArgs e)
    {
        var rows = Addable();
        if (rows.Count == 0) return;

        AppSettings.RestoreApps(rows.Select(row => row.App.AppId));
        foreach (var row in rows) row.IsInDrawer = true;
        ApplyFilter(keepPage: true);
        UpdateAddAll();
    }

    private void CloseAddPanel()
    {
        Motion.FadeOutAndCollapse(AddPanel);
        SearchBox.Focus();
    }

    private void OnCloseAddPanel(object sender, MouseButtonEventArgs e) => CloseAddPanel();

    // A click on the dim backdrop closes the list, not the whole drawer.
    private void OnAddBackdropClick(object sender, MouseButtonEventArgs e)
    {
        CloseAddPanel();
        e.Handled = true;
    }

    /// <summary>Tick count when any drawer last closed; the launcher uses it to ignore the click that dismissed it.</summary>
    public static long LastClosedTick { get; private set; }

    private void BuildDots()
    {
        DotsPanel.Children.Clear();
        if (pageCount <= 1) return;

        for (var i = 0; i < pageCount; i++)
        {
            var target = i;
            var dot = new Ellipse
            {
                Width = 9, Height = 9, Margin = new Thickness(6), Fill = Brushes.White,
                Cursor = Cursors.Hand, Opacity = i == pageIndex ? ActiveDotOpacity : IdleDotOpacity,
            };
            dot.MouseLeftButtonUp += (_, _) => GoToPage(target);
            var (dotScale, _) = Motion.TransformsOf(dot);
            dotScale.ScaleX = dotScale.ScaleY = i == pageIndex ? ActiveDotScale : 1;
            DotsPanel.Children.Add(dot);
        }
    }

    private void GoToPage(int target)
    {
        target = Math.Clamp(target, 0, Math.Max(pageCount - 1, 0));
        if (target == pageIndex) return;

        pageIndex = target;
        var slide = new DoubleAnimation(-pageIndex * Viewport.Width, SlideDuration)
        {
            EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut },
        };
        PagesShift.BeginAnimation(TranslateTransform.XProperty, slide);

        // The current page's dot brightens and swells; the others fade back.
        for (var i = 0; i < DotsPanel.Children.Count; i++)
        {
            var dot = (FrameworkElement)DotsPanel.Children[i];
            var isCurrent = i == pageIndex;
            Motion.FadeTo(dot, isCurrent ? ActiveDotOpacity : IdleDotOpacity, Motion.Fast);
            Motion.ScaleTo(dot, isCurrent ? ActiveDotScale : 1, Motion.Fast, Motion.Spring);
        }
    }

    private void OnAppClick(object sender, MouseButtonEventArgs e)
    {
        // Letting go after a drag drops the icon; it must not launch the app.
        if (isDraggingApp)
        {
            FinishDrag(commit: true);
            e.Handled = true;
            return;
        }

        // Only a press that started on this icon and never became a drag counts as a click on it.
        if (((FrameworkElement)sender).DataContext is not AppEntry app || pressedApp?.AppId != app.AppId) return;

        pressedApp = null;
        Launch(app);
    }

    private void LaunchFirstMatch()
    {
        if (shownApps.Count > 0) Launch(shownApps[0]);
    }

    private void Launch(AppEntry app)
    {
        CloseAnimated();
        try
        {
            Process.Start(new ProcessStartInfo("explorer.exe", $"shell:AppsFolder\\{app.AppId}"));
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            MessageBox.Show($"Couldn't start \"{app.Name}\":\n{ex.Message}", "Folder Tiles",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnSwipeStart(object sender, MouseButtonEventArgs e)
    {
        swipeStartX = e.GetPosition(this).X;
        isSwiping = true;
    }

    private void OnSwipeEnd(object sender, MouseButtonEventArgs e)
    {
        if (!isSwiping || isDraggingApp) return; // an icon being dropped is not a swipe
        isSwiping = false;

        var travelled = e.GetPosition(this).X - swipeStartX;
        if (Math.Abs(travelled) < SwipeThreshold) return;

        GoToPage(pageIndex + (travelled < 0 ? 1 : -1));
        e.Handled = true; // a drag must not also launch the app under the cursor
    }

    private void OnMouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (AddPanel.Visibility != Visibility.Visible) GoToPage(pageIndex + (e.Delta < 0 ? 1 : -1));
    }

    private void OnKeyDown(object sender, KeyEventArgs e)
    {
        // Esc during a drag puts the icon back, rather than closing the drawer.
        if (isDraggingApp)
        {
            if (e.Key == Key.Escape) FinishDrag(commit: false);
            e.Handled = true;
            return;
        }

        // While the "Add apps" list is open it gets the keys: Esc clears its search, then closes it.
        if (AddPanel.Visibility == Visibility.Visible)
        {
            if (e.Key != Key.Escape) return;

            if (PickerSearch.Text.Length > 0) PickerSearch.Clear();
            else CloseAddPanel();
            e.Handled = true;
            return;
        }

        switch (e.Key)
        {
            case Key.Escape when SearchBox.Text.Length > 0: SearchBox.Clear(); break; // first Esc clears the search
            case Key.Escape: CloseAnimated(); break;
            case Key.Enter: LaunchFirstMatch(); break;
            case Key.Right or Key.PageDown: GoToPage(pageIndex + 1); break;
            case Key.Left or Key.PageUp: GoToPage(pageIndex - 1); break;
            case Key.Home: GoToPage(0); break;
            case Key.End: GoToPage(pageCount - 1); break;
        }
    }

    // Clicks on empty backdrop dismiss the drawer; clicks inside the panel must not.
    private void OnBackdropClick(object sender, MouseButtonEventArgs e) => CloseAnimated();

    private void OnPanelMouseDown(object sender, MouseButtonEventArgs e) => e.Handled = true;

    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (IsVisible) CloseAnimated();
    }

    private void OnClosed(object? sender, EventArgs e)
    {
        undoTimer.Stop();
        edgeTimer.Stop();
        LastClosedTick = Environment.TickCount64;
    }
}
