using System.IO;

namespace FolderTiles;

/// <summary>
/// Command line: folder paths to pin as tiles, plus optional flags. Desktop mode is the default, so a plain launch
/// (double-click, shortcut, startup entry) restores the saved tiles; <c>--preview</c> opens the demo window instead.
/// <c>--desktop</c> is still accepted and does nothing extra.
/// </summary>
internal sealed record StartupOptions(bool UseDesktop, IReadOnlyList<string> Folders)
{
    private const string DesktopFlag = "--desktop";
    private const string PreviewFlag = "--preview";

    public static StartupOptions Parse(IEnumerable<string> args)
    {
        var values = args.ToList();
        values.RemoveAll(a => a.Equals(DesktopFlag, StringComparison.OrdinalIgnoreCase));
        var usePreview = values.RemoveAll(a => a.Equals(PreviewFlag, StringComparison.OrdinalIgnoreCase)) > 0;

        // Desktop mode starts from the tiles the user saved (and can create more), so only the preview needs a demo.
        var folders = values.Where(Directory.Exists).ToList();
        if (folders.Count == 0 && usePreview) folders.Add(DemoFolder.Ensure());

        return new StartupOptions(!usePreview, folders);
    }
}
