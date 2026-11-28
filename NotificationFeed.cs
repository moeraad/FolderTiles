using System.Diagnostics;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Windows.ApplicationModel;
using Windows.UI.Notifications;
using Windows.UI.Notifications.Management;

namespace FolderTiles;

/// <summary>
/// Follows the toast notifications other apps send to Windows. The listener's change event only works for packaged
/// apps, so this polls; the list is whatever is currently in the notification centre, newest first.
/// </summary>
internal sealed class NotificationFeed
{
    private static readonly TimeSpan PollInterval = TimeSpan.FromSeconds(2);
    private const int LogoSize = 48;

    private readonly UserNotificationListener listener = UserNotificationListener.Current;
    private readonly Dictionary<string, ImageSource?> logos = new();
    private readonly DispatcherTimer timer;

    private HashSet<uint> seen = [];
    private bool isFirstPoll = true;
    private bool isPolling;

    public NotificationFeed()
    {
        timer = new DispatcherTimer(PollInterval, DispatcherPriority.Background, async (_, _) => await PollAsync(),
            Dispatcher.CurrentDispatcher);
    }

    public IReadOnlyList<AppNotification> Items { get; private set; } = [];

    /// <summary>False when Windows hasn't let this app read notifications.</summary>
    public bool HasAccess { get; private set; } = true;

    /// <summary>Notifications that arrived since the panel was last looked at.</summary>
    public int UnreadCount => Items.Count(item => !seen.Contains(item.Id));

    public event EventHandler? Changed;

    public void Start()
    {
        _ = PollAsync();
        timer.Start();
    }

    /// <summary>Called when the panel is opened: everything listed counts as seen.</summary>
    public void MarkAllSeen()
    {
        if (UnreadCount == 0) return; // nothing changes, and a listener that calls this again must not loop

        seen = Items.Select(item => item.Id).ToHashSet();
        Changed?.Invoke(this, EventArgs.Empty);
    }

    public async Task DismissAsync(uint id)
    {
        try { listener.RemoveNotification(id); }
        catch (Exception ex) { Trace.TraceWarning($"Couldn't dismiss notification {id}: {ex.Message}"); }
        await PollAsync();
    }

    public async Task DismissAllAsync()
    {
        // ClearNotifications() throws for an app that isn't packaged, so remove them one by one.
        foreach (var item in Items)
        {
            try { listener.RemoveNotification(item.Id); }
            catch (Exception ex) { Trace.TraceWarning($"Couldn't dismiss notification {item.Id}: {ex.Message}"); }
        }
        await PollAsync();
    }

    private async Task PollAsync()
    {
        if (isPolling) return;
        isPolling = true;
        try
        {
            var access = listener.GetAccessStatus();
            if (access == UserNotificationListenerAccessStatus.Unspecified)
                access = await listener.RequestAccessAsync();

            var hasAccess = access == UserNotificationListenerAccessStatus.Allowed;
            var items = hasAccess ? await ReadAsync() : [];

            if (isFirstPoll)
            {
                // Whatever was already waiting when Folder Tiles started isn't news.
                seen = items.Select(item => item.Id).ToHashSet();
                isFirstPoll = false;
            }

            var changed = hasAccess != HasAccess || !items.Select(item => item.Id).SequenceEqual(Items.Select(item => item.Id));
            HasAccess = hasAccess;
            Items = items;
            seen.IntersectWith(items.Select(item => item.Id)); // forget notifications that are gone

            if (changed) Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Trace.TraceWarning($"Notification poll failed: {ex}");
        }
        finally
        {
            isPolling = false;
        }
    }

    private async Task<List<AppNotification>> ReadAsync()
    {
        var toasts = await listener.GetNotificationsAsync(NotificationKinds.Toast);
        var items = new List<AppNotification>();
        foreach (var toast in toasts)
        {
            // One notification Windows describes oddly mustn't hide the rest.
            try
            {
                var texts = toast.Notification?.Visual?.GetBinding(KnownNotificationBindings.ToastGeneric)?
                    .GetTextElements().Select(text => text.Text).Where(text => text.Length > 0).ToList() ?? [];

                items.Add(new AppNotification(
                    toast.Id,
                    toast.AppInfo.DisplayInfo.DisplayName,
                    toast.AppInfo.AppUserModelId,
                    texts.Count > 0 ? texts[0] : string.Empty,
                    string.Join("\n", texts.Skip(1)),
                    toast.CreationTime.LocalDateTime,
                    await LogoOfAsync(toast.AppInfo)));
            }
            catch (Exception ex) when (ex is NullReferenceException or System.Runtime.InteropServices.COMException)
            {
                Trace.TraceWarning($"Skipped notification {toast.Id}: {ex}");
            }
        }
        return items.OrderByDescending(item => item.Arrived).ToList();
    }

    private async Task<ImageSource?> LogoOfAsync(AppInfo app)
    {
        if (logos.TryGetValue(app.AppUserModelId, out var cached)) return cached;

        ImageSource? image = null;
        try
        {
            var reference = app.DisplayInfo.GetLogo(new Windows.Foundation.Size(LogoSize, LogoSize));
            if (reference is not null)
            {
                using var stream = (await reference.OpenReadAsync()).AsStreamForRead();
                var bitmap = new BitmapImage();
                bitmap.BeginInit();
                bitmap.CacheOption = BitmapCacheOption.OnLoad;
                bitmap.StreamSource = stream;
                bitmap.EndInit();
                bitmap.Freeze();
                image = bitmap;
            }
        }
        catch (Exception ex) when (ex is IOException or InvalidOperationException or System.Runtime.InteropServices.COMException
                                       or NotSupportedException)
        {
            Trace.TraceWarning($"No logo for {app.AppUserModelId}: {ex.Message}");
        }

        // Apps that don't hand Windows a logo (Slack, Firefox) still have the icon the Start menu shows for them.
        image ??= ShellInterop.GetIcon($"shell:AppsFolder\\{app.AppUserModelId}", LogoSize);

        logos[app.AppUserModelId] = image;
        return image;
    }
}
