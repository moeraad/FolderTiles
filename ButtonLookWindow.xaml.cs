using System.Windows;
using System.Windows.Input;

namespace FolderTiles;

/// <summary>The dialog that changes the label and colour of one of the app's own round buttons (launcher, bell, bin).</summary>
public partial class ButtonLookWindow : Window
{
    private readonly string key;
    private readonly string defaultLabel;
    private readonly string defaultColor;
    private readonly SwatchRow colors;

    private ButtonLookWindow(string key, string title, string defaultLabel, string defaultColor)
    {
        InitializeComponent();
        Motion.FadeWindowIn(this);

        this.key = key;
        this.defaultLabel = defaultLabel;
        this.defaultColor = defaultColor;

        var look = AppSettings.ButtonLookOf(key);
        TitleText.Text = title;
        LabelBox.Text = look?.Label ?? defaultLabel;
        colors = new SwatchRow(ColorPanel, TilePalette.Find(look?.Color ?? defaultColor).Name, () => { });
        Loaded += (_, _) =>
        {
            LabelBox.Focus();
            LabelBox.SelectAll();
        };
    }

    /// <summary>Asks for the button's label and colour and saves them; the button redraws on its own.</summary>
    internal static void Ask(string key, string title, string defaultLabel, string defaultColor) =>
        new ButtonLookWindow(key, title, defaultLabel, defaultColor).ShowDialog();

    private void OnTitleDrag(object sender, MouseButtonEventArgs e) => DragMove();

    // Only what differs from the usual look is kept, so a change to the defaults later still reaches untouched buttons.
    private void OnOk(object sender, RoutedEventArgs e)
    {
        var label = LabelBox.Text.Trim();
        var color = colors.Picked;
        var look = new ButtonLook(
            label == defaultLabel ? null : label,
            color == defaultColor ? null : color);

        AppSettings.SetButtonLook(key, look is { Label: null, Color: null } ? null : look);
        DialogResult = true;
    }

    private void OnReset(object sender, RoutedEventArgs e)
    {
        AppSettings.SetButtonLook(key, null);
        DialogResult = false;
    }
}
