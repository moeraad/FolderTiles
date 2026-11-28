using System.Runtime.InteropServices;

namespace FolderTiles;

/// <summary>
/// Shows or hides the icons Explorer draws on the desktop, the same switch as View > Show desktop icons in the
/// desktop's right-click menu. It is Explorer's own setting, so it is remembered across restarts and other programs'
/// toggles stay in step with it.
/// </summary>
internal static class DesktopIcons
{
    private const uint WmCommand = 0x0111;
    private const int ShowDesktopIconsCommand = 0x7402; // the menu item's command id inside Explorer's desktop view

    /// <summary>Whether the desktop's icons are currently shown.</summary>
    public static bool AreVisible
    {
        get
        {
            var list = FindDesktopList();
            return list != IntPtr.Zero && IsWindowVisible(list);
        }
    }

    /// <summary>Flips between showing and hiding the icons. Returns false if Explorer's desktop couldn't be found.</summary>
    public static bool Toggle()
    {
        var view = FindDesktopView();
        return view != IntPtr.Zero && PostMessage(view, WmCommand, new IntPtr(ShowDesktopIconsCommand), IntPtr.Zero);
    }

    // The desktop view sits under Progman, or under one of the WorkerW windows when a wallpaper slideshow is running.
    private static IntPtr FindDesktopView()
    {
        var progman = FindWindow("Progman", null);
        var view = progman == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(progman, IntPtr.Zero, "SHELLDLL_DefView", null);
        if (view != IntPtr.Zero) return view;

        var worker = IntPtr.Zero;
        while ((worker = FindWindowEx(IntPtr.Zero, worker, "WorkerW", null)) != IntPtr.Zero)
        {
            view = FindWindowEx(worker, IntPtr.Zero, "SHELLDLL_DefView", null);
            if (view != IntPtr.Zero) return view;
        }
        return IntPtr.Zero;
    }

    private static IntPtr FindDesktopList()
    {
        var view = FindDesktopView();
        return view == IntPtr.Zero ? IntPtr.Zero : FindWindowEx(view, IntPtr.Zero, "SysListView32", null);
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindow(string className, string? windowName);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string className, string? windowName);

    [DllImport("user32.dll")]
    private static extern bool IsWindowVisible(IntPtr window);

    [DllImport("user32.dll")]
    private static extern bool PostMessage(IntPtr window, uint message, IntPtr wParam, IntPtr lParam);
}
