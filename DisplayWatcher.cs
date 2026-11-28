using System.Windows;
using System.Windows.Threading;
using Microsoft.Win32;

namespace FolderTiles;

/// <summary>
/// Tells the windows that are laid out against the work area when it changes: resolution, docking or undocking a
/// monitor, DPI, or moving or resizing the taskbar. Windows sends these in bursts, so they are collapsed into one.
/// </summary>
internal static class DisplayWatcher
{
    private static readonly TimeSpan Settle = TimeSpan.FromMilliseconds(400);
    private static DispatcherTimer? settleTimer;

    /// <summary>Raised on the UI thread once the work area has stopped changing.</summary>
    public static event EventHandler? WorkAreaChanged;

    public static void Start()
    {
        settleTimer = new DispatcherTimer(Settle, DispatcherPriority.Background, OnSettled, Application.Current.Dispatcher);
        settleTimer.Stop();
        SystemEvents.DisplaySettingsChanged += OnSystemChange;
        SystemEvents.UserPreferenceChanged += OnPreferenceChanged;
    }

    private static void OnPreferenceChanged(object sender, UserPreferenceChangedEventArgs e)
    {
        // A moved taskbar changes the work area and is reported as a desktop or window setting.
        if (e.Category is UserPreferenceCategory.Desktop or UserPreferenceCategory.Window or UserPreferenceCategory.General)
            OnSystemChange(sender, e);
    }

    // SystemEvents arrive on a background thread.
    private static void OnSystemChange(object? sender, EventArgs e) =>
        Application.Current?.Dispatcher.BeginInvoke(() =>
        {
            settleTimer?.Stop();
            settleTimer?.Start();
        });

    private static void OnSettled(object? sender, EventArgs e)
    {
        settleTimer?.Stop();
        WorkAreaChanged?.Invoke(null, EventArgs.Empty);
    }
}
