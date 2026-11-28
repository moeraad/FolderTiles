using System.Windows.Media;

namespace FolderTiles;

/// <summary>A toast notification from some app, as Windows keeps it in the notification centre.</summary>
public sealed record AppNotification(
    uint Id, string AppName, string AppUserModelId, string Title, string Body, DateTime Arrived, ImageSource? Icon)
{
    public bool HasBody => Body.Length > 0;

    public string TimeText
    {
        get
        {
            var age = DateTime.Now - Arrived;
            if (age < TimeSpan.FromMinutes(1)) return "now";
            if (age < TimeSpan.FromHours(1)) return $"{(int)age.TotalMinutes} min";
            return Arrived.Date == DateTime.Today ? Arrived.ToString("HH:mm") : Arrived.ToString("d MMM HH:mm");
        }
    }
}
