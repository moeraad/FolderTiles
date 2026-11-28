using System.Runtime.InteropServices;
using System.Windows;

namespace FolderTiles;

/// <summary>
/// Keyboard and mouse state regardless of which window has focus. The desktop host never takes focus, so WPF's own
/// events can't see Esc or a click that lands in another window; polling this can.
/// </summary>
internal static class GlobalInput
{
    private const int LeftButton = 0x01;
    private const int RightButton = 0x02;
    private const int MiddleButton = 0x04;
    private const int Escape = 0x1B;
    private const int Control = 0x11;
    private const int Alt = 0x12; // VK_MENU
    private const int DownBit = 0x8000;
    private const int PressedSinceLastCallBit = 0x0001;

    /// <summary>True if Esc is down now or was pressed since the last check, so a quick tap between polls still counts.</summary>
    public static bool EscapeWasPressed => WasPressed(Escape);

    /// <summary>True if any mouse button is down now or was pressed since the last check.</summary>
    public static bool MouseWasPressed => WasPressed(LeftButton) | WasPressed(RightButton) | WasPressed(MiddleButton);

    /// <summary>Whether the left mouse button is held right now.</summary>
    public static bool IsLeftButtonDown => (GetAsyncKeyState(LeftButton) & DownBit) != 0;

    /// <summary>Whether Ctrl is held right now.</summary>
    public static bool IsControlDown => (GetAsyncKeyState(Control) & DownBit) != 0;

    /// <summary>Whether Alt is held right now.</summary>
    public static bool IsAltDown => (GetAsyncKeyState(Alt) & DownBit) != 0;

    /// <summary>Discards presses made so far, so only presses after this call are reported.</summary>
    public static void Reset() => _ = EscapeWasPressed | MouseWasPressed;

    /// <summary>The cursor in physical screen pixels, the same space as <c>Visual.PointToScreen</c>.</summary>
    public static bool TryGetCursor(out Point cursor)
    {
        var found = GetCursorPos(out var native);
        cursor = new Point(native.X, native.Y);
        return found;
    }

    private static bool WasPressed(int virtualKey) =>
        (GetAsyncKeyState(virtualKey) & (DownBit | PressedSinceLastCallBit)) != 0;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    [DllImport("user32.dll")]
    private static extern short GetAsyncKeyState(int virtualKey);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetCursorPos(out NativePoint point);
}
