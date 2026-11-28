using System.Windows;
using System.Windows.Media;

namespace FolderTiles;

/// <summary>One of the colours a tile can be given.</summary>
internal sealed record TileColor(string Name, Color Base);

/// <summary>
/// The twelve tile colours and how they become tile and panel brushes. Slate is the dark default; the rest are
/// medium-light, still deep enough for the white labels (the expanded panel is darker than the tile to help).
/// Colours are saved by name, so changing a value here recolours existing tiles without losing their choice.
/// </summary>
internal static class TilePalette
{
    private const double PanelDarkening = 0.75; // the expanded panel is a shade darker than the tile it comes from
    private const double GradientLighten = 0.16; // how far the light end of a gradient moves towards white
    private const double GradientDarken = 0.2;   // and the dark end towards black

    public static IReadOnlyList<TileColor> Colors { get; } =
    [
        new("Slate", Color.FromRgb(0x2B, 0x2F, 0x3A)),
        new("Blue", Color.FromRgb(0x4F, 0x80, 0xD6)),
        new("Sky", Color.FromRgb(0x3C, 0x9F, 0xC8)),
        new("Teal", Color.FromRgb(0x2F, 0xA8, 0x9A)),
        new("Green", Color.FromRgb(0x5A, 0xAD, 0x5E)),
        new("Olive", Color.FromRgb(0x98, 0xA8, 0x3C)),
        new("Amber", Color.FromRgb(0xD9, 0x9E, 0x30)),
        new("Orange", Color.FromRgb(0xE2, 0x7A, 0x45)),
        new("Red", Color.FromRgb(0xDB, 0x58, 0x5F)),
        new("Pink", Color.FromRgb(0xD9, 0x65, 0xA3)),
        new("Purple", Color.FromRgb(0x98, 0x6C, 0xD9)),
        new("Indigo", Color.FromRgb(0x76, 0x71, 0xDE)),
    ];

    public static TileColor Default => Colors[0];

    /// <summary>The colour with the given name, or the default for null or an unknown name.</summary>
    public static TileColor Find(string? name) => Colors.FirstOrDefault(color => color.Name == name) ?? Default;

    /// <summary>The fill of a small tile: its colour as a soft diagonal gradient, at the given transparency.</summary>
    public static Brush TileBrush(TileColor color, double transparency) => Gradient(color.Base, transparency);

    /// <summary>The fill of a tile's panel, popup or pinned: the same gradient from a darker version of the colour.</summary>
    public static Brush PanelBrush(TileColor color, double transparency) => Gradient(Color.FromRgb(
        (byte)(color.Base.R * PanelDarkening), (byte)(color.Base.G * PanelDarkening), (byte)(color.Base.B * PanelDarkening)),
        transparency);

    // Lighter in the top-left corner, deeper in the bottom-right, with the colour itself in between: enough to look
    // like a lit surface without changing which colour the tile reads as. Both ends keep the same transparency.
    private static Brush Gradient(Color color, double transparency)
    {
        var alpha = (byte)Math.Round(255 * (1 - transparency));
        var brush = new LinearGradientBrush(
            Mix(color, System.Windows.Media.Colors.White, GradientLighten, alpha),
            Mix(color, System.Windows.Media.Colors.Black, GradientDarken, alpha),
            new Point(0, 0), new Point(1, 1));
        brush.Freeze();
        return brush;
    }

    // The colour moved a fraction of the way towards another, with the given alpha.
    private static Color Mix(Color from, Color towards, double amount, byte alpha) => Color.FromArgb(
        alpha,
        (byte)Math.Round(from.R + (towards.R - from.R) * amount),
        (byte)Math.Round(from.G + (towards.G - from.G) * amount),
        (byte)Math.Round(from.B + (towards.B - from.B) * amount));
}
