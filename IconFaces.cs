using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Text;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;

namespace FolderTiles;

/// <summary>
/// Every kind of icon a round button can show, and how each is written in <see cref="ShortcutEntry.Icon"/>:
/// <c>item</c> (the opened item's own icon), a curated key such as <c>computer</c>, <c>glyph:E7F4</c> (any icon from the
/// Segoe Fluent Icons font), <c>image:name.png</c> (a picture copied into the settings folder) and <c>text:GH</c>
/// (a few letters, or an emoji).
/// </summary>
internal static class IconKeys
{
    public const string GlyphPrefix = "glyph:";
    public const string ImagePrefix = "image:";
    public const string TextPrefix = "text:";
    public const int MaxTextElements = 3;

    public static string Glyph(int code) => $"{GlyphPrefix}{code:X4}";

    public static string Text(string typed) => TextPrefix + FirstElements(typed);

    public static bool IsImage(string key) => key.StartsWith(ImagePrefix, StringComparison.Ordinal);

    public static bool IsText(string key) => key.StartsWith(TextPrefix, StringComparison.Ordinal);

    /// <summary>The typed text cut to a few characters; an emoji counts as one however many code units it takes.</summary>
    public static string FirstElements(string typed)
    {
        var text = typed.Trim();
        var elements = StringInfo.GetTextElementEnumerator(text);
        var result = new StringBuilder();
        for (var count = 0; count < MaxTextElements && elements.MoveNext(); count++) result.Append(elements.GetTextElement());
        return result.ToString();
    }
}

/// <summary>One icon of the Segoe Fluent Icons font, with the name Microsoft gives it.</summary>
internal sealed record FluentIcon(int Code, string Name)
{
    public string Glyph => char.ConvertFromUtf32(Code);
}

/// <summary>
/// The whole Segoe Fluent Icons font, so the picker can search it by name. The list ships inside the program: the font
/// itself has no names to read.
/// </summary>
internal static class FluentIcons
{
    private static readonly Lazy<IReadOnlyList<FluentIcon>> Loaded = new(Load);

    public static IReadOnlyList<FluentIcon> All => Loaded.Value;

    /// <summary>Icons whose name contains every word typed, best (shortest) names first, at most <paramref name="max"/>.</summary>
    public static IReadOnlyList<FluentIcon> Search(string query, int max)
    {
        var words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);
        if (words.Length == 0) return [];

        return All
            .Where(icon => words.All(word => icon.Name.Contains(word, StringComparison.OrdinalIgnoreCase)))
            .OrderBy(icon => icon.Name.Length)
            .Take(max)
            .ToList();
    }

    // "Nav2DMapView" reads as "Nav 2D Map View", so a search for "map view" finds it; names already spaced are kept.
    private static string Spaced(string name)
    {
        var text = new StringBuilder();
        for (var i = 0; i < name.Length; i++)
        {
            var isWordStart = i > 0 && char.IsUpper(name[i]) && (char.IsLower(name[i - 1]) || char.IsDigit(name[i - 1]));
            if (isWordStart) text.Append(' ');
            text.Append(name[i]);
        }
        return text.ToString();
    }

    private static IReadOnlyList<FluentIcon> Load()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream("fluent-icons.txt");
            if (stream is null) return [];

            using var reader = new StreamReader(stream);
            var icons = new List<FluentIcon>();
            while (reader.ReadLine() is { } line)
            {
                var parts = line.Split('\t');
                if (parts.Length == 2 && int.TryParse(parts[0], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code))
                    icons.Add(new FluentIcon(code, Spaced(parts[1])));
            }
            return icons.OrderBy(icon => icon.Code).ToList();
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException)
        {
            Trace.TraceWarning($"Folder Tiles: couldn't read the icon names: {ex.Message}");
            return [];
        }
    }
}

/// <summary>
/// The pictures people chose for their buttons. A picture is copied into a folder of its own in the settings folder, so
/// the button keeps working if the original is moved or deleted.
/// </summary>
internal static class IconImages
{
    private const int DecodeWidth = 128; // more than a button ever shows, so it stays sharp on a high-DPI screen

    private static string Folder => Path.Combine(DataFiles.Folder, "icons");

    /// <summary>Copies the picture in and returns its icon key, or null (with the reason) if it can't be used.</summary>
    public static string? Import(string sourcePath, out string? problem)
    {
        problem = null;
        try
        {
            if (Load(sourcePath) is null)
            {
                problem = "That file isn't a picture Windows can read. Try a PNG, JPG, GIF, BMP or ICO file.";
                return null;
            }

            Directory.CreateDirectory(Folder);
            var name = $"{Guid.NewGuid():N}{Path.GetExtension(sourcePath).ToLowerInvariant()}";
            File.Copy(sourcePath, Path.Combine(Folder, name));
            return IconKeys.ImagePrefix + name;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            problem = $"The picture couldn't be copied: {ex.Message}";
            return null;
        }
    }

    /// <summary>The picture for an <c>image:</c> key, or null if it is missing or unreadable.</summary>
    public static ImageSource? Load(string keyOrPath)
    {
        var path = IconKeys.IsImage(keyOrPath)
            ? Path.Combine(Folder, keyOrPath[IconKeys.ImagePrefix.Length..])
            : keyOrPath;

        try
        {
            if (!File.Exists(path)) return null;

            var image = new BitmapImage();
            image.BeginInit();
            image.UriSource = new Uri(path);
            image.DecodePixelWidth = DecodeWidth;
            image.CacheOption = BitmapCacheOption.OnLoad; // reads it all now, so the file isn't held open
            image.EndInit();
            image.Freeze();
            return image;
        }
        catch (Exception ex) when (ex is IOException or NotSupportedException or FileFormatException
                                       or UnauthorizedAccessException or UriFormatException or InvalidOperationException)
        {
            return null;
        }
    }

    /// <summary>Deletes copied pictures that no button uses any more (it was replaced, or its button removed).</summary>
    public static void DeleteUnused(IEnumerable<ShortcutEntry> shortcuts)
    {
        try
        {
            if (!Directory.Exists(Folder)) return;

            var inUse = shortcuts.Where(entry => IconKeys.IsImage(entry.Icon))
                .Select(entry => entry.Icon[IconKeys.ImagePrefix.Length..])
                .ToHashSet(StringComparer.OrdinalIgnoreCase);
            foreach (var file in Directory.EnumerateFiles(Folder).Where(file => !inUse.Contains(Path.GetFileName(file))))
            {
                File.Delete(file);
            }
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            Trace.TraceWarning($"Folder Tiles: couldn't tidy the icon pictures: {ex.Message}");
        }
    }
}

/// <summary>What a button draws on its disc: a picture, or text in some font. A picture is full colour.</summary>
internal sealed record IconFace(ImageSource? Image, string Text, FontFamily Font, double FontSize, FontWeight Weight, bool IsPicture);

/// <summary>What a picture sits on: a light plate, the button's own colour, or nothing at all.</summary>
internal static class IconBackgrounds
{
    public const string Plate = "plate";
    public const string Color = "color";
    public const string None = "none";

    /// <summary>
    /// The background in effect: the one chosen, or the usual one. An item's own icon varies a lot (dark, or with no clear
    /// edge), so it gets the plate; a picture the user chose is most often a logo with a clear edge, so it takes the colour.
    /// </summary>
    public static string For(ShortcutEntry entry) =>
        entry.Background is Plate or Color or None
            ? entry.Background
            : entry.Icon == ShortcutIcons.ItemIcon ? Plate : Color;
}

internal static class IconFaces
{
    private static readonly FontFamily SymbolFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");
    private static readonly FontFamily LetterFont = new("Segoe UI Variable, Segoe UI, Segoe UI Emoji");

    // Fewer letters get more room.
    private static readonly double[] TextSizes = [0, 26, 21, 16];

    /// <summary>The face for a button. An icon that can't be shown (a missing picture, say) falls back to the folder.</summary>
    public static IconFace For(ShortcutEntry entry)
    {
        var key = entry.Icon;

        if (key == ShortcutIcons.ItemIcon && ShortcutTarget.ItemIcon(entry.Target) is { } itemIcon)
            return new IconFace(itemIcon, "", SymbolFont, 22, FontWeights.Normal, IsPicture: true);

        if (IconKeys.IsImage(key) && IconImages.Load(key) is { } picture)
            return new IconFace(picture, "", SymbolFont, 22, FontWeights.Normal, IsPicture: true);

        if (IconKeys.IsText(key) && IconKeys.FirstElements(key[IconKeys.TextPrefix.Length..]) is { Length: > 0 } letters)
        {
            var count = new StringInfo(letters).LengthInTextElements;
            return new IconFace(null, letters, LetterFont, TextSizes[count], FontWeights.SemiBold, IsPicture: false);
        }

        return new IconFace(null, GlyphOf(key), SymbolFont, 22, FontWeights.Normal, IsPicture: false);
    }

    /// <summary>The glyph for a curated key or a <c>glyph:</c> key; anything else is the plain folder.</summary>
    public static string GlyphOf(string key)
    {
        if (key.StartsWith(IconKeys.GlyphPrefix, StringComparison.Ordinal)
            && int.TryParse(key[IconKeys.GlyphPrefix.Length..], NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var code)
            && code is > 0 and <= 0x10FFFF and not (>= 0xD800 and <= 0xDFFF))
        {
            return char.ConvertFromUtf32(code);
        }
        return ShortcutIcons.Find(key).Glyph;
    }
}
