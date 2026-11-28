using System.ComponentModel;
using System.Windows.Media;

namespace FolderTiles;

/// <summary>One row of the "Add apps" list: an installed app and whether the drawer currently shows it.</summary>
internal sealed class AppPickerItem : INotifyPropertyChanged
{
    private bool isInDrawer;

    public AppPickerItem(AppEntry app, bool isInDrawer)
    {
        App = app;
        this.isInDrawer = isInDrawer;
    }

    public AppEntry App { get; }

    public string Name => App.Name;

    public ImageSource? Icon => App.Icon;

    /// <summary>True when the app is in the drawer; the row then shows that instead of offering to add it.</summary>
    public bool IsInDrawer
    {
        get => isInDrawer;
        set
        {
            if (isInDrawer == value) return;
            isInDrawer = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsInDrawer)));
        }
    }

    public event PropertyChangedEventHandler? PropertyChanged;
}
