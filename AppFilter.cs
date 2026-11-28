using System.IO;

namespace FolderTiles;

/// <summary>
/// The shell's Apps folder also lists what installers put in the Start menu besides programs: help files, readmes,
/// web links and folders. This decides which entries are programs.
/// </summary>
internal static class AppFilter
{
    private static readonly HashSet<string> ProgramExtensions =
        new(StringComparer.OrdinalIgnoreCase) { ".exe", ".msc", ".cpl", ".bat", ".cmd", ".com" };

    // Shortcuts that merely open a document in a viewer, such as "history.txt" pointing at Notepad.
    private static readonly HashSet<string> DocumentViewers =
        new(StringComparer.OrdinalIgnoreCase) { "notepad.exe", "wordpad.exe", "write.exe" };

    /// <param name="appId">The entry's launch id: a path, a web address or a Store package id.</param>
    /// <param name="target">What the shortcut runs, when the shell reports it.</param>
    /// <param name="arguments">The arguments it passes, when the shell reports them.</param>
    public static bool IsApplication(string appId, string? target, string? arguments)
    {
        if (appId.StartsWith("http://", StringComparison.OrdinalIgnoreCase)
            || appId.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
        {
            return false;
        }

        // Without a path to judge by, it's a Store app or a built-in one (Control Panel, say).
        var path = target ?? (appId.Contains('\\') ? appId : null);
        if (path is null || path.StartsWith("::", StringComparison.Ordinal)) return true; // built-in shell items

        if (!ProgramExtensions.Contains(Path.GetExtension(path))) return false;
        return arguments is null || !DocumentViewers.Contains(Path.GetFileName(path));
    }
}
