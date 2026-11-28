using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace FolderTiles;

/// <summary>
/// Android-style folder tile. Collapsed it shows the first few items as small icons;
/// clicking it expands a panel listing everything in the backing folder.
/// </summary>
public partial class FolderTile : UserControl
{
    private const int MaxPreviewItems = 6;
    private const int MinPanelColumns = 3;
    private const double ItemCellWidth = 92;    // an item (88 wide) plus its margin
    private const double ItemCellHeight = 104;  // an item with a two-line label plus its margin
    private const double PanelChromeWidth = 68; // panel margin (shadow room), padding and a little slack
    private const double PanelChromeHeight = 170; // margin, padding, title row and a little slack
    private const double HiddenOpacity = 0;
    private const double TileWidth = 112; // matches Width in the XAML
    private const double MinPinnedWidth = 220;
    private const double MinPinnedHeight = 150;
    private const int SwatchColumns = 6;
    private const double SwatchSize = 26;
    private static readonly Brush SwatchRestBorder = Freeze(new SolidColorBrush(Color.FromArgb(0x59, 0xFF, 0xFF, 0xFF)));
    private const string PinGlyph = "";
    private const string UnpinGlyph = "";
    private const int ReopenGuardMilliseconds = 250;
    private static readonly TimeSpan DismissPollInterval = TimeSpan.FromMilliseconds(20);
    private static readonly TimeSpan RefreshDebounce = TimeSpan.FromMilliseconds(250);
    private const double PanelStartScale = 0.55; // the popup grows from this size
    private const double HoverScale = 1.05;
    private const double PressedScale = 0.95;
    private const double DropScale = 1.1; // a tile under files being dragged over it
    private const double CarriedItemOpacity = 0.4; // an item while it is being dragged out of its tile
    private static readonly TimeSpan HoverControlsFadeIn = TimeSpan.FromMilliseconds(140);
    private static readonly TimeSpan HoverControlsFadeOut = TimeSpan.FromMilliseconds(380); // lingers a moment as it goes

    public static readonly DependencyProperty FolderPathProperty = DependencyProperty.Register(
        nameof(FolderPath), typeof(string), typeof(FolderTile),
        new PropertyMetadata(string.Empty, (d, _) => ((FolderTile)d).Attach()));

    private static readonly Brush DropHighlightBackground = Freeze(new SolidColorBrush(Color.FromArgb(0xEE, 0x3B, 0x52, 0x7A)));
    private static readonly Brush DropHighlightBorder = Freeze(new SolidColorBrush(Color.FromRgb(0x7F, 0xB2, 0xFF)));

    private readonly DispatcherTimer refreshTimer;
    private readonly DispatcherTimer dismissTimer;
    private static readonly Thickness SelectedBorderThickness = new(2.5);
    private static readonly Brush MenuTargetBackground = Freeze(new SolidColorBrush(Color.FromArgb(0x55, 0xFF, 0xFF, 0xFF)));

    private Brush restBackground;
    private string? colorName;
    private double? transparency;
    private bool isUpdatingSlider;
    private bool hasUnsavedTransparency;
    private readonly Brush restBorder;
    private readonly Thickness restBorderThickness;
    private bool isSelected;
    private bool isDropTarget;
    private bool isHover;
    private bool isShellMenuOpen;
    private bool isDraggingItem;
    private FolderItem? pressedItem;
    private Point itemPressPoint;
    private FileSystemWatcher? watcher;
    private string? customTitle;
    private long lastClosedTick;
    private int itemCount;

    public FolderTile()
    {
        InitializeComponent();
        refreshTimer = new DispatcherTimer(RefreshDebounce, DispatcherPriority.Background, (_, _) => Refresh(), Dispatcher);
        refreshTimer.Stop();
        dismissTimer = new DispatcherTimer(DismissPollInterval, DispatcherPriority.Input, (_, _) => CloseIfDismissed(), Dispatcher);
        dismissTimer.Stop();
        restBackground = TileHost.Background;
        restBorder = TileHost.BorderBrush;
        restBorderThickness = TileHost.BorderThickness;

        BuildColorMenu();
        ApplyAppearance();

        // The pin icon and the scrollbar are only there while the pointer is over the panel (popup or pinned).
        ExpandedPanel.MouseEnter += (_, _) => UpdatePanelHoverControls();
        ExpandedPanel.MouseLeave += (_, _) => UpdatePanelHoverControls();
        PinnedPanel.MouseEnter += (_, _) => UpdatePanelHoverControls();
        PinnedPanel.MouseLeave += (_, _) => UpdatePanelHoverControls();
        AllScroll.Loaded += (_, _) => UpdatePanelHoverControls(animate: false); // moving between popup and pinned reloads it

        MenuDismissal.Attach(TileHost.ContextMenu); // Esc or a click elsewhere closes it, even on the desktop layer

        // A transparency chosen with the menu's slider is saved when the menu closes, not on every nudge of the slider.
        TileHost.ContextMenu.Closed += (_, _) =>
        {
            if (!hasUnsavedTransparency) return;
            hasUnsavedTransparency = false;
            LayoutChanged?.Invoke(this, EventArgs.Empty);
        };

        // Presses on the tile are taken by TileDrag first, hence the handled-too handlers for the press dip.
        TileHost.MouseEnter += (_, _) => { isHover = true; ApplyTileScale(); };
        TileHost.MouseLeave += (_, _) => { isHover = false; ApplyTileScale(); };
        TileHost.AddHandler(PreviewMouseLeftButtonDownEvent,
            new MouseButtonEventHandler((_, _) => Motion.ScaleTo(TileHost, PressedScale)), handledEventsToo: true);
        TileHost.AddHandler(PreviewMouseLeftButtonUpEvent,
            new MouseButtonEventHandler((_, _) => ApplyTileScale()), handledEventsToo: true);
    }

    /// <summary>
    /// True when the app created this tile's folder, so it may rename it with the tile and remove it with the tile.
    /// False for a folder the user pinned as a tile, which is never renamed or deleted.
    /// </summary>
    public bool IsManaged { get; set; }

    // Shows the pin icon and the scrollbar while the pointer is over the panel and fades them out when it leaves, so
    // an idle panel is just its title and its items. The scrollbar belongs to the list's template, so it is looked up.
    private void UpdatePanelHoverControls(bool animate = true)
    {
        var shown = ExpandedPanel.IsMouseOver || PinnedPanel.IsMouseOver;
        var opacity = shown ? 1.0 : 0.0;
        var duration = shown ? HoverControlsFadeIn : HoverControlsFadeOut;

        AllScroll.ApplyTemplate();
        var scrollBar = AllScroll.Template?.FindName("PART_VerticalScrollBar", AllScroll) as ScrollBar;
        foreach (UIElement control in new UIElement?[] { PinButton, scrollBar }.OfType<UIElement>())
        {
            if (animate) Motion.FadeTo(control, opacity, duration);
            else control.Opacity = opacity;
        }
    }

    /// <summary>Name of the tile's <see cref="TilePalette"/> colour; null means the default.</summary>
    public string? ColorName
    {
        get => colorName;
        set
        {
            colorName = value;
            ApplyAppearance();
        }
    }

    /// <summary>
    /// How see-through this tile and its panel are, from 0 (solid) to <see cref="AppSettings.MaxTransparency"/>. Null
    /// means the tile has no setting of its own and follows the default from the settings file.
    /// </summary>
    public double? Transparency
    {
        get => transparency;
        set
        {
            transparency = value is null ? null : Math.Clamp(value.Value, 0, AppSettings.MaxTransparency);
            ApplyAppearance();
        }
    }

    private double EffectiveTransparency => transparency ?? AppSettings.TileTransparency;

    // The tile's colour at its own transparency, for the small tile and for its panel (popup or pinned).
    private void ApplyAppearance()
    {
        var color = TilePalette.Find(colorName);
        restBackground = TilePalette.TileBrush(color, EffectiveTransparency);

        var panel = TilePalette.PanelBrush(color, EffectiveTransparency);
        ExpandedPanel.Background = panel;
        PinnedPanel.Background = panel;
        UpdateChrome();
    }

    // A grid of round swatches in the "Color" submenu.
    private void BuildColorMenu()
    {
        var grid = new UniformGrid { Columns = SwatchColumns, Margin = new Thickness(6, 4, 6, 6) };
        foreach (var color in TilePalette.Colors)
        {
            var swatch = new Border
            {
                Width = SwatchSize, Height = SwatchSize, Margin = new Thickness(3), CornerRadius = new CornerRadius(SwatchSize / 2),
                Background = TilePalette.TileBrush(color, 0), BorderBrush = SwatchRestBorder, BorderThickness = new Thickness(1.5),
                Cursor = Cursors.Hand, ToolTip = color.Name, Tag = color,
            };
            swatch.MouseLeftButtonUp += OnColorPicked;
            grid.Children.Add(swatch);
        }
        ColorMenu.ItemContainerStyle = (Style)Application.Current.FindResource("MenuHostItem"); // swatches aren't a row to highlight
        ColorMenu.Items.Add(grid);
    }

    // Shows the tile's current transparency on the slider when its submenu opens.
    private void OnTransparencyMenuOpened(object sender, RoutedEventArgs e)
    {
        TransparencySlider.Maximum = AppSettings.MaxTransparency * 100;
        SetSlider(EffectiveTransparency);
    }

    // Moves the slider without it being taken for the user changing the tile.
    private void SetSlider(double value)
    {
        isUpdatingSlider = true;
        TransparencySlider.Value = value * 100;
        TransparencyValue.Text = $"{Math.Round(value * 100)}%";
        isUpdatingSlider = false;
    }

    // The tile follows the slider as it moves, so the change can be judged by eye; it is saved when the menu closes.
    private void OnTransparencyChanged(object sender, RoutedPropertyChangedEventArgs<double> e)
    {
        if (isUpdatingSlider) return;

        Transparency = e.NewValue / 100;
        TransparencyValue.Text = $"{Math.Round(e.NewValue)}%";
        hasUnsavedTransparency = true;
    }

    // Letting go of the slider (or clicking a spot on it) is the choice being made, so the menu closes like it would
    // after any other item. That also saves it: the menu can't be dismissed any other way on the desktop layer.
    private void OnTransparencyReleased(object sender, MouseButtonEventArgs e) =>
        Dispatcher.BeginInvoke(() => TileHost.ContextMenu.IsOpen = false);

    // Gives the tile back to the default transparency.
    private void OnTransparencyReset(object sender, RoutedEventArgs e)
    {
        Transparency = null;
        SetSlider(EffectiveTransparency);
        hasUnsavedTransparency = true;
    }

    // Rings the swatch of the colour the tile has now.
    private void OnColorMenuOpened(object sender, RoutedEventArgs e)
    {
        var current = TilePalette.Find(colorName);
        foreach (Border swatch in ((UniformGrid)ColorMenu.Items[0]).Children)
        {
            var isCurrent = swatch.Tag == current;
            swatch.BorderBrush = isCurrent ? Brushes.White : SwatchRestBorder;
            swatch.BorderThickness = new Thickness(isCurrent ? 3 : 1.5);
        }
    }

    private void OnColorPicked(object sender, MouseButtonEventArgs e)
    {
        var color = (TileColor)((Border)sender).Tag;
        ColorName = color == TilePalette.Default ? null : color.Name;
        TileHost.ContextMenu.IsOpen = false;
        LayoutChanged?.Invoke(this, EventArgs.Empty); // the host saves the tile's colour with its position
    }

    /// <summary>Raised when the user picks one of the "Arrange selected tiles" commands.</summary>
    public event EventHandler<ArrangeCommand>? ArrangeRequested;

    /// <summary>Whether the tile is part of the current selection; selected tiles get a highlighted outline.</summary>
    public bool IsSelected
    {
        get => isSelected;
        set
        {
            isSelected = value;
            UpdateChrome();
        }
    }

    /// <summary>True while this tile is one of two or more selected tiles, which is when arranging makes sense.</summary>
    public bool CanArrange { get; set; }

    private void UpdateChrome()
    {
        TileHost.Background = isDropTarget ? DropHighlightBackground : restBackground;
        TileHost.BorderBrush = isDropTarget || isSelected ? DropHighlightBorder : restBorder;
        TileHost.BorderThickness = isSelected ? SelectedBorderThickness : restBorderThickness;

        PinnedPanel.BorderBrush = isDropTarget || isSelected ? DropHighlightBorder : restBorder;
        PinnedPanel.BorderThickness = isSelected ? SelectedBorderThickness : restBorderThickness;
    }

    private void OnArrange(object sender, RoutedEventArgs e)
    {
        if (((FrameworkElement)sender).Tag is string name && Enum.TryParse<ArrangeCommand>(name, out var command))
            ArrangeRequested?.Invoke(this, command);
    }

    /// <summary>Raised when the user picks "Remove tile". With no subscriber the tile has no context menu.</summary>
    public event EventHandler? RemoveRequested;

    /// <summary>Raised when the user picks "Rename".</summary>
    public event EventHandler? RenameRequested;

    /// <summary>A name chosen by the user; null (or blank) shows the folder's own name instead.</summary>
    public string? CustomTitle
    {
        get => customTitle;
        set
        {
            customTitle = string.IsNullOrWhiteSpace(value) ? null : value.Trim();
            ApplyTitle();
        }
    }

    /// <summary>The name currently shown under the tile.</summary>
    public string DisplayTitle => TitleText.Text;

    private void ApplyTitle()
    {
        var title = customTitle ?? System.IO.Path.GetFileName(FolderPath.TrimEnd('\\', '/'));
        TitleText.Text = title;
        PanelTitle.Text = title;
    }

    private static Brush Freeze(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    /// <summary>
    /// Whether a press on <paramref name="source"/> should start dragging the tile: the collapsed square, or, once
    /// pinned, the panel's title row (but not the pin button on it).
    /// </summary>
    public bool IsDragHandle(object? source) => IsPinned
        ? TileDrag.IsInside(source, PanelHeader) && !TileDrag.IsInside(source, PinButton)
        : TileDrag.IsInside(source, TileHost);

    /// <summary>True while the panel is pinned open on the desktop instead of showing as a small tile.</summary>
    public bool IsPinned { get; private set; }

    /// <summary>The pinned panel's size; only meaningful while <see cref="IsPinned"/>.</summary>
    public Size PinnedSize => new(PinnedPanel.Width, PinnedPanel.Height);

    /// <summary>Raised after the user pins, unpins or resizes the panel, so the new layout can be saved.</summary>
    public event EventHandler? LayoutChanged;

    /// <summary>Pins the panel open at the given size (or back to a small tile). Does not raise <see cref="LayoutChanged"/>.</summary>
    public void SetPinned(bool pinned, Size size = default)
    {
        if (pinned == IsPinned) return;
        IsPinned = pinned;

        if (pinned)
        {
            PinnedPanel.Width = Math.Max(MinPinnedWidth, size.Width);
            PinnedPanel.Height = Math.Max(MinPinnedHeight, size.Height);
            ExpandedPopup.IsOpen = false;
            ExpandedPanel.Child = null;
            PinnedBody.Child = PanelContent;
            PanelHeader.ContextMenu = TileHost.ContextMenu; // the tile's menu (rename, remove, …) lives on the title row now
            AllScroll.MaxHeight = double.PositiveInfinity; // the list fills the panel and scrolls inside it
        }
        else
        {
            PinnedBody.Child = null;
            ExpandedPanel.Child = PanelContent;
            PanelHeader.ContextMenu = null;
            SizePanelFor(itemCount);
        }

        Width = pinned ? double.NaN : TileWidth;
        PinnedPanel.Visibility = pinned ? Visibility.Visible : Visibility.Collapsed;
        TileHost.Visibility = TitleText.Visibility = pinned ? Visibility.Collapsed : Visibility.Visible;
        SetCollapsedTileVisible(true);
        PinButton.Text = pinned ? UnpinGlyph : PinGlyph;
        PinButton.ToolTip = pinned ? "Unpin" : "Pin open";
    }

    private void OnPinClick(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (IsPinned)
        {
            SetPinned(false);
        }
        else if (!PinOverPopup())
        {
            return;
        }

        Motion.PopIn(IsPinned ? PinnedPanel : TileHost); // the panel settles onto the desktop, or the tile pops back
        LayoutChanged?.Invoke(this, EventArgs.Empty);
    }

    // Pins the panel where the popup is showing it, at the size it has.
    private bool PinOverPopup()
    {
        if (Parent is not Canvas surface) return false;

        var size = new Size(ExpandedPanel.ActualWidth, ExpandedPanel.ActualHeight);
        var tileCentre = surface.PointFromScreen(
            TileHost.PointToScreen(new Point(TileHost.ActualWidth / 2, TileHost.ActualHeight / 2)));

        SetPinned(true, size);
        Canvas.SetLeft(this, Math.Clamp(tileCentre.X - size.Width / 2, 0, Math.Max(0, surface.ActualWidth - size.Width)));
        Canvas.SetTop(this, Math.Clamp(tileCentre.Y - size.Height / 2, 0, Math.Max(0, surface.ActualHeight - size.Height)));
        return true;
    }

    // Where the pointer and the panel's size were when the resize began. The size is worked out from how far the pointer
    // has travelled since, never from the drag's own step values: those are measured from the grip, which sits on the
    // panel's corner, so as soon as snapping made the panel differ from the pointer the grip would jump and every step
    // would overcorrect, which showed as shaking.
    private Point gripStartPointer;
    private Size gripStartSize;

    private void OnGripStart(object sender, DragStartedEventArgs e)
    {
        gripStartPointer = PointerOnDesktop();
        gripStartSize = new Size(PinnedPanel.Width, PinnedPanel.Height);
    }

    private Point PointerOnDesktop() => Parent is Canvas surface ? Mouse.GetPosition(surface) : default;

    private void OnGripDrag(object sender, DragDeltaEventArgs e)
    {
        // Stays inside the desktop, so the grip can't be dragged out of reach.
        var room = Parent is Canvas surface
            ? new Size(surface.ActualWidth - Canvas.GetLeft(this), surface.ActualHeight - Canvas.GetTop(this))
            : new Size(double.PositiveInfinity, double.PositiveInfinity);

        // Outside the desktop host (the preview window) there is no fixed frame to measure in, so the steps are used.
        var width = Parent is Canvas
            ? gripStartSize.Width + PointerOnDesktop().X - gripStartPointer.X
            : PinnedPanel.Width + e.HorizontalChange;
        var height = Parent is Canvas
            ? gripStartSize.Height + PointerOnDesktop().Y - gripStartPointer.Y
            : PinnedPanel.Height + e.VerticalChange;

        if (Parent is Canvas && !TileSnapper.IsDisabled)
        {
            // The panel's right and bottom edges land on grid lines; its top-left is wherever it sits on the desktop.
            var (left, top) = (Canvas.GetLeft(this), Canvas.GetTop(this));
            width = TileSnapper.ToGrid(left + width) - left;
            height = TileSnapper.ToGrid(top + height) - top;
        }

        PinnedPanel.Width = Math.Clamp(width, MinPinnedWidth, Math.Max(MinPinnedWidth, room.Width));
        PinnedPanel.Height = Math.Clamp(height, MinPinnedHeight, Math.Max(MinPinnedHeight, room.Height));
    }

    /// <summary>
    /// The rectangle a person sees for this tile if it were at <paramref name="position"/> on the desktop: the square
    /// of a small tile (not the label or the control's padding), or the whole panel of a pinned one.
    /// </summary>
    public Rect VisibleBoundsAt(Point position) => IsPinned
        ? new Rect(position.X, position.Y, PinnedPanel.ActualWidth, PinnedPanel.ActualHeight)
        : new Rect(position.X + (ActualWidth - TileHost.ActualWidth) / 2, position.Y, TileHost.ActualWidth, TileHost.ActualHeight);

    private void OnGripDone(object sender, DragCompletedEventArgs e) => LayoutChanged?.Invoke(this, EventArgs.Empty);

    public string FolderPath
    {
        get => (string)GetValue(FolderPathProperty);
        set => SetValue(FolderPathProperty, value);
    }

    /// <summary>(Re)binds the tile to the current folder and starts watching it for changes.</summary>
    private void Attach()
    {
        StopWatching();
        Refresh();

        if (!Directory.Exists(FolderPath)) return;

        watcher = new FileSystemWatcher(FolderPath) { EnableRaisingEvents = true };
        FileSystemEventHandler onChange = (_, _) => ScheduleRefresh();
        watcher.Created += onChange;
        watcher.Deleted += onChange;
        watcher.Changed += onChange;
        watcher.Renamed += (_, _) => ScheduleRefresh();
    }

    private void StopWatching()
    {
        watcher?.Dispose();
        watcher = null;
    }

    /// <summary>Lets go of the folder so it can be renamed; <see cref="RebindTo"/> picks it up again.</summary>
    public void ReleaseFolder() => StopWatching();

    /// <summary>Points the tile at <paramref name="folder"/> and starts watching it, whether or not the path changed.</summary>
    public void RebindTo(string folder)
    {
        if (folder.Equals(FolderPath, StringComparison.Ordinal)) Attach();
        else FolderPath = folder; // the property change re-attaches
    }

    // FileSystemWatcher raises on a thread-pool thread and often in bursts; coalesce onto the UI thread.
    private void ScheduleRefresh() =>
        Dispatcher.BeginInvoke(() =>
        {
            refreshTimer.Stop();
            refreshTimer.Start();
        });

    private void Refresh()
    {
        refreshTimer.Stop();
        var items = FolderItem.Load(FolderPath);

        ApplyTitle();
        PreviewList.ItemsSource = items.Take(MaxPreviewItems).ToList();
        AllList.ItemsSource = items;
        EmptyText.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        itemCount = items.Count;
        if (!IsPinned) SizePanelFor(itemCount); // a pinned panel keeps the size the user gave it
    }

    // The panel grows with its contents: as many columns as the screen's width allows, added only until every
    // row fits the screen's height. Only a folder too big for the whole screen scrolls.
    private void SizePanelFor(int itemCount)
    {
        var area = SystemParameters.WorkArea;
        var maxColumns = Math.Max(MinPanelColumns, (int)((area.Width - PanelChromeWidth) / ItemCellWidth));
        var maxListHeight = Math.Max(ItemCellHeight, area.Height - PanelChromeHeight);

        var columns = Math.Min(maxColumns, Math.Max(MinPanelColumns, (int)Math.Ceiling(Math.Sqrt(itemCount))));
        while (columns < maxColumns && Math.Ceiling(itemCount / (double)columns) * ItemCellHeight > maxListHeight)
            columns++;

        ExpandedPanel.Width = columns * ItemCellWidth + PanelChromeWidth;
        AllScroll.MaxHeight = maxListHeight;
    }

    private void OnTileClick(object sender, MouseButtonEventArgs e) => Expand();

    /// <summary>Opens the expanded panel. Also called by <see cref="TileDrag"/> for a press that wasn't a drag.</summary>
    public void Expand()
    {
        // A click on the tile while the popup is open first dismisses it (StaysOpen=False);
        // without this guard the same click would immediately reopen it.
        if (IsPinned || Environment.TickCount64 - lastClosedTick < ReopenGuardMilliseconds) return;
        ExpandedPopup.IsOpen = true;
    }

    // The desktop host never takes focus, so the popup can't rely on WPF to notice an outside click or Esc.
    private void CloseIfDismissed()
    {
        if (!ExpandedPopup.IsOpen)
        {
            dismissTimer.Stop();
            return;
        }

        // While an item is being carried the mouse button is down outside the panel, which must not close the panel.
        if (isShellMenuOpen || isDraggingItem) return;

        // Both are read every poll (no short-circuit) so neither keeps a stale "pressed" flag.
        var escape = GlobalInput.EscapeWasPressed;
        var mouse = GlobalInput.MouseWasPressed;
        if (escape || (mouse && !IsCursorOverPanel()))
            ExpandedPopup.IsOpen = false;
    }

    private bool IsCursorOverPanel()
    {
        if (!GlobalInput.TryGetCursor(out var cursor)) return false;

        var topLeft = ExpandedPanel.PointToScreen(new Point(0, 0));
        var bottomRight = ExpandedPanel.PointToScreen(new Point(ExpandedPanel.ActualWidth, ExpandedPanel.ActualHeight));
        return new Rect(topLeft, bottomRight).Contains(cursor);
    }

    private void OnPopupOpened(object sender, EventArgs e)
    {
        GlobalInput.Reset(); // the click that opened the panel must not count as an outside click
        dismissTimer.Start();
        PinButton.Visibility = LayoutChanged is null ? Visibility.Collapsed : Visibility.Visible; // pinning needs a host to save it
        SetCollapsedTileVisible(false); // the panel replaces the tile, which would otherwise show through it

        // The panel grows out of the tile with a small overshoot while it fades in.
        PanelScale.ScaleX = PanelScale.ScaleY = PanelStartScale;
        Motion.Animate(PanelScale, System.Windows.Media.ScaleTransform.ScaleXProperty, 1, Motion.Normal, Motion.Spring);
        Motion.Animate(PanelScale, System.Windows.Media.ScaleTransform.ScaleYProperty, 1, Motion.Normal, Motion.Spring);
        ExpandedPanel.Opacity = 0;
        Motion.FadeTo(ExpandedPanel, 1, Motion.Fast);

        // The pointer is usually already over the new panel (it opened under it), so settle the hover-only controls.
        Dispatcher.BeginInvoke(() => UpdatePanelHoverControls(), DispatcherPriority.Loaded);
    }

    private void OnPopupClosed(object sender, EventArgs e)
    {
        dismissTimer.Stop();
        lastClosedTick = Environment.TickCount64;
        SetCollapsedTileVisible(true);
    }

    // Faded out rather than collapsed, so the tile keeps its place and the panel still centres on it.
    private void SetCollapsedTileVisible(bool isVisible)
    {
        var opacity = isVisible ? 1 : HiddenOpacity;
        TileHost.Opacity = opacity;
        TitleText.Opacity = opacity;
    }

    // Pressing an item starts a possible drag; letting go without moving is a click that opens it.
    private void OnItemPress(object sender, MouseButtonEventArgs e)
    {
        pressedItem = ((FrameworkElement)sender).DataContext as FolderItem;
        itemPressPoint = e.GetPosition((IInputElement)sender);
    }

    // Moving the pointer far enough with the button down picks the item up: it can be dropped on another tile's
    // panel (pinned or not), on a small tile, or on the desktop or an Explorer window.
    private void OnItemMove(object sender, MouseEventArgs e)
    {
        if (pressedItem is null || isDraggingItem || e.LeftButton != MouseButtonState.Pressed) return;

        var moved = e.GetPosition((IInputElement)sender) - itemPressPoint;
        if (Math.Abs(moved.X) < SystemParameters.MinimumHorizontalDragDistance &&
            Math.Abs(moved.Y) < SystemParameters.MinimumVerticalDragDistance)
        {
            return;
        }

        var item = pressedItem;
        pressedItem = null; // this press is a drag now, so its release must not open the item
        DragItem((FrameworkElement)sender, item);
    }

    private void DragItem(FrameworkElement source, FolderItem item)
    {
        isDraggingItem = true;
        source.Opacity = CarriedItemOpacity; // the item stays in its list, dimmed, until it has been moved
        try
        {
            // The same file-drop data Explorer uses, so tiles, Explorer windows and the desktop all accept it.
            var data = new DataObject(DataFormats.FileDrop, new[] { item.FullPath });
            DragDrop.DoDragDrop(source, data, DragDropEffects.Move | DragDropEffects.Copy);
        }
        catch (System.Runtime.InteropServices.COMException ex)
        {
            Trace.TraceWarning($"Folder Tiles: dragging '{item.FullPath}' failed: {ex.Message}");
        }
        finally
        {
            isDraggingItem = false;
            source.Opacity = 1;
            GlobalInput.Reset(); // the drag's own button presses must not count as clicks outside the panel
            Motion.ScaleTo(source, source.IsMouseOver ? Motion.GetHoverScale(source) : 1);
            Refresh(); // the item may have moved to another folder
        }
    }

    private void OnItemClick(object sender, MouseButtonEventArgs e)
    {
        // Only a press that started on this item and never became a drag counts as a click on it.
        if (((FrameworkElement)sender).DataContext is not FolderItem item || pressedItem != item) return;
        pressedItem = null;

        ExpandedPopup.IsOpen = false;
        try
        {
            Process.Start(new ProcessStartInfo(item.FullPath) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            MessageBox.Show($"Couldn't open \"{item.Name}\":\n{ex.Message}", "Folder Tiles",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnTileContextMenuOpening(object sender, ContextMenuEventArgs e)
    {
        e.Handled = RemoveRequested is null;

        var visibility = CanArrange ? Visibility.Visible : Visibility.Collapsed;
        ArrangeMenu.Visibility = visibility;
        ArrangeSeparator.Visibility = visibility;

        UndoMenu.Visibility = TileFolders.CanUndoLastDrop ? Visibility.Visible : Visibility.Collapsed;
    }

    // Puts the files from the last drop back where they came from. The tiles notice their folders changing and refresh.
    private void OnUndoMove(object sender, RoutedEventArgs e)
    {
        var failures = TileFolders.UndoLastDrop();
        Refresh();
        if (failures.Count == 0) return;

        MessageBox.Show($"Some items couldn't be put back:\n\n{string.Join("\n", failures)}",
            "Folder Tiles", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void OnRemove(object sender, RoutedEventArgs e) => RemoveRequested?.Invoke(this, EventArgs.Empty);

    // Shows the tile's real folder in Explorer, so the files are never out of reach.
    private void OnOpenFolder(object sender, RoutedEventArgs e)
    {
        try
        {
            Process.Start(new ProcessStartInfo(FolderPath) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException)
        {
            MessageBox.Show($"Couldn't open the folder:\n{ex.Message}", "Folder Tiles",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    private void OnRename(object sender, RoutedEventArgs e) => RenameRequested?.Invoke(this, EventArgs.Empty);

    // Files dragged in (from the desktop, Explorer, …) are moved into the tile's folder.
    private void OnDragOver(object sender, DragEventArgs e)
    {
        var canDrop = e.Data.GetDataPresent(DataFormats.FileDrop)
                      && e.AllowedEffects.HasFlag(DragDropEffects.Move)
                      && Directory.Exists(FolderPath);
        e.Effects = canDrop ? DragDropEffects.Move : DragDropEffects.None;
        SetDropHighlight(canDrop);
        e.Handled = true;
    }

    private void OnDragLeave(object sender, DragEventArgs e) => SetDropHighlight(false);

    private void OnDrop(object sender, DragEventArgs e)
    {
        SetDropHighlight(false);
        e.Handled = true;
        if (e.Data.GetData(DataFormats.FileDrop) is not string[] paths) return;

        // The drag source is blocked until this handler returns, so do the move (which may show progress or
        // error dialogs) afterwards rather than inside the drop.
        Dispatcher.BeginInvoke(() => MoveDropped(paths));
    }

    private void MoveDropped(IReadOnlyList<string> paths)
    {
        var failures = TileFolders.Drop(FolderPath, paths);
        Refresh();
        if (failures.Count == 0) return;

        MessageBox.Show($"Some items couldn't be moved into \"{TitleText.Text}\":\n\n{string.Join("\n", failures)}",
            "Folder Tiles", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    private void SetDropHighlight(bool on)
    {
        isDropTarget = on;
        UpdateChrome();
        ApplyTileScale();
    }

    // The small tile swells under the pointer or under files being dragged over it, and dips while pressed.
    private void ApplyTileScale() =>
        Motion.ScaleTo(TileHost, isDropTarget ? DropScale : isHover ? HoverScale : 1, easing: Motion.Spring);

    // Right-click on an item shows Explorer's own menu for it (Open with, Send to, Properties, …).
    private void OnItemRightClick(object sender, MouseButtonEventArgs e)
    {
        if (((FrameworkElement)sender).DataContext is not FolderItem item || !GlobalInput.TryGetCursor(out var cursor)) return;
        e.Handled = true;

        // The shell menu is a separate window, so the panel must neither close under it nor treat a click on one of
        // its entries as a click outside.
        isShellMenuOpen = true;
        ExpandedPopup.StaysOpen = true;

        // The menu takes the mouse, which drops the hover highlight; keep the item lit while its menu is open.
        var row = (Border)sender;
        row.Background = MenuTargetBackground;
        try
        {
            ShellContextMenu.Show(item.FullPath, cursor);
        }
        catch (Exception ex)
        {
            // The menu and its commands run third-party shell extensions, which can fail in any way; a broken
            // extension must not take the whole desktop layer down with it.
            Trace.TraceError($"Folder Tiles: shell menu for '{item.FullPath}' failed: {ex}");
            MessageBox.Show($"That command didn't work for \"{item.Name}\":\n{ex.Message}", "Folder Tiles",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
        finally
        {
            row.ClearValue(Border.BackgroundProperty);
            ExpandedPopup.StaysOpen = false;
            isShellMenuOpen = false;
            GlobalInput.Reset();
            Refresh(); // the command may have renamed, moved or deleted the item
        }
    }

    private void OnUnloaded(object sender, RoutedEventArgs e)
    {
        refreshTimer.Stop();
        dismissTimer.Stop();
        StopWatching();
    }
}
