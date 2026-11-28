using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Windows.Media;

namespace FolderTiles;

/// <summary>
/// A round desktop button that opens something: its label, what it opens (a folder, file, program, web address or
/// Windows location such as "shell:Personal"), and its icon. <paramref name="Icon"/> is an icon key (see
/// <see cref="IconKeys"/>). <paramref name="Background"/> says what a picture sits on ("plate", "color" or "none", see
/// <see cref="IconBackgrounds"/>); null takes the usual one for that kind of icon.
/// </summary>
internal sealed record ShortcutEntry(
    string Id, string Label, string Target, string Icon, string? Color = null, string? Background = null);

/// <summary>
/// A change the user made to how one of the app's own round buttons looks. A null <paramref name="Label"/> keeps the
/// usual label and an empty one shows none; a null <paramref name="Color"/> keeps the usual colour.
/// </summary>
internal sealed record ButtonLook(string? Label, string? Color);

/// <summary>The icons a button can be given: a list of pictures to pick from, drawn with the system's icon font.</summary>
internal static class ShortcutIcons
{
    /// <summary>The key meaning "use the icon Windows shows for the item itself", which suits programs and files.</summary>
    public const string ItemIcon = "item";

    public sealed record Choice(string Key, string Glyph, string Name);

    /// <summary>The picker's choices, in the order shown. Glyphs come from Segoe Fluent Icons / Segoe MDL2 Assets.</summary>
    public static IReadOnlyList<Choice> All { get; } =
    [
        new("computer", "", "Computer"), new("desktop-pc", "", "Desktop PC"), new("laptop", "", "Laptop"),
        new("home", "", "Home"), new("folder", "", "Folder"), new("open-folder", "", "Open folder"),
        new("document", "", "Document"), new("library", "", "Library"), new("pictures", "", "Pictures"),
        new("music", "", "Music"), new("video", "", "Video"), new("download", "", "Downloads"),
        new("globe", "", "Web"), new("mail", "", "Mail"), new("calendar", "", "Calendar"),
        new("settings", "", "Settings"), new("person", "", "Person"), new("star", "", "Favourite"),
        new("link", "", "Link"), new("code", "", "Code"), new("terminal", "", "Terminal"),
        new("camera", "", "Camera"), new("phone", "", "Phone"), new("printer", "", "Printer"),
        new("cloud", "", "Cloud"), new("lock", "", "Lock"), new("education", "", "Education"),
        new("calculator", "", "Calculator"), new("tag", "", "Tag"), new("game", "", "Games"),
        new("list", "", "List"), new("edit", "", "Edit"), new("power", "", "Power"),
        new("work", "", "Work"), new("report", "", "Report"), new("heart", "", "Heart"),
        new("bank", "", "Bank"), new("puzzle", "", "Extensions"), new("speaker", "", "Sound"),
    ];

    /// <summary>The picker's sections: a name and the keys of the choices in it. Every choice is in exactly one.</summary>
    public static IReadOnlyList<(string Name, string[] Keys)> Groups { get; } =
    [
        ("Places", ["computer", "desktop-pc", "laptop", "home", "folder", "open-folder", "library", "download", "cloud"]),
        ("Files", ["document", "pictures", "music", "video", "report", "list", "edit"]),
        ("Web and people", ["globe", "mail", "link", "calendar", "person", "phone", "camera"]),
        ("Tools", ["settings", "code", "terminal", "calculator", "printer", "puzzle", "power", "lock"]),
        ("Everything else", ["star", "heart", "tag", "work", "education", "bank", "game", "speaker"]),
    ];

    /// <summary>The choice with this key, or the plain folder if the key isn't known.</summary>
    public static Choice Find(string key) => All.FirstOrDefault(choice => choice.Key == key) ?? All.First(c => c.Key == "folder");
}

/// <summary>What a button's target means, and how to open it.</summary>
internal static class ShortcutTarget
{
    /// <summary>Environment variables such as %USERPROFILE% are allowed in a target; this resolves them.</summary>
    public static string Expand(string target) => Environment.ExpandEnvironmentVariables(target.Trim());

    /// <summary>
    /// Whether the target can be opened. A path on this PC has to exist; a Windows location ("shell:..."), a web address
    /// or other protocol, and a bare program name (found on the search path, like <c>notepad</c>) are taken as they are.
    /// </summary>
    public static bool IsOpenable(string target)
    {
        var expanded = Expand(target);
        if (expanded.Length == 0) return false;
        if (Path.IsPathRooted(expanded)) return File.Exists(expanded) || Directory.Exists(expanded);
        return true;
    }

    /// <summary>The file or folder the target points at, if it is a path that exists; null for locations, addresses and names.</summary>
    public static (string Path, bool IsDirectory)? ExistingPath(string target)
    {
        var expanded = Expand(target);
        if (Directory.Exists(expanded)) return (expanded, true);
        if (File.Exists(expanded)) return (expanded, false);
        return null;
    }

    /// <summary>The icon Windows shows for the item, or null if there isn't one (a web address, say).</summary>
    public static ImageSource? ItemIcon(string target) =>
        ExistingPath(target) is { } item ? ShellIcon.Get(item.Path, item.IsDirectory) : null;

    /// <summary>Opens the target as if it had been double-clicked. Returns an explanation if it couldn't be opened.</summary>
    public static string? Open(string target)
    {
        var expanded = Expand(target);
        try
        {
            var start = new ProcessStartInfo(expanded) { UseShellExecute = true };
            if (File.Exists(expanded)) start.WorkingDirectory = Path.GetDirectoryName(expanded) ?? string.Empty;
            Process.Start(start);
            return null;
        }
        catch (Exception ex) when (ex is Win32Exception or FileNotFoundException or InvalidOperationException)
        {
            return ex.Message;
        }
    }
}
