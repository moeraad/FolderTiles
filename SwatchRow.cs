using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;

namespace FolderTiles;

/// <summary>
/// A row of the tile palette's colours to pick from, drawn into a panel. The picked one is ringed. It can be clicked, or
/// reached with Tab and picked with Enter or Space.
/// </summary>
internal sealed class SwatchRow
{
    private const double Size = 26;

    private readonly Dictionary<string, Border> swatches = new();
    private readonly Action changed;

    public SwatchRow(Panel panel, string picked, Action changed)
    {
        Picked = picked;
        this.changed = changed;

        foreach (var color in TilePalette.Colors)
        {
            var swatch = new Border
            {
                Width = Size, Height = Size, CornerRadius = new CornerRadius(Size / 2), Margin = new Thickness(0, 0, 8, 6),
                BorderThickness = new Thickness(2), Cursor = Cursors.Hand, Focusable = true, ToolTip = color.Name,
                Background = TilePalette.TileBrush(color, 0),
            };
            AutomationProperties.SetName(swatch, $"Colour {color.Name}");
            swatch.MouseLeftButtonUp += (_, _) => Pick(color.Name);
            swatch.KeyDown += (_, e) =>
            {
                if (e.Key is not (Key.Enter or Key.Space)) return;

                Pick(color.Name);
                e.Handled = true; // Enter here picks the colour; it must not also press OK
            };
            swatches[color.Name] = swatch;
            panel.Children.Add(swatch);
        }
        ShowPicked();
    }

    /// <summary>The name of the picked colour.</summary>
    public string Picked { get; private set; }

    private void Pick(string name)
    {
        Picked = name;
        ShowPicked();
        changed();
    }

    private void ShowPicked()
    {
        foreach (var (name, swatch) in swatches)
        {
            swatch.BorderBrush = name == Picked ? Brushes.White : Brushes.Transparent;
        }
    }
}
