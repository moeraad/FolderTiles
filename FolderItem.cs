using System.IO;
using System.Windows.Media;

namespace FolderTiles;

/// <summary>One entry (file or subfolder) shown inside a folder tile.</summary>
public sealed record FolderItem(string Name, string FullPath, bool IsDirectory, ImageSource? Icon)
{
    /// <summary>
    /// The name as shown under the icon. Underscores are common in file names and WPF won't break a line at one, so a
    /// zero-width space after each gives the label somewhere to wrap instead of cutting a word in the middle.
    /// </summary>
    public string Label => Name.Replace("_", "_​");

    /// <summary>Lists visible entries of a folder: subfolders first, then files, each sorted by name.</summary>
    public static IReadOnlyList<FolderItem> Load(string folderPath)
    {
        if (string.IsNullOrWhiteSpace(folderPath) || !Directory.Exists(folderPath))
            return Array.Empty<FolderItem>();

        try
        {
            return new DirectoryInfo(folderPath)
                .EnumerateFileSystemInfos()
                .Where(entry => (entry.Attributes & (FileAttributes.Hidden | FileAttributes.System)) == 0)
                .Select(entry =>
                {
                    var isDirectory = (entry.Attributes & FileAttributes.Directory) != 0;
                    var name = isDirectory ? entry.Name : Path.GetFileNameWithoutExtension(entry.Name);
                    return new FolderItem(name, entry.FullName, isDirectory, ShellIcon.Get(entry.FullName, isDirectory));
                })
                .OrderByDescending(item => item.IsDirectory)
                .ThenBy(item => item.Name, StringComparer.CurrentCultureIgnoreCase)
                .ToList();
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Folder vanished or is unreadable: treat as empty rather than crashing the desktop host.
            return Array.Empty<FolderItem>();
        }
    }
}
