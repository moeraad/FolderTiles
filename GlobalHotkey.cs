using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Windows.Interop;

namespace FolderTiles;

/// <summary>
/// A hotkey that works whichever program has focus. It listens on a hidden message-only window, so it needs no
/// visible window of its own. If another program already owns the key combination, registering fails and the
/// failure is only logged: the app works without the hotkey.
/// </summary>
internal sealed class GlobalHotkey : IDisposable
{
    public const uint Alt = 0x0001;
    public const uint Control = 0x0002;
    public const uint Shift = 0x0004;
    public const uint Win = 0x0008;

    private const uint NoRepeat = 0x4000; // holding the keys down must not fire again and again
    private const int WmHotkey = 0x0312;
    private const int HotkeyId = 0x4654;
    private static readonly IntPtr MessageOnlyParent = new(-3); // HWND_MESSAGE

    private readonly HwndSource window;

    /// <param name="modifiers">Any of <see cref="Alt"/>, <see cref="Control"/>, <see cref="Shift"/>, <see cref="Win"/>.</param>
    /// <param name="virtualKey">The key's virtual-key code (for a letter, its upper-case character).</param>
    public GlobalHotkey(uint modifiers, uint virtualKey)
    {
        window = new HwndSource(new HwndSourceParameters("FolderTilesHotkey") { ParentWindow = MessageOnlyParent });
        window.AddHook(OnMessage);

        IsRegistered = RegisterHotKey(window.Handle, HotkeyId, modifiers | NoRepeat, virtualKey);
        if (!IsRegistered)
        {
            Trace.TraceWarning($"Folder Tiles: couldn't register the drawer hotkey (error {Marshal.GetLastWin32Error()}); " +
                               "another program probably uses it.");
        }
    }

    /// <summary>False when the key combination was already taken, in which case <see cref="Pressed"/> never fires.</summary>
    public bool IsRegistered { get; }

    /// <summary>Raised on the UI thread each time the key combination is pressed.</summary>
    public event EventHandler? Pressed;

    private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (message == WmHotkey && wParam.ToInt32() == HotkeyId)
        {
            handled = true;
            Pressed?.Invoke(this, EventArgs.Empty);
        }
        return IntPtr.Zero;
    }

    public void Dispose()
    {
        if (IsRegistered) UnregisterHotKey(window.Handle, HotkeyId);
        window.Dispose();
    }

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool RegisterHotKey(IntPtr window, int id, uint modifiers, uint virtualKey);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool UnregisterHotKey(IntPtr window, int id);
}
