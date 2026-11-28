using System.Windows.Media;

namespace FolderTiles;

/// <summary>An installed app (Win32 or Store) shown in the drawer; <paramref name="AppId"/> is its Apps-folder id.</summary>
public sealed record AppEntry(string Name, string AppId, ImageSource? Icon);
