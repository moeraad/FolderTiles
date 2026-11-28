using System.Windows;

namespace FolderTiles;

/// <summary>Ordinary preview window for trying the tiles without touching the desktop.</summary>
public partial class MainWindow : Window
{
    public MainWindow(IEnumerable<string> folders)
    {
        InitializeComponent();

        foreach (var folder in folders)
            TileHostPanel.Children.Add(new FolderTile { FolderPath = folder, Margin = new Thickness(0, 0, 20, 20) });

        Closed += (_, _) => Application.Current.Shutdown(); // the floating button must not keep the app alive
    }
}
