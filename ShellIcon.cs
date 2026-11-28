using System.Collections.Concurrent;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FolderTiles;

/// <summary>
/// Explorer icon for a file or folder, cached. Uses the shell's high-resolution icon when available
/// and falls back to the classic 32px SHGetFileInfo icon. Call from an STA thread.
/// </summary>
internal static class ShellIcon
{
    private const int PreferredSize = 64;
    private const uint ShgfiIcon = 0x100;
    private const uint ShgfiLargeIcon = 0x0;
    private const uint ShgfiUseFileAttributes = 0x10;
    private const uint FileAttributeNormal = 0x80;
    private const uint FileAttributeDirectory = 0x10;

    // These extensions carry a per-file icon, so they can't be cached by extension.
    private static readonly HashSet<string> UniqueIconExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".exe", ".lnk", ".ico", ".url", ".scr", ".msi" };

    private static readonly ConcurrentDictionary<string, ImageSource?> Cache = new();

    public static ImageSource? Get(string path, bool isDirectory)
    {
        var key = CacheKey(path, isDirectory);
        return Cache.GetOrAdd(key, _ => Load(path, isDirectory));
    }

    private static string CacheKey(string path, bool isDirectory)
    {
        if (isDirectory) return "<dir>";
        var ext = Path.GetExtension(path);
        return UniqueIconExtensions.Contains(ext) ? path : "ext:" + ext.ToLowerInvariant();
    }

    private static ImageSource? Load(string path, bool isDirectory) =>
        ShellInterop.GetIcon(path, PreferredSize) ?? LoadClassicIcon(path, isDirectory);

    private static ImageSource? LoadClassicIcon(string path, bool isDirectory)
    {
        var unique = !isDirectory && UniqueIconExtensions.Contains(Path.GetExtension(path));
        var flags = ShgfiIcon | ShgfiLargeIcon;
        if (!unique) flags |= ShgfiUseFileAttributes;

        var attributes = isDirectory ? FileAttributeDirectory : FileAttributeNormal;
        var info = new ShFileInfo();
        if (SHGetFileInfo(path, attributes, ref info, (uint)Marshal.SizeOf<ShFileInfo>(), flags) == IntPtr.Zero
            || info.hIcon == IntPtr.Zero)
        {
            return null;
        }

        try
        {
            var source = Imaging.CreateBitmapSourceFromHIcon(
                info.hIcon, Int32Rect.Empty, BitmapSizeOptions.FromEmptyOptions());
            source.Freeze();
            return source;
        }
        finally
        {
            DestroyIcon(info.hIcon);
        }
    }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct ShFileInfo
    {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)] public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)] public string szTypeName;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath, uint dwFileAttributes, ref ShFileInfo psfi, uint cbFileInfo, uint uFlags);

    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr hIcon);
}
