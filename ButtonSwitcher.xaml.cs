using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;

namespace FolderTiles;

/// <summary>One thing the switcher can do: its name, a line of detail under it, and what happens when it is chosen.</summary>
internal sealed record SwitcherItem(string Name, string Detail, Action Run);

/// <summary>
/// A list of every button, reached with a hotkey. The desktop buttons never take keyboard focus, so this is how they are
/// used without a mouse: type to narrow the list, Up and Down to choose, Enter to open, Esc to close.
/// </summary>
public partial class ButtonSwitcher : Window
{
    private static ButtonSwitcher? current;

    private readonly IReadOnlyList<SwitcherItem> items;
    private bool isClosing;

    private ButtonSwitcher(IReadOnlyList<SwitcherItem> items)
    {
        this.items = items;
        InitializeComponent();
        Motion.FadeWindowIn(this);
        Narrow();
        Loaded += (_, _) => FilterBox.Focus();
    }

    /// <summary>Opens the switcher, or closes it if it is already open (the hotkey toggles).</summary>
    internal static void Toggle(IReadOnlyList<SwitcherItem> items)
    {
        if (current is not null)
        {
            current.Close();
            return;
        }

        current = new ButtonSwitcher(items);
        current.Closed += (_, _) => current = null;
        current.Show();
        current.Activate();
    }

    private void Narrow()
    {
        var wanted = FilterBox.Text.Trim();
        var shown = items
            .Where(item => wanted.Length == 0
                || item.Name.Contains(wanted, StringComparison.OrdinalIgnoreCase)
                || item.Detail.Contains(wanted, StringComparison.OrdinalIgnoreCase))
            .ToList();

        Choices.ItemsSource = shown;
        Choices.SelectedIndex = shown.Count > 0 ? 0 : -1;
        NoMatches.Visibility = shown.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e) => Narrow();

    private void OnPreviewKeyDown(object sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.Escape:
                Close();
                break;
            case Key.Down:
                Move(+1);
                break;
            case Key.Up:
                Move(-1);
                break;
            case Key.Enter:
                Choose();
                break;
            default:
                return;
        }
        e.Handled = true;
    }

    private void Move(int step)
    {
        if (Choices.Items.Count == 0) return;

        Choices.SelectedIndex = Math.Clamp(Choices.SelectedIndex + step, 0, Choices.Items.Count - 1);
        Choices.ScrollIntoView(Choices.SelectedItem);
    }

    private void OnDoubleClick(object sender, MouseButtonEventArgs e) => Choose();

    // Closes first, so what was chosen opens over a clear desktop and a dialog it shows isn't behind this window.
    private void Choose()
    {
        if (Choices.SelectedItem is not SwitcherItem chosen) return;

        Close();
        Dispatcher.BeginInvoke(chosen.Run);
    }

    // Clicking anywhere else puts it away, like the app drawer.
    private void OnDeactivated(object? sender, EventArgs e)
    {
        if (!isClosing) Close();
    }

    protected override void OnClosing(System.ComponentModel.CancelEventArgs e)
    {
        isClosing = true;
        base.OnClosing(e);
    }
}
