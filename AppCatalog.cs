namespace FolderTiles;

/// <summary>Lists installed apps from the shell's Apps folder (Win32 and Store apps, like Start's All apps).</summary>
internal static class AppCatalog
{
    private const int IconSize = 64;

    private static Task<IReadOnlyList<AppEntry>>? cached;

    /// <summary>
    /// The app list from the last scan, so opening the drawer doesn't wait for one. Call <see cref="Refresh"/>
    /// afterwards to pick up newly installed apps for next time.
    /// </summary>
    public static Task<IReadOnlyList<AppEntry>> LoadAsync()
    {
        if (cached is null || cached.IsFaulted) cached = StartScan();
        return cached;
    }

    /// <summary>Starts a new scan in the background; the previous list stays in use until it finishes.</summary>
    public static void Refresh()
    {
        var scan = StartScan();
        scan.ContinueWith(done => cached = done, TaskContinuationOptions.OnlyOnRanToCompletion);
    }

    // Scans on a dedicated STA thread because the shell COM objects require one.
    private static Task<IReadOnlyList<AppEntry>> StartScan()
    {
        var completion = new TaskCompletionSource<IReadOnlyList<AppEntry>>();
        var thread = new Thread(() =>
        {
            try { completion.SetResult(Scan()); }
            catch (Exception ex) { completion.SetException(ex); }
        })
        { IsBackground = true };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return completion.Task;
    }

    private static IReadOnlyList<AppEntry> Scan() =>
        ShellInterop.EnumerateApps(IconSize)
            .Where(app => !app.Name.Contains("uninstall", StringComparison.OrdinalIgnoreCase))
            .GroupBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(group => group.First())
            .OrderBy(app => app.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();
}
