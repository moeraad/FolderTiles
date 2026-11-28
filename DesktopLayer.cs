using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Threading;

namespace FolderTiles;

/// <summary>
/// Pins a window to the desktop layer: it sits at the very bottom of the normal window stack, so it is
/// drawn over the wallpaper and icons but under every other window, and it never takes focus or shows
/// up in the taskbar or Alt+Tab.
/// </summary>
internal static class DesktopLayer
{
    private const int GwlExStyle = -20;
    private const long WsExToolWindow = 0x00000080L;
    private const long WsExAppWindow = 0x00040000L;
    private const long WsExNoActivate = 0x08000000L;
    private const long WsExTopmost = 0x00000008L;
    private const uint GwHwndPrev = 3;
    private const uint SwpNoSize = 0x0001;
    private const uint SwpNoMove = 0x0002;
    private const uint SwpNoActivate = 0x0010;
    private const uint SwpFrameChanged = 0x0020;
    private const uint SwpShowWindow = 0x0040;
    private static readonly IntPtr HwndBottom = new(1);
    private static readonly IntPtr HwndNoTopmost = new(-2);

    private static readonly TimeSpan RestackInterval = TimeSpan.FromMilliseconds(200);
    private static readonly List<IntPtr> stack = [];
    private static DispatcherTimer? restackTimer;

    /// <summary>Applies the desktop-layer styles and places <paramref name="window"/> at <paramref name="screenBounds"/> (pixels).</summary>
    public static bool TryAttach(IntPtr window, Int32Rect screenBounds)
    {
        AttachStyles(window);
        if (FindWindow("Progman", null) == IntPtr.Zero) return false;

        var placed = SetWindowPos(window, HwndBottom, screenBounds.X, screenBounds.Y, screenBounds.Width, screenBounds.Height,
            SwpNoActivate | SwpFrameChanged | SwpShowWindow);
        Restack();
        return placed;
    }

    /// <summary>Makes <paramref name="window"/> a tool window that is never activated, so it stays out of the taskbar and Alt+Tab.</summary>
    public static void AttachStyles(IntPtr window)
    {
        var exStyle = GetWindowLongPtr(window, GwlExStyle).ToInt64();
        SetWindowLongPtr(window, GwlExStyle, new IntPtr((exStyle & ~WsExAppWindow) | WsExToolWindow | WsExNoActivate));
    }

    /// <summary>
    /// Adds <paramref name="window"/> to the desktop layer, above everything registered before it. The layer sits
    /// directly above Explorer's desktop window, so it is drawn over the wallpaper and icons but under every app.
    /// </summary>
    public static void Register(IntPtr window)
    {
        if (!stack.Contains(window)) stack.Add(window);

        // HWND_BOTTOM alone would land beneath the desktop window, and "Show desktop" (Win+D) raises the desktop
        // window over everything, so the order is re-applied periodically; it is a no-op when already right.
        if (restackTimer is null)
        {
            restackTimer = new DispatcherTimer(RestackInterval, DispatcherPriority.Background, (_, _) => Restack(),
                Application.Current.Dispatcher);
        }

        Restack();
    }

    public static void Unregister(IntPtr window) => stack.Remove(window);

    /// <summary>
    /// Puts a small floating window (launcher button, bell) on the desktop layer above everything added so far, and
    /// takes it off again when it closes. Call from <see cref="Window.OnSourceInitialized"/>.
    /// </summary>
    public static void Join(Window window)
    {
        var handle = new WindowInteropHelper(window).Handle;
        AttachStyles(handle);
        Register(handle);
        window.Closed += (_, _) => Unregister(handle);
    }

    private static void Restack()
    {
        var anchor = FindWindow("Progman", null);
        if (anchor == IntPtr.Zero) return;

        foreach (var window in stack)
        {
            PlaceDirectlyAbove(window, anchor);
            anchor = window;
        }
    }

    private static void PlaceDirectlyAbove(IntPtr window, IntPtr anchor)
    {
        var above = GetWindow(anchor, GwHwndPrev);
        if (above == window) return;

        // Never insert after a topmost window, or ours would become topmost too.
        while (above != IntPtr.Zero && IsTopmost(above)) above = GetWindow(above, GwHwndPrev);

        SetWindowPos(window, above == IntPtr.Zero ? HwndNoTopmost : above, 0, 0, 0, 0,
            SwpNoActivate | SwpNoMove | SwpNoSize);
    }

    private static bool IsTopmost(IntPtr window) => (GetWindowLongPtr(window, GwlExStyle).ToInt64() & WsExTopmost) != 0;

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll")]
    private static extern IntPtr GetWindow(IntPtr window, uint command);

    [DllImport("user32.dll", EntryPoint = "GetWindowLongPtrW")]
    private static extern IntPtr GetWindowLongPtr(IntPtr window, int index);

    [DllImport("user32.dll", EntryPoint = "SetWindowLongPtrW")]
    private static extern IntPtr SetWindowLongPtr(IntPtr window, int index, IntPtr value);

    [DllImport("user32.dll", SetLastError = true)]
    private static extern bool SetWindowPos(
        IntPtr window, IntPtr insertAfter, int x, int y, int width, int height, uint flags);
}
