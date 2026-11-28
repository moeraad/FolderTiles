using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Threading;

namespace FolderTiles;

public partial class App : Application
{
    private static readonly string DataFolder = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "FolderTiles");

    private static readonly string CrashLogPath = Path.Combine(DataFolder, "crash.log");
    private static readonly string DiagnosticsLogPath = Path.Combine(DataFolder, "app.log");

    private bool isShowingError;

    // Ctrl+Alt+A ("apps"). Held in a field so the hotkey lives as long as the app does.
    private const uint DrawerHotkeyModifiers = GlobalHotkey.Control | GlobalHotkey.Alt;
    private const uint DrawerHotkeyKey = 'A';
    private const string DrawerHotkeyName = "Ctrl+Alt+A";
    private GlobalHotkey? drawerHotkey;

    // Ctrl+Alt+B ("buttons"): a list of every button that can be used from the keyboard.
    private const uint SwitcherHotkeyKey = 'B';
    private const string SwitcherHotkeyName = "Ctrl+Alt+B";
    private GlobalHotkey? switcherHotkey;

    // What the keyboard switcher lists; set up once at startup.
    private DesktopHostWindow? desktopHost;
    private LauncherButton? launcher;
    private NotificationBell? bell;
    private RecycleBinButton? bin;

    // Held for the life of the process; a second copy would lay a second set of tiles over the first.
    private Mutex? singleInstance;

    protected override void OnExit(ExitEventArgs e)
    {
        drawerHotkey?.Dispose();
        switcherHotkey?.Dispose();
        base.OnExit(e);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        singleInstance = new Mutex(initiallyOwned: true, @"Local\FolderTiles.SingleInstance", out var isFirst);
        if (!isFirst)
        {
            Shutdown(); // already running, so starting it again (from the Start menu, say) does nothing
            return;
        }

        InstallSafetyNets();

        var options = StartupOptions.Parse(e.Args);

        Window main;
        Action? createTile = null; // only the desktop host can add tiles at runtime
        Func<int>? syncTiles = null;
        if (options.UseDesktop)
        {
            var host = new DesktopHostWindow(options.Folders);
            desktopHost = host;
            createTile = host.AddNewTile;
            syncTiles = host.SyncFromDesktop;
            main = host;
        }
        else
        {
            main = new MainWindow(options.Folders);
        }
        main.Show();

        DisplayWatcher.Start();

        // Shown after the tile layer, so they stack above it on the desktop layer.
        launcher = new LauncherButton(createTile, syncTiles, OpenSwitcher,
            desktopHost is null ? null : desktopHost.TidyTiles);
        launcher.Show();

        bin = new RecycleBinButton(); // files dropped on it go to the Recycle Bin
        bin.Show();

        ShortcutButtons.Start(); // This PC, Documents and the user's own buttons

        var notifications = new NotificationFeed();
        bell = new NotificationBell(notifications);
        bell.Show();
        notifications.Start();

        // Opens or closes the drawer from anywhere, so it's reachable with other windows covering the desktop. The
        // other hotkey opens the list of everything that can be opened from the keyboard.
        drawerHotkey = new GlobalHotkey(DrawerHotkeyModifiers, DrawerHotkeyKey);
        drawerHotkey.Pressed += (_, _) => launcher.ToggleDrawer();
        switcherHotkey = new GlobalHotkey(DrawerHotkeyModifiers, SwitcherHotkeyKey);
        switcherHotkey.Pressed += (_, _) => OpenSwitcher();
        launcher.ShowHotkeys(DrawerHotkeyName, drawerHotkey.IsRegistered, SwitcherHotkeyName, switcherHotkey.IsRegistered);
    }

    // The desktop buttons and tiles never take keyboard focus, so this list is how they are reached without a mouse:
    // the three app buttons, the user's own buttons, and (in desktop mode) every tile's folder.
    private void OpenSwitcher()
    {
        if (launcher is null || bell is null || bin is null) return;

        var items = new List<SwitcherItem>
        {
            new("All apps", "Opens the app drawer", launcher.ToggleDrawer),
            new("Notifications", "Opens the list of notifications", bell.ShowPanel),
            new("Recycle Bin", "Opens the Recycle Bin", bin.OpenBin),
        };
        items.AddRange(ShortcutButtons.SwitcherItems());
        items.AddRange((desktopHost?.TileList() ?? []).Select(tile => new SwitcherItem(tile.Title, tile.Folder, () => OpenFolder(tile.Folder))));
        items.Add(new SwitcherItem("New button…", "Adds a button that opens a folder, file or program", ShortcutButtons.CreateNew));
        ButtonSwitcher.Toggle(items);
    }

    private static void OpenFolder(string folder)
    {
        try
        {
            Process.Start(new ProcessStartInfo(folder) { UseShellExecute = true });
        }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException)
        {
            MessageBox.Show($"\"{folder}\" couldn't be opened.\n\n{ex.Message}", "Folder Tiles",
                MessageBoxButton.OK, MessageBoxImage.Warning);
        }
    }

    /// <summary>
    /// A desktop layer that disappears is worse than an error message, so mistakes are logged and survived where
    /// that's safe, and what can't be survived is recorded and followed by an automatic restart.
    /// </summary>
    private void InstallSafetyNets()
    {
        Directory.CreateDirectory(DataFolder);
        Trace.Listeners.Add(new TextWriterTraceListener(DiagnosticsLogPath));
        Trace.AutoFlush = true;

        DispatcherUnhandledException += OnUnhandledUiException;
        TaskScheduler.UnobservedTaskException += (_, args) =>
        {
            LogError("A background task failed", args.Exception);
            args.SetObserved();
        };
        AppDomain.CurrentDomain.UnhandledException += (_, args) => LogError("Fatal error", args.ExceptionObject);

        // If the process is killed by something that can't be caught (a native crash inside a shell extension, say),
        // Windows relaunches it with no arguments, which restores the saved tiles. Windows only does this for a
        // process that has been running for a minute, so a crash on startup can't turn into a restart loop.
        RegisterApplicationRestart(string.Empty, 0);
    }

    private void OnUnhandledUiException(object sender, DispatcherUnhandledExceptionEventArgs e)
    {
        LogError("An error was caught", e.Exception);
        e.Handled = true; // keep running: the desktop layer outlives a failed click

        if (isShowingError) return;
        isShowingError = true;
        try
        {
            MessageBox.Show(
                "That didn't work, but Folder Tiles is still running and your tiles and buttons are safe.\n\n" +
                $"If it keeps happening, the details are saved in:\n{CrashLogPath}",
                "Folder Tiles", MessageBoxButton.OK, MessageBoxImage.Information);
        }
        finally
        {
            isShowingError = false;
        }
    }

    private static void LogError(string what, object exception)
    {
        Trace.TraceError($"Folder Tiles: {what}: {exception}");
        try
        {
            Directory.CreateDirectory(DataFolder);
            File.AppendAllText(CrashLogPath, $"[{DateTime.Now:O}] {what}: {exception}{Environment.NewLine}{Environment.NewLine}");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Nothing more can be done about a log that can't be written.
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int RegisterApplicationRestart(string commandLine, uint flags);
}
