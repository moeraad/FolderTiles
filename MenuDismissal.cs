using System.Runtime.InteropServices;
using System.Windows.Controls;
using System.Windows.Threading;

namespace FolderTiles;

/// <summary>
/// Makes a context menu on the desktop layer close the way menus normally do: on Esc, or on a click anywhere outside
/// it. The desktop layer never takes keyboard focus or mouse capture, so WPF can't notice either by itself; while the
/// menu is open this watches the global input instead, the same way the tile panel does.
/// </summary>
internal static class MenuDismissal
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(20);
    private const int ExStyleIndex = -20;
    private const int TopmostStyle = 0x00000008;

    public static void Attach(ContextMenu menu)
    {
        var timer = new DispatcherTimer(PollInterval, DispatcherPriority.Input, (_, _) => Check(menu), menu.Dispatcher);
        timer.Stop();

        menu.Opened += (_, _) =>
        {
            GlobalInput.Reset(); // the click that opened the menu must not count as one that dismisses it
            timer.Start();
        };
        menu.Closed += (_, _) => timer.Stop();
    }

    private static void Check(ContextMenu menu)
    {
        if (!menu.IsOpen) return;

        // Both are read on every poll (no short-circuit), so neither keeps a stale "pressed" flag.
        var escape = GlobalInput.EscapeWasPressed;
        var click = GlobalInput.MouseWasPressed;
        if (escape || (click && !IsOverOwnPopup())) menu.IsOpen = false;
    }

    // The menu and its submenus are popup windows of this process, and popups are the only topmost windows of ours that
    // can be under the cursor while a menu is open: tiles, the launcher and the bell all sit on the desktop layer.
    private static bool IsOverOwnPopup()
    {
        if (!GlobalInput.TryGetCursor(out var cursor)) return false;

        var window = WindowFromPoint(new NativePoint { X = (int)cursor.X, Y = (int)cursor.Y });
        if (window == IntPtr.Zero) return false;

        GetWindowThreadProcessId(window, out var processId);
        return processId == Environment.ProcessId && (GetWindowLong(window, ExStyleIndex) & TopmostStyle) != 0;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern IntPtr WindowFromPoint(NativePoint point);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll")]
    private static extern int GetWindowLong(IntPtr window, int index);
}
