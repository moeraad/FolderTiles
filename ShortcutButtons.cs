using System.Windows;

namespace FolderTiles;

/// <summary>
/// Keeps one <see cref="ShortcutButton"/> window for each button in the saved list, and is where buttons are created,
/// edited and removed. Whenever the list changes, the windows are brought into line with it.
/// </summary>
internal static class ShortcutButtons
{
    private static readonly Dictionary<string, ShortcutButton> Windows = new();

    /// <summary>Shows the saved buttons and keeps them up to date from then on.</summary>
    public static void Start()
    {
        Sync();
        AppSettings.ShortcutsChanged += (_, _) => Sync();
        IconImages.DeleteUnused(AppSettings.Shortcuts); // pictures left over from a removal the app was closed during
    }

    // Closes windows whose button was removed, updates the ones that changed, and opens windows for new ones. A window
    // for a new button is opened after the others, so it stacks above them.
    private static void Sync()
    {
        var entries = AppSettings.Shortcuts;
        var ids = entries.Select(entry => entry.Id).ToHashSet();

        foreach (var id in Windows.Keys.Where(id => !ids.Contains(id)).ToList())
        {
            Windows[id].Close();
            Windows.Remove(id);
        }

        for (var slot = 0; slot < entries.Count; slot++)
        {
            if (Windows.TryGetValue(entries[slot].Id, out var window))
            {
                window.Update(entries[slot], slot);
                continue;
            }

            window = new ShortcutButton(entries[slot], slot);
            Windows[entries[slot].Id] = window;
            window.Show();
        }
    }

    /// <summary>Opens what the button points at, saying plainly why if it can't be opened.</summary>
    public static void Open(ShortcutEntry entry)
    {
        if (ShortcutTarget.Open(entry.Target) is not { } problem) return;

        MessageBox.Show(
            $"\"{entry.Label}\" couldn't be opened.\n\n{problem}\n\nCheck that it is still there, or right-click the button and choose Edit… to point it somewhere else.",
            "Folder Tiles", MessageBoxButton.OK, MessageBoxImage.Warning);
    }

    /// <summary>Every user button, as entries for the keyboard switcher.</summary>
    public static IEnumerable<SwitcherItem> SwitcherItems() =>
        AppSettings.Shortcuts.Select(entry =>
            new SwitcherItem(entry.Label.Length > 0 ? entry.Label : entry.Target, entry.Target, () => Open(entry)));

    /// <summary>Asks for a label, a target and an icon, and adds the new button.</summary>
    public static void CreateNew()
    {
        // A new button starts in the colour least used so far, so it doesn't repeat a neighbour's hue.
        var shortcuts = AppSettings.Shortcuts;
        var inUse = RoundButton.AppButtonColors().Concat(shortcuts.Select((entry, slot) => RoundButton.ColorOf(entry, slot).Name));
        if (ShortcutWindow.Ask(null, RoundButton.NextColor(inUse).Name) is not { } created) return;

        Save(shortcuts.Append(created));
    }

    public static void Edit(ShortcutEntry current)
    {
        var slot = Math.Max(0, AppSettings.Shortcuts.ToList().FindIndex(entry => entry.Id == current.Id));
        if (ShortcutWindow.Ask(current, RoundButton.ColorOf(current, slot).Name) is not { } edited) return;

        Save(AppSettings.Shortcuts.Select(entry => entry.Id == current.Id ? edited : entry));
    }

    /// <summary>
    /// Removes the button, with a few seconds to take it back. What it opened is untouched: only the button goes. Its
    /// copied picture, if it has one, is kept until the removal is final, so undoing brings everything back.
    /// </summary>
    public static void Remove(ShortcutEntry current)
    {
        var list = AppSettings.Shortcuts.ToList();
        var position = list.FindIndex(entry => entry.Id == current.Id);
        if (position < 0) return;

        list.RemoveAt(position);
        Save(list, tidyPictures: false);

        var name = current.Label.Length > 0 ? current.Label : current.Target;
        UndoToast.Show($"Removed \"{name}\"",
            undo: () =>
            {
                var restored = AppSettings.Shortcuts.ToList();
                restored.Insert(Math.Min(position, restored.Count), current);
                Save(restored);
            },
            expired: () => IconImages.DeleteUnused(AppSettings.Shortcuts));
    }

    // Saves the list, then (normally) drops copied icon pictures that nothing uses any more.
    private static void Save(IEnumerable<ShortcutEntry> shortcuts, bool tidyPictures = true)
    {
        var list = shortcuts.ToList();
        AppSettings.SaveShortcuts(list);
        if (tidyPictures) IconImages.DeleteUnused(list);
    }
}
