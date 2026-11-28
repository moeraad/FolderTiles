using System.Windows;

namespace FolderTiles;

/// <summary>Small dialog that asks for a tile's name.</summary>
public partial class RenameWindow : Window
{
    private RenameWindow(string current)
    {
        InitializeComponent();
        Motion.FadeWindowIn(this);
        NameBox.Text = current;
        Loaded += (_, _) =>
        {
            NameBox.Focus();
            NameBox.SelectAll();
        };
    }

    /// <summary>The entered name (possibly empty), or null if the user cancelled.</summary>
    public static string? Ask(string current)
    {
        var dialog = new RenameWindow(current);
        return dialog.ShowDialog() == true ? dialog.NameBox.Text : null;
    }

    private void OnTitleDrag(object sender, System.Windows.Input.MouseButtonEventArgs e) => DragMove();

    private void OnOk(object sender, RoutedEventArgs e) => DialogResult = true;
}
