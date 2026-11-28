using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace FolderTiles;

/// <summary>
/// What every round desktop button shares: the size of its window and where its disc sits in it (the label goes under
/// the disc), and how a disc takes its colour from the tile palette so the buttons look like the tiles' family.
/// </summary>
internal static class RoundButton
{
    public const double DiscSize = 52;      // matches the disc style's Width and Height in App.xaml
    public const double WindowWidth = 116;  // matches the buttons' Width in XAML: room for a label under the disc
    public const double TopRoom = 14;       // from the window's top to the disc, for the shadow

    private const double DiscTransparency = 0.06; // nearly solid: the glyph has to read over any wallpaper

    // The plate behind a full-colour item icon: light, so the icon's own colours stay true.
    private static readonly Brush IconPlate = Frozen(new SolidColorBrush(Color.FromArgb(0xF0, 0xF3, 0xF5, 0xF9)));

    /// <summary>
    /// Shows one of the app's own buttons the way the user set it, or the way it came: the label (an empty one hides it)
    /// and the colour. Called again whenever the look is changed.
    /// </summary>
    public static void ApplyLook(string key, Border disc, TextBlock caption, string defaultLabel, string defaultColor)
    {
        var look = AppSettings.ButtonLookOf(key);
        SetCaption(caption, look?.Label ?? defaultLabel);
        Tint(disc, TilePalette.Find(look?.Color ?? defaultColor));
    }

    /// <summary>
    /// Sets a button's label. An empty label hides the label and the dark pill behind it (the label's parent), so a
    /// button with no label doesn't leave an empty pill under its disc.
    /// </summary>
    public static void SetCaption(TextBlock caption, string label)
    {
        var visibility = label.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        caption.Text = label;
        caption.Visibility = visibility;
        if (caption.Parent is UIElement pill) pill.Visibility = visibility;
    }

    /// <summary>Opens the dialog that changes the button's label and colour; the button redraws when it is saved.</summary>
    public static void EditLook(string key, string title, string defaultLabel, string defaultColor) =>
        ButtonLookWindow.Ask(key, title, defaultLabel, defaultColor);

    public static Vector DiscOffset => new((WindowWidth - DiscSize) / 2, TopRoom);

    /// <summary>Colours the disc from the palette; the dark panel shade keeps the white glyph above 4.5:1 contrast.</summary>
    public static void Tint(Border disc, TileColor color) =>
        disc.Background = TilePalette.PanelBrush(color, DiscTransparency);

    /// <summary>Gives the disc the light plate used behind a full-colour picture.</summary>
    public static void Plate(Border disc) => disc.Background = IconPlate;

    /// <summary>
    /// Paints a shortcut button's disc: the button's colour behind a glyph or letters, and behind a picture whatever
    /// the button was set to (a light plate, its colour, or nothing). Used by the button and by the dialog's preview.
    /// </summary>
    public static void Paint(Border disc, ShortcutEntry entry, IconFace face, TileColor color)
    {
        var background = face.IsPicture ? IconBackgrounds.For(entry) : IconBackgrounds.Color;
        switch (background)
        {
            case IconBackgrounds.Plate:
                Plate(disc);
                break;
            case IconBackgrounds.None:
                disc.Background = Brushes.Transparent;
                break;
            default:
                Tint(disc, color);
                break;
        }
    }

    // ------------------------------------------------------------------------------------------------ default colours

    // The app's own buttons keep clearly different hues from each other.
    public const string LauncherColor = "Purple";
    public const string BellColor = "Amber";
    public const string BinColor = "Teal";

    // The order colours are handed out in: neighbouring entries differ a lot, and the hues the three app buttons use
    // come last. Slate, the plainest, is left for the user to choose.
    private static readonly string[] Cycle =
        ["Blue", "Pink", "Green", "Red", "Sky", "Olive", "Orange", "Indigo", LauncherColor, BinColor, BellColor];

    /// <summary>The button's own colour if it was given one, otherwise the cycle's colour for its place in the row.</summary>
    public static TileColor ColorOf(ShortcutEntry entry, int slot) =>
        entry.Color is { } name && TilePalette.Colors.Any(color => color.Name == name)
            ? TilePalette.Find(name)
            : TilePalette.Find(Cycle[slot % Cycle.Length]);

    /// <summary>
    /// The colour for a new button: whichever is used least by the app's buttons and the user's, first in the cycle on a
    /// tie, so it doesn't repeat a neighbour's hue until every colour is taken.
    /// </summary>
    public static TileColor NextColor(IEnumerable<string> inUse)
    {
        var used = inUse.ToList();
        return TilePalette.Find(Cycle.OrderBy(name => used.Count(taken => taken == name)).First());
    }

    /// <summary>The colours the three app buttons wear now, whether the default or one the user chose.</summary>
    public static IEnumerable<string> AppButtonColors() =>
    [
        AppSettings.ButtonLookOf("launcher")?.Color ?? LauncherColor,
        AppSettings.ButtonLookOf("bell")?.Color ?? BellColor,
        AppSettings.ButtonLookOf("recycle")?.Color ?? BinColor,
    ];

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }
}
