using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;

namespace FolderTiles;

/// <summary>Tells whether a screen point is bare desktop (not an icon, not another window, not one of our tiles).</summary>
internal static class DesktopHitTest
{
    private const string DesktopListClass = "SysListView32";
    private const uint GetAncestorRoot = 2;
    private const int ClassNameCapacity = 64;

    private const uint ListViewHitTest = 0x1012; // LVM_HITTEST
    private const uint SendTimeoutMs = 200;
    private const uint SmtoAbortIfHung = 0x2;
    private const int HitTestInfoBytes = 24; // LVHITTESTINFO on x64: POINT, flags, item, subitem, group
    private const uint ProcessAccess = 0x0008 | 0x0010 | 0x0020; // VM_OPERATION | VM_READ | VM_WRITE
    private const uint MemCommitReserve = 0x3000;
    private const uint MemRelease = 0x8000;
    private const uint PageReadWrite = 0x04;

    public static bool IsEmptyDesktopSpace(Point screen)
    {
        // Our host is see-through where nothing is drawn, so the window found here is whatever sits underneath.
        var window = WindowFromPoint(new NativePoint { X = (int)screen.X, Y = (int)screen.Y });
        if (window == IntPtr.Zero) return false;
        if (ClassOf(GetAncestor(window, GetAncestorRoot)) is not ("Progman" or "WorkerW")) return false;

        // With the desktop icons hidden there is no icon list to ask: anything of the desktop's is bare space.
        if (!DesktopIcons.AreVisible) return true;
        if (ClassOf(window) != DesktopListClass) return false;

        var item = ItemAt(window, screen);
        Trace.WriteLine($"Desktop press: icon index {item}");
        return item == NoItem;
    }

    private const int NoItem = -1;
    private const int CannotTell = -2;

    // The desktop's icons belong to Explorer, so ask its list view (LVM_HITTEST) which icon, if any, is under the
    // point. The query struct has to live in Explorer's memory. If anything fails, treat the press as being on an
    // icon, so a failure never turns an icon drag into a selection rectangle.
    private static int ItemAt(IntPtr list, Point screen)
    {
        var point = new NativePoint { X = (int)screen.X, Y = (int)screen.Y };
        if (!ScreenToClient(list, ref point)) return CannotTell;

        GetWindowThreadProcessId(list, out var processId);
        var process = OpenProcess(ProcessAccess, false, processId);
        if (process == IntPtr.Zero) return CannotTell;

        var remote = IntPtr.Zero;
        try
        {
            remote = VirtualAllocEx(process, IntPtr.Zero, HitTestInfoBytes, MemCommitReserve, PageReadWrite);
            if (remote == IntPtr.Zero) return CannotTell;

            var info = new byte[HitTestInfoBytes];
            BitConverter.GetBytes(point.X).CopyTo(info, 0);
            BitConverter.GetBytes(point.Y).CopyTo(info, 4);
            if (!WriteProcessMemory(process, remote, info, info.Length, out _)) return CannotTell;

            if (SendMessageTimeout(list, ListViewHitTest, IntPtr.Zero, remote, SmtoAbortIfHung, SendTimeoutMs, out var result)
                == IntPtr.Zero)
            {
                return CannotTell;
            }
            return (int)result;
        }
        finally
        {
            if (remote != IntPtr.Zero) VirtualFreeEx(process, remote, 0, MemRelease);
            CloseHandle(process);
        }
    }

    private static string ClassOf(IntPtr window)
    {
        var name = new StringBuilder(ClassNameCapacity);
        return GetClassName(window, name, name.Capacity) > 0 ? name.ToString() : string.Empty;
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
    private static extern IntPtr GetAncestor(IntPtr window, uint flags);

    [DllImport("user32.dll")]
    private static extern bool ScreenToClient(IntPtr window, ref NativePoint point);

    [DllImport("user32.dll")]
    private static extern uint GetWindowThreadProcessId(IntPtr window, out uint processId);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetClassName(IntPtr window, StringBuilder name, int maxCount);

    [DllImport("user32.dll")]
    private static extern IntPtr SendMessageTimeout(
        IntPtr window, uint message, IntPtr wParam, IntPtr lParam, uint flags, uint timeout, out IntPtr result);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr OpenProcess(uint access, bool inheritHandle, uint processId);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr VirtualAllocEx(IntPtr process, IntPtr address, nuint size, uint type, uint protect);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool VirtualFreeEx(IntPtr process, IntPtr address, nuint size, uint type);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool WriteProcessMemory(
        IntPtr process, IntPtr address, byte[] buffer, int size, out IntPtr written);
}
