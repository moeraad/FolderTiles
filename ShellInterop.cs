using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FolderTiles;

/// <summary>
/// Shell COM access: lists everything in the "Apps" virtual folder (the same source as the Start menu's
/// All apps, so it includes Store/UWP apps) and renders high-resolution icons without the shortcut arrow.
/// Must be called from an STA thread.
/// </summary>
internal static class ShellInterop
{
    private const uint IconOnly = 0x4;
    private const uint BiggerSizeOk = 0x1;
    private const uint SigdnNormalDisplay = 0x00000000;
    private const uint SigdnParentRelativeParsing = 0x80018001;
    private const int SOk = 0;

    private static readonly Guid FolderIdAppsFolder = new("1e87508d-89c2-42f0-8a7e-645a0f50ca58");
    private static readonly Guid BhidEnumItems = new("94f60519-2850-4924-aa5a-d15e84868039");
    private static readonly Guid IidShellItem = new("43826d1e-e718-42ee-bc55-a1e261c37bfe");
    private static readonly Guid IidEnumShellItems = new("70629033-e363-4a28-a567-0db78006e6d7");
    private static readonly Guid BhidShellFolderUiObject = new("3981e225-f559-11d3-8e3a-00c04f6837d5");
    private static readonly Guid IidContextMenu = new("000214e4-0000-0000-c000-000000000046");
    private static readonly Guid BhidPropertyStore = new("0384e1a4-1523-439c-a4c8-ab911052f586");
    private static readonly Guid IidPropertyStore = new("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99");
    private const int PropVariantBytes = 24; // sizeof(PROPVARIANT) on x64

    /// <summary>Lists installed apps (Win32 and Store) with their names, launch ids and icons.</summary>
    /// <exception cref="COMException">The Apps folder could not be opened or enumerated.</exception>
    public static IReadOnlyList<AppEntry> EnumerateApps(int iconSize)
    {
        var folderId = FolderIdAppsFolder;
        var shellItemId = IidShellItem;
        Marshal.ThrowExceptionForHR(SHGetKnownFolderItem(ref folderId, 0, IntPtr.Zero, ref shellItemId, out var folder));

        var bhid = BhidEnumItems;
        var enumId = IidEnumShellItems;
        folder.BindToHandler(IntPtr.Zero, ref bhid, ref enumId, out var enumPtr);
        var items = (IEnumShellItems)Marshal.GetObjectForIUnknown(enumPtr);
        Marshal.Release(enumPtr);

        var apps = new List<AppEntry>();
        while (items.Next(1, out var item, out var fetched) == SOk && fetched == 1)
        {
            try
            {
                item.GetDisplayName(SigdnNormalDisplay, out var name);
                item.GetDisplayName(SigdnParentRelativeParsing, out var appId);
                var (target, arguments) = ReadLaunchTarget(item);
                if (!AppFilter.IsApplication(appId, target, arguments))
                {
                    System.Diagnostics.Trace.WriteLine($"Apps list: left out \"{name}\" ({target ?? appId})");
                    continue;
                }

                apps.Add(new AppEntry(name, appId, RenderIcon(item, iconSize)));
            }
            finally
            {
                Marshal.ReleaseComObject(item);
            }
        }
        return apps;
    }

    /// <summary>Icon for a file or folder path at the requested size, or null if the shell can't produce one.</summary>
    public static ImageSource? GetIcon(string path, int size)
    {
        var shellItemId = IidShellItem;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref shellItemId, out var item) != SOk) return null;

        try
        {
            return RenderIcon(item, size);
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    /// <summary>
    /// The shell's own context-menu handler (an <c>IContextMenu</c> COM object) for a file or folder, or null if the
    /// path can't be resolved. The caller owns the object and should release it.
    /// </summary>
    /// <exception cref="COMException">The shell has no context-menu handler for the item.</exception>
    public static object? GetContextMenuHandler(string path)
    {
        var shellItemId = IidShellItem;
        if (SHCreateItemFromParsingName(path, IntPtr.Zero, ref shellItemId, out var item) != SOk) return null;

        try
        {
            var bhid = BhidShellFolderUiObject;
            var interfaceId = IidContextMenu;
            item.BindToHandler(IntPtr.Zero, ref bhid, ref interfaceId, out var handlerPtr);

            var handler = Marshal.GetObjectForIUnknown(handlerPtr);
            Marshal.Release(handlerPtr);
            return handler;
        }
        finally
        {
            Marshal.ReleaseComObject(item);
        }
    }

    // What a Start-menu entry runs and with which arguments; both null when the shell doesn't say (Store apps).
    private static (string? Target, string? Arguments) ReadLaunchTarget(IShellItem item)
    {
        try
        {
            var bhid = BhidPropertyStore;
            var interfaceId = IidPropertyStore;
            item.BindToHandler(IntPtr.Zero, ref bhid, ref interfaceId, out var storePtr);
            var store = (IPropertyStore)Marshal.GetObjectForIUnknown(storePtr);
            Marshal.Release(storePtr);

            try
            {
                return (ReadString(store, "System.Link.TargetParsingPath"), ReadString(store, "System.Link.Arguments"));
            }
            finally
            {
                Marshal.ReleaseComObject(store);
            }
        }
        catch (COMException)
        {
            return (null, null); // no property store: judge the entry by its id alone
        }
    }

    private static string? ReadString(IPropertyStore store, string propertyName)
    {
        if (PSGetPropertyKeyFromName(propertyName, out var key) != SOk) return null;

        var value = Marshal.AllocCoTaskMem(PropVariantBytes);
        try
        {
            for (var i = 0; i < PropVariantBytes; i++) Marshal.WriteByte(value, i, 0);
            if (store.GetValue(ref key, value) != SOk) return null;

            try
            {
                if (PropVariantToStringAlloc(value, out var text) != SOk) return null;
                var result = Marshal.PtrToStringUni(text);
                Marshal.FreeCoTaskMem(text);
                return string.IsNullOrWhiteSpace(result) ? null : result;
            }
            finally
            {
                PropVariantClear(value);
            }
        }
        finally
        {
            Marshal.FreeCoTaskMem(value);
        }
    }

    private static ImageSource? RenderIcon(IShellItem item, int size)
    {
        if (item is not IShellItemImageFactory factory) return null;
        if (factory.GetImage(new NativeSize(size, size), IconOnly | BiggerSizeOk, out var bitmap) != SOk
            || bitmap == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHBitmap(
                bitmap, IntPtr.Zero, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DeleteObject(bitmap);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private readonly struct NativeSize
    {
        public NativeSize(int width, int height) => (Width, Height) = (width, height);
        public readonly int Width;
        public readonly int Height;
    }

    [ComImport, Guid("43826d1e-e718-42ee-bc55-a1e261c37bfe"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem
    {
        void BindToHandler(IntPtr pbc, ref Guid bhid, ref Guid riid, out IntPtr ppv);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint sigdnName, [MarshalAs(UnmanagedType.LPWStr)] out string name);
        void GetAttributes(uint mask, out uint attributes);
        void Compare(IShellItem other, uint hint, out int order);
    }

    [ComImport, Guid("70629033-e363-4a28-a567-0db78006e6d7"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IEnumShellItems
    {
        [PreserveSig] int Next(uint count, out IShellItem item, out uint fetched);
        void Skip(uint count);
        void Reset();
        void Clone(out IEnumShellItems clone);
    }

    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory
    {
        [PreserveSig] int GetImage(NativeSize size, uint flags, out IntPtr bitmap);
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct PropertyKey
    {
        public Guid FormatId;
        public uint PropertyId;
    }

    [ComImport, Guid("886d8eeb-8cf2-4446-8d02-cdba1dbdcf99"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IPropertyStore
    {
        void GetCount(out uint count);
        void GetAt(uint index, out PropertyKey key);
        [PreserveSig] int GetValue(ref PropertyKey key, IntPtr value);
        void SetValue(ref PropertyKey key, IntPtr value);
        void Commit();
    }

    [DllImport("propsys.dll", CharSet = CharSet.Unicode)]
    private static extern int PSGetPropertyKeyFromName(string name, out PropertyKey key);

    [DllImport("propsys.dll")]
    private static extern int PropVariantToStringAlloc(IntPtr value, out IntPtr text);

    [DllImport("ole32.dll")]
    private static extern int PropVariantClear(IntPtr value);

    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderItem(
        ref Guid folderId, uint flags, IntPtr token, ref Guid riid, out IShellItem item);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        string path, IntPtr bindContext, ref Guid riid, out IShellItem item);

    [DllImport("gdi32.dll")]
    private static extern bool DeleteObject(IntPtr handle);
}
