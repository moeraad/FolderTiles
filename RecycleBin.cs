using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Security;
using Microsoft.VisualBasic.FileIO;

namespace FolderTiles;

/// <summary>
/// The Windows Recycle Bin: sending files to it, opening it, emptying it and asking what's in it. Deleting always goes
/// through the bin (never straight to oblivion), and through the shell's own file API, so confirmations, progress and
/// errors look and behave exactly as in Explorer.
/// </summary>
internal static class RecycleBin
{
    private const uint ConfirmAndProgress = 0; // SHEmptyRecycleBin flags: 0 asks first and shows progress, like Explorer

    /// <summary>Moves each path (file or folder) to the Recycle Bin; returns one message per item that couldn't be.</summary>
    public static IReadOnlyList<string> Send(IEnumerable<string> paths)
    {
        var failures = new List<string>();
        foreach (var path in paths)
        {
            try
            {
                if (Directory.Exists(path))
                {
                    FileSystem.DeleteDirectory(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin,
                        UICancelOption.ThrowException);
                }
                else if (File.Exists(path))
                {
                    FileSystem.DeleteFile(path, UIOption.AllDialogs, RecycleOption.SendToRecycleBin,
                        UICancelOption.ThrowException);
                }
            }
            catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                           or OperationCanceledException or SecurityException)
            {
                failures.Add($"{Path.GetFileName(path)}: {ex.Message}");
            }
        }

        return failures;
    }

    /// <summary>Opens the Recycle Bin in Explorer.</summary>
    public static void Open() =>
        Process.Start(new ProcessStartInfo("explorer.exe", "shell:RecycleBinFolder") { UseShellExecute = true });

    /// <summary>Empties the bin after Windows' own confirmation. <paramref name="owner"/> is the window the prompt belongs to.</summary>
    public static void Empty(IntPtr owner) => SHEmptyRecycleBin(owner, null, ConfirmAndProgress);

    /// <summary>A short description of what's in the bin, such as "Recycle Bin · 12 items · 3.4 MB".</summary>
    public static string Describe()
    {
        var info = new QueryInfo { Size = Marshal.SizeOf<QueryInfo>() };
        if (SHQueryRecycleBin(null, ref info) != 0) return "Recycle Bin";
        if (info.ItemCount == 0) return "Recycle Bin · empty";

        return $"Recycle Bin · {info.ItemCount} {(info.ItemCount == 1 ? "item" : "items")} · {FormatSize(info.TotalBytes)}";
    }

    private static string FormatSize(long bytes)
    {
        string[] units = ["bytes", "KB", "MB", "GB", "TB"];
        var size = (double)bytes;
        var unit = 0;
        while (size >= 1024 && unit < units.Length - 1)
        {
            size /= 1024;
            unit++;
        }
        return unit == 0 ? $"{bytes} bytes" : $"{size:0.#} {units[unit]}";
    }

    // SHQUERYRBINFO with the normal 8-byte alignment (24 bytes); the call rejects any other size.
    [StructLayout(LayoutKind.Sequential)]
    private struct QueryInfo
    {
        public int Size;
        public long TotalBytes;
        public long ItemCount;
    }

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHQueryRecycleBin(string? rootPath, ref QueryInfo info);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHEmptyRecycleBin(IntPtr owner, string? rootPath, uint flags);
}
