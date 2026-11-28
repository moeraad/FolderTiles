using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;

namespace FolderTiles;

/// <summary>
/// Shows Explorer's own right-click menu for a file or folder (Open with, Send to, Properties, third-party
/// entries and all) and runs whichever command the user picks. Must be called on the UI (STA) thread.
/// </summary>
internal static class ShellContextMenu
{
    private const uint FirstCommand = 1;
    private const uint LastCommand = 0x7FFF;
    private const uint ContextMenuFlags = 0x0004; // CMF_EXPLORE: the menu Explorer shows for an item
    private const uint TrackReturnCommand = 0x0100; // TPM_RETURNCMD
    private const uint TrackRightButton = 0x0002; // TPM_RIGHTBUTTON
    private const uint InvokeUnicode = 0x00004000; // CMIC_MASK_UNICODE
    private const uint InvokePoint = 0x20000000; // CMIC_MASK_PTINVOKE
    private const int ShowNormal = 1;
    private const uint GetVerbUnicode = 0x0004; // GCS_VERBW
    private const int VerbBufferChars = 256;
    private const int MaxPathChars = 260;
    private const int TextBufferChars = 256;
    private const uint MiimId = 0x0002;
    private const uint MiimSubMenu = 0x0004;
    private const uint MiimString = 0x0040;
    private const string OpenLocationVerb = "opencontaining"; // the shell's name for "Open file location"

    private const int WmNull = 0x0000;
    private const int WmDrawItem = 0x002B;
    private const int WmMeasureItem = 0x002C;
    private const int WmInitMenuPopup = 0x0117;
    private const int WmMenuChar = 0x0120;
    private const int WsPopup = unchecked((int)0x80000000);

    /// <summary>Shows the menu at <paramref name="screen"/> (physical pixels) and runs the chosen command.</summary>
    /// <returns>False if the shell has no menu for the path.</returns>
    /// <exception cref="COMException">The shell failed to build or run the menu.</exception>
    public static bool Show(string path, Point screen)
    {
        var handler = ShellInterop.GetContextMenuHandler(path);
        if (handler is not IContextMenu menu) return false;

        using var owner = new MenuOwner(handler);
        var popup = CreatePopupMenu();
        try
        {
            var queried = menu.QueryContextMenu(popup, 0, FirstCommand, LastCommand, ContextMenuFlags);
            Marshal.ThrowExceptionForHR(queried);

            // Command names can only be read reliably now: once the menu has been shown the shell no longer answers.
            var verbs = Enumerable.Range(0, queried & 0xFFFF).Select(i => VerbOf(menu, (uint)i)).ToList();
            var openLocation = verbs.FindIndex(v => v.StartsWith(OpenLocationVerb, StringComparison.OrdinalIgnoreCase));

            // The menu only closes on an outside click if its owner is the foreground window.
            SetForegroundWindow(owner.Handle);
            var picked = TrackPopupMenuEx(
                popup, TrackReturnCommand | TrackRightButton, (int)screen.X, (int)screen.Y, owner.Handle, IntPtr.Zero);
            PostMessage(owner.Handle, WmNull, IntPtr.Zero, IntPtr.Zero);

            if (picked < FirstCommand) return true; // dismissed without choosing

            var offset = picked - FirstCommand;
            var verb = offset < verbs.Count ? verbs[(int)offset] : string.Empty;
            var text = TextOfCommand(popup, picked);
            Trace.TraceInformation($"Folder Tiles: menu for '{path}': picked id {picked}, text '{text}', verb '{verb}'");
            if (offset == openLocation) // -1 (none) never matches
                OpenFileLocation(path); // the shell's own handler needs Explorer's window to work, so do it directly
            else
                InvokeOnFreshHandler(path, offset, text, screen);
            return true;
        }
        finally
        {
            DestroyMenu(popup);
            Marshal.ReleaseComObject(handler);
        }
    }

    /// <summary>The command's language-independent name (such as "properties"), or empty if it has none.</summary>
    private static string VerbOf(IContextMenu menu, uint commandOffset)
    {
        var buffer = Marshal.AllocHGlobal(VerbBufferChars * sizeof(char));
        try
        {
            var result = menu.GetCommandString((UIntPtr)commandOffset, GetVerbUnicode, IntPtr.Zero, buffer, VerbBufferChars);
            return result == 0 ? Marshal.PtrToStringUni(buffer) ?? string.Empty : string.Empty;
        }
        finally
        {
            Marshal.FreeHGlobal(buffer);
        }
    }

    /// <summary>
    /// Shows the item in an Explorer window with it selected. For a shortcut that means its target, which is what
    /// "Open file location" does; a shortcut with no file target (such as a Store app) shows the shortcut itself.
    /// </summary>
    private static void OpenFileLocation(string path)
    {
        var target = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase) ? ShortcutTarget(path) : null;
        var toSelect = target is not null && (File.Exists(target) || Directory.Exists(target)) ? target : path;
        Process.Start(new ProcessStartInfo("explorer.exe", $"/select,\"{toSelect}\"") { UseShellExecute = false });
    }

    private static string? ShortcutTarget(string shortcutPath)
    {
        var link = (IShellLink)new ShellLink();
        try
        {
            ((System.Runtime.InteropServices.ComTypes.IPersistFile)link).Load(shortcutPath, 0);
            var target = new StringBuilder(MaxPathChars);
            link.GetPath(target, target.Capacity, IntPtr.Zero, 0);
            return target.Length > 0 ? target.ToString() : null;
        }
        catch (COMException)
        {
            return null; // unreadable shortcut: fall back to showing the shortcut file itself
        }
        finally
        {
            Marshal.ReleaseComObject(link);
        }
    }

    /// <summary>
    /// Runs the command the user picked on a brand-new handler. The handler that showed the menu has been through
    /// submenu messages and its command numbering can drift from what was on screen (a click on Properties ran the
    /// wrong command), and asking for commands by name crashes some handlers outright. A fresh handler numbers its
    /// commands the way a plain query does, so the picked number is checked against the picked item's text first: if
    /// the two don't agree, nothing is run.
    /// </summary>
    /// <exception cref="InvalidOperationException">The fresh menu doesn't match what the user picked.</exception>
    private static void InvokeOnFreshHandler(string path, uint offset, string? pickedText, Point screen)
    {
        var handler = ShellInterop.GetContextMenuHandler(path);
        if (handler is not IContextMenu menu) throw new InvalidOperationException("The shell has no menu for this item.");

        var scratch = CreatePopupMenu();
        try
        {
            var queried = menu.QueryContextMenu(scratch, 0, FirstCommand, LastCommand, ContextMenuFlags);
            Marshal.ThrowExceptionForHR(queried);

            var freshText = TextOfCommand(scratch, offset + FirstCommand);
            if (offset >= (queried & 0xFFFF) || freshText != pickedText)
            {
                throw new InvalidOperationException(
                    $"The menu changed before the command could run (expected '{pickedText}', found '{freshText}'). Nothing was run; please try again.");
            }

            Invoke(menu, offset, screen);
        }
        finally
        {
            DestroyMenu(scratch);
            Marshal.ReleaseComObject(handler);
        }
    }

    private static void Invoke(IContextMenu menu, uint commandOffset, Point screen)
    {
        var verb = (IntPtr)commandOffset; // MAKEINTRESOURCE: the command offset passed as a pointer-sized value
        var info = new InvokeInfo
        {
            Size = (uint)Marshal.SizeOf<InvokeInfo>(),
            Mask = InvokeUnicode | InvokePoint,
            Verb = verb,
            VerbW = verb,
            Show = ShowNormal,
            Invoke = new NativePoint { X = (int)screen.X, Y = (int)screen.Y },
        };
        Marshal.ThrowExceptionForHR(menu.InvokeCommand(ref info));
    }

    /// <summary>The label of the menu entry with this command id, searching submenus too; null if there is none.</summary>
    private static string? TextOfCommand(IntPtr menu, uint commandId)
    {
        var count = GetMenuItemCount(menu);
        for (var position = 0; position < count; position++)
        {
            var buffer = Marshal.AllocHGlobal(TextBufferChars * sizeof(char));
            try
            {
                var info = new MenuItemInfo
                {
                    Size = (uint)Marshal.SizeOf<MenuItemInfo>(),
                    Mask = MiimId | MiimSubMenu | MiimString,
                    TypeData = buffer,
                    Cch = TextBufferChars,
                };
                if (!GetMenuItemInfo(menu, (uint)position, true, ref info)) continue;

                if (info.SubMenu != IntPtr.Zero)
                {
                    if (TextOfCommand(info.SubMenu, commandId) is { } nested) return nested;
                }
                else if (info.Id == commandId)
                {
                    return Marshal.PtrToStringUni(buffer) ?? string.Empty;
                }
            }
            finally
            {
                Marshal.FreeHGlobal(buffer);
            }
        }
        return null;
    }

    /// <summary>
    /// Hidden window that owns the menu. Submenus such as "Send to" and "Open with" fill themselves in and draw their
    /// icons through messages sent to the owner, which have to be passed on to the shell handler.
    /// </summary>
    private sealed class MenuOwner : IDisposable
    {
        private readonly HwndSource window;
        private readonly IContextMenu2? menu2;
        private readonly IContextMenu3? menu3;

        public MenuOwner(object handler)
        {
            menu2 = handler as IContextMenu2;
            menu3 = handler as IContextMenu3;

            window = new HwndSource(new HwndSourceParameters("FolderTilesShellMenuOwner") { WindowStyle = WsPopup });
            window.AddHook(OnMessage);
        }

        public IntPtr Handle => window.Handle;

        public void Dispose()
        {
            window.RemoveHook(OnMessage);
            window.Dispose();
        }

        private IntPtr OnMessage(IntPtr hwnd, int message, IntPtr wParam, IntPtr lParam, ref bool handled)
        {
            if (message is not (WmInitMenuPopup or WmDrawItem or WmMeasureItem or WmMenuChar)) return IntPtr.Zero;

            if (menu3 is not null)
            {
                if (menu3.HandleMenuMsg2((uint)message, wParam, lParam, out var result) != 0) return IntPtr.Zero;
                handled = true;
                return result;
            }

            if (menu2 is not null && message != WmMenuChar
                && menu2.HandleMenuMsg((uint)message, wParam, lParam) == 0)
            {
                handled = true;
                return message == WmInitMenuPopup ? IntPtr.Zero : (IntPtr)1; // drawing messages answer TRUE
            }

            return IntPtr.Zero;
        }
    }

    // MENUITEMINFOW
    [StructLayout(LayoutKind.Sequential)]
    private struct MenuItemInfo
    {
        public uint Size;
        public uint Mask;
        public uint Type;
        public uint State;
        public uint Id;
        public IntPtr SubMenu;
        public IntPtr BitmapChecked;
        public IntPtr BitmapUnchecked;
        public IntPtr ItemData;
        public IntPtr TypeData;
        public uint Cch;
        public IntPtr BitmapItem;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint
    {
        public int X;
        public int Y;
    }

    // CMINVOKECOMMANDINFOEX
    [StructLayout(LayoutKind.Sequential)]
    private struct InvokeInfo
    {
        public uint Size;
        public uint Mask;
        public IntPtr Owner;
        public IntPtr Verb;
        public IntPtr Parameters;
        public IntPtr Directory;
        public int Show;
        public uint HotKey;
        public IntPtr Icon;
        public IntPtr Title;
        public IntPtr VerbW;
        public IntPtr ParametersW;
        public IntPtr DirectoryW;
        public IntPtr TitleW;
        public NativePoint Invoke;
    }

    [ComImport, Guid("000214e4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu
    {
        [PreserveSig] int QueryContextMenu(IntPtr menu, uint index, uint firstCommand, uint lastCommand, uint flags);
        [PreserveSig] int InvokeCommand(ref InvokeInfo info);
        [PreserveSig] int GetCommandString(
            UIntPtr command, uint type, IntPtr reserved, IntPtr name, uint maxChars);
    }

    [ComImport, Guid("00021401-0000-0000-c000-000000000046")]
    private class ShellLink;

    // Only GetPath is needed; it is the first method of IShellLinkW, so the rest of the vtable can stay undeclared.
    [ComImport, Guid("000214f9-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellLink
    {
        void GetPath(
            [Out, MarshalAs(UnmanagedType.LPWStr)] StringBuilder file, int maxChars, IntPtr findData, uint flags);
    }

    // A COM interface that derives from another lists only its own methods; the base methods come first in the
    // vtable automatically.
    [ComImport, Guid("000214f4-0000-0000-c000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu2 : IContextMenu
    {
        [PreserveSig] int HandleMenuMsg(uint message, IntPtr wParam, IntPtr lParam);
    }

    [ComImport, Guid("bcfce0a0-ec17-11d0-8d10-00a0c90f2719"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IContextMenu3 : IContextMenu2
    {
        [PreserveSig] int HandleMenuMsg2(uint message, IntPtr wParam, IntPtr lParam, out IntPtr result);
    }

    [DllImport("user32.dll")]
    private static extern int GetMenuItemCount(IntPtr menu);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetMenuItemInfo(
        IntPtr menu, uint item, [MarshalAs(UnmanagedType.Bool)] bool byPosition, ref MenuItemInfo info);

    [DllImport("user32.dll")]
    private static extern IntPtr CreatePopupMenu();

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyMenu(IntPtr menu);

    [DllImport("user32.dll")]
    private static extern uint TrackPopupMenuEx(IntPtr menu, uint flags, int x, int y, IntPtr owner, IntPtr parameters);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool SetForegroundWindow(IntPtr window);

    [DllImport("user32.dll")]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessage(IntPtr window, int message, IntPtr wParam, IntPtr lParam);
}
