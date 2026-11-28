using System.Windows;
using System.Windows.Input;
using System.Windows.Media;

namespace FolderTiles;

/// <summary>
/// What the three round desktop buttons (launcher, bell, Recycle Bin) have in common: where they sit, and that they can
/// be dragged somewhere else. The position that matters is the round button's, not its window's: each window is bigger
/// than the button by a margin all round, so the button's shadow isn't cut off.
/// </summary>
internal static class FloatingButton
{
    private const double DragThreshold = 4; // device-independent pixels; less than this is still a click

    /// <summary>
    /// Where the button should be: where the user left it, or <paramref name="usualPlace"/>, and in either case wholly
    /// inside the work area (the screen can shrink, or a taskbar move, after a position was saved).
    /// </summary>
    public static Point Place(string key, Point usualPlace, double buttonSize) =>
        Clamp(AppSettings.ButtonPosition(key) ?? usualPlace, buttonSize);

    private static Point Clamp(Point position, double buttonSize)
    {
        var area = SystemParameters.WorkArea;
        return new Point(
            Math.Clamp(position.X, area.Left, Math.Max(area.Left, area.Right - buttonSize)),
            Math.Clamp(position.Y, area.Top, Math.Max(area.Top, area.Bottom - buttonSize)));
    }

    /// <summary>
    /// Lets the button be dragged by pressing it and moving. A press that doesn't move stays an ordinary click, and a
    /// drag is not mistaken for one. The new position snaps to the tile grid (hold Alt to place it freely) and is saved.
    /// </summary>
    /// <param name="window">The button's window; moving it moves the button.</param>
    /// <param name="button">What takes the press: the round button, or the whole content for a button with a label.</param>
    /// <param name="discOffset">Where the round button's top-left corner is inside the window.</param>
    public static void EnableDrag(Window window, FrameworkElement button, string key, double buttonSize, Vector discOffset)
    {
        var isPressed = false;
        var isDragging = false;
        var pressedAt = new Point();     // the pointer, in physical screen pixels
        var buttonAtPress = new Point(); // the button's top-left, in device-independent pixels

        Point ButtonNow() => new(window.Left + discOffset.X, window.Top + discOffset.Y);

        void Save()
        {
            AppSettings.SetButtonPosition(key, ButtonNow());
            isDragging = false;
        }

        button.PreviewMouseLeftButtonDown += (_, _) =>
        {
            if (!GlobalInput.TryGetCursor(out pressedAt)) return;

            isPressed = true;
            isDragging = false;
            buttonAtPress = ButtonNow();
            button.CaptureMouse(); // keeps the drag going wherever the pointer travels
        };

        button.PreviewMouseMove += (_, _) =>
        {
            if (!isPressed || !GlobalInput.TryGetCursor(out var now)) return;

            // Measured from the pointer's place on the screen, which doesn't move when the window does.
            var dpi = VisualTreeHelper.GetDpi(window);
            var moved = new Vector((now.X - pressedAt.X) / dpi.DpiScaleX, (now.Y - pressedAt.Y) / dpi.DpiScaleY);
            if (!isDragging && moved.Length < DragThreshold) return;
            isDragging = true;

            var target = new Point(buttonAtPress.X + moved.X, buttonAtPress.Y + moved.Y);
            if (!TileSnapper.IsDisabled) target = new Point(TileSnapper.ToGrid(target.X), TileSnapper.ToGrid(target.Y));
            target = Clamp(target, buttonSize);
            window.Left = target.X - discOffset.X;
            window.Top = target.Y - discOffset.Y;
        };

        button.PreviewMouseLeftButtonUp += (_, e) =>
        {
            if (!isPressed) return;

            isPressed = false;
            button.ReleaseMouseCapture();
            if (!isDragging) return; // an ordinary click: the button's own handler takes it from here

            e.Handled = true; // a drag must not also press the button
            Save();
        };

        // If the capture is taken away mid-drag, the button stays where it got to.
        button.LostMouseCapture += (_, _) =>
        {
            if (isPressed && isDragging) Save();
            isPressed = false;
        };
    }
}
