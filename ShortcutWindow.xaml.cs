using System.IO;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using Microsoft.Win32;

namespace FolderTiles;

/// <summary>
/// The dialog for making or changing one of the round buttons: its label, what it opens, its colour and its icon. The
/// icon can be one of the usual picks, any icon of the Windows icon font (found by searching its name), a picture from
/// a file, or a few letters or an emoji. A preview at the top shows the button as it will look.
/// </summary>
public partial class ShortcutWindow : Window
{
    private const double CellSize = 44;
    private const int MaxSearchResults = 120;

    private static readonly Brush CellRest = Frozen(new SolidColorBrush(Color.FromArgb(0x1A, 0xFF, 0xFF, 0xFF)));
    private static readonly Brush CellPicked = Frozen(new SolidColorBrush(Color.FromArgb(0x55, 0x7F, 0xB2, 0xFF)));
    private static readonly Brush PickedBorder = Frozen(new SolidColorBrush(Color.FromRgb(0x7F, 0xB2, 0xFF)));
    private static readonly FontFamily IconFont = new("Segoe Fluent Icons, Segoe MDL2 Assets");

    private readonly string id;
    private readonly SwatchRow colors;
    private readonly List<(string Key, Border Cell)> cells = [];
    private readonly List<Border> resultCells = [];
    private readonly Image itemImage = new() { Width = 26, Height = 26 };
    private readonly TextBlock itemFallback = Glyph("", Brushes.Gray);
    private Border? extraCell;
    private string? extraKey;
    private string pickedIcon;
    private string? pickedBackground; // null until the user chooses one: the usual for the kind of icon applies
    private bool isSyncingBackground;
    private string? resultIcon;
    private bool isReady;
    private bool isTrimmingLetters;

    private ShortcutWindow(ShortcutEntry? existing, string defaultColor)
    {
        InitializeComponent();
        Motion.FadeWindowIn(this);
        MaxHeight = SystemParameters.WorkArea.Height; // on a short screen the middle scrolls instead of running off it

        id = existing?.Id ?? Guid.NewGuid().ToString("N");
        pickedIcon = existing?.Icon ?? ShortcutIcons.ItemIcon;
        pickedBackground = existing?.Background;
        colors = new SwatchRow(ColorPanel, defaultColor, Refresh);
        TitleText.Text = existing is null ? "New button" : "Edit button";

        // The item's own icon comes first, on its own: after it come the pictures, in sections.
        ItemIconPanel.Children.Add(MakeCell(ShortcutIcons.ItemIcon, "The item's own icon",
            new Grid { Children = { itemImage, itemFallback } }));
        foreach (var (name, keys) in ShortcutIcons.Groups) AddSection(name, keys);
        AddShowAllButton();
        BuildEmojiPicker();

        LabelBox.Text = existing?.Label ?? string.Empty;
        TargetBox.Text = existing?.Target ?? string.Empty;
        if (IconKeys.IsText(pickedIcon)) LettersBox.Text = pickedIcon[IconKeys.TextPrefix.Length..];

        (IconKeys.IsImage(pickedIcon) ? TabImage : IconKeys.IsText(pickedIcon) ? TabText : TabIcons).IsChecked = true;
        isReady = true;
        Refresh();
        Loaded += (_, _) => (existing is null ? LabelBox : TargetBox).Focus();
    }

    /// <summary>
    /// The finished button (a new one, or <paramref name="existing"/> with the changes), or null if the user cancelled.
    /// </summary>
    internal static ShortcutEntry? Ask(ShortcutEntry? existing, string defaultColor)
    {
        var dialog = new ShortcutWindow(existing, defaultColor);
        return dialog.ShowDialog() == true ? dialog.Result() : null;
    }

    private ShortcutEntry Result() =>
        new(id, LabelBox.Text.Trim(), TargetBox.Text.Trim(), resultIcon ?? pickedIcon, colors.Picked, pickedBackground);

    private static Brush Frozen(Brush brush)
    {
        brush.Freeze();
        return brush;
    }

    private static TextBlock Glyph(string glyph, Brush foreground) => new()
    {
        Text = glyph, FontFamily = IconFont, FontSize = 22, Foreground = foreground,
        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
    };

    private void OnTitleDrag(object sender, MouseButtonEventArgs e) => DragMove();

    // ------------------------------------------------------------------------------------------------ icon cells

    private void AddSection(string name, IEnumerable<string> keys)
    {
        IconPanel.Children.Add(new TextBlock
        {
            Text = name, Foreground = (Brush)FindResource("DialogHint"), FontSize = 11, Margin = new Thickness(0, 12, 0, 6),
        });

        var panel = new WrapPanel();
        foreach (var choice in keys.Select(ShortcutIcons.Find))
            panel.Children.Add(MakeCell(choice.Key, choice.Name, Glyph(choice.Glyph, Brushes.White)));
        IconPanel.Children.Add(panel);
    }

    // The way into the whole font: nothing is built until it is asked for, since there are over a thousand.
    private void AddShowAllButton()
    {
        var button = new Button
        {
            Content = $"Show all {FluentIcons.All.Count:N0} icons", Style = (Style)FindResource("DialogButton"),
            HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 14, 0, 4),
        };
        button.Click += (_, _) =>
        {
            IconPanel.Children.Remove(button);
            IconPanel.Children.Add(new TextBlock
            {
                Text = "All icons", Foreground = (Brush)FindResource("DialogHint"), FontSize = 11,
                Margin = new Thickness(0, 12, 0, 6),
            });
            IconPanel.Children.Add(IconGrid(FluentIcons.All));
            Refresh();
        };
        IconPanel.Children.Add(button);
    }

    // The icons as a wrapped grid of cells; each is registered, so the picked one is ringed wherever it appears.
    private WrapPanel IconGrid(IEnumerable<FluentIcon> icons)
    {
        var panel = new WrapPanel();
        foreach (var icon in icons)
            panel.Children.Add(MakeCell(IconKeys.Glyph(icon.Code), icon.Name, Glyph(icon.Glyph, Brushes.White)));
        return panel;
    }

    // One square in the icon list. It can be reached with Tab and picked with Enter or Space, as well as clicked.
    private Border MakeCell(string key, string name, UIElement content)
    {
        var cell = new Border
        {
            Width = CellSize, Height = CellSize, Margin = new Thickness(0, 0, 6, 6), CornerRadius = new CornerRadius(8),
            BorderThickness = new Thickness(2), Cursor = Cursors.Hand, ToolTip = name, Child = content, Focusable = true,
        };
        AutomationProperties.SetName(cell, name);
        cell.MouseLeftButtonUp += (_, _) => Pick(key);
        cell.KeyDown += (_, e) =>
        {
            if (e.Key is not (Key.Enter or Key.Space)) return;

            Pick(key);
            e.Handled = true; // Enter here picks the icon; it must not also press OK
        };
        cells.Add((key, cell));
        return cell;
    }

    private void Pick(string key)
    {
        pickedIcon = key;
        Refresh();
    }

    private void OnFilterChanged(object sender, TextChangedEventArgs e)
    {
        if (!isReady) return;

        // Searching replaces the sections with whatever matches by name, across the whole font.
        var query = FilterBox.Text.Trim();
        cells.RemoveAll(entry => resultCells.Contains(entry.Cell));
        resultCells.Clear();
        ResultsPanel.Children.Clear();
        IconPanel.Visibility = query.Length == 0 ? Visibility.Visible : Visibility.Collapsed;
        ResultsPanel.Visibility = query.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        if (query.Length == 0) return;

        var found = FluentIcons.Search(query, MaxSearchResults);
        if (found.Count == 0)
        {
            ResultsPanel.Children.Add(new TextBlock
            {
                Text = "No icon is named that. Try a simpler word, such as folder, music or battery.",
                Style = (Style)FindResource("DialogHintText"),
            });
            return;
        }

        var grid = IconGrid(found);
        resultCells.AddRange(grid.Children.Cast<Border>());
        ResultsPanel.Children.Add(grid);
        Refresh();
    }

    // ------------------------------------------------------------------------------------------------ tabs

    private void OnTabChanged(object sender, RoutedEventArgs e)
    {
        if (!isReady && IconsView is null) return;

        IconsView.Visibility = TabIcons.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        ImageView.Visibility = TabImage.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
        TextView.Visibility = TabText.IsChecked == true ? Visibility.Visible : Visibility.Collapsed;
    }

    private void OnBrowsePicture(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog
        {
            Title = "Choose a picture", CheckFileExists = true,
            Filter = "Pictures (*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico)|*.png;*.jpg;*.jpeg;*.gif;*.bmp;*.ico|All files (*.*)|*.*",
        };
        if (dialog.ShowDialog(this) != true) return;

        if (IconImages.Load(dialog.FileName) is null)
        {
            ShowPictureProblem("That file isn't a picture Windows can read. Try a PNG, JPG, GIF, BMP or ICO file.");
            return;
        }

        PictureHint.Text = "A PNG, JPG, GIF, BMP or ICO file. A square picture with a transparent background looks best.";
        PictureHint.Foreground = (Brush)FindResource("DialogHint");
        Pick(IconKeys.ImagePrefix + dialog.FileName); // the full path for now; it is copied in when OK is pressed
    }

    private void ShowPictureProblem(string problem)
    {
        PictureHint.Text = problem;
        PictureHint.Foreground = (Brush)FindResource("DialogProblem");
        TabImage.IsChecked = true;
    }

    // The emoji in sections; choosing one puts it in the box (replacing what was there), which makes it the icon.
    private void BuildEmojiPicker()
    {
        foreach (var (name, emoji) in EmojiSets.Sections)
        {
            EmojiPanel.Children.Add(new TextBlock
            {
                Text = name, Foreground = (Brush)FindResource("DialogHint"), FontSize = 11, Margin = new Thickness(0, 10, 0, 6),
            });

            var panel = new WrapPanel();
            foreach (var one in emoji)
            {
                var cell = new Border
                {
                    Width = 40, Height = 40, Margin = new Thickness(0, 0, 4, 4), CornerRadius = new CornerRadius(8),
                    Background = CellRest, Cursor = Cursors.Hand, Focusable = true,
                    Child = new TextBlock
                    {
                        Text = one, FontFamily = new FontFamily("Segoe UI Emoji"), FontSize = 20, Foreground = Brushes.White,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                    },
                };
                AutomationProperties.SetName(cell, $"Emoji {one}");
                cell.MouseLeftButtonUp += (_, _) => LettersBox.Text = one;
                cell.KeyDown += (_, e) =>
                {
                    if (e.Key is not (Key.Enter or Key.Space)) return;

                    LettersBox.Text = one;
                    e.Handled = true; // Enter here picks the emoji; it must not also press OK
                };
                panel.Children.Add(cell);
            }
            EmojiPanel.Children.Add(panel);
        }
    }

    private void OnLettersChanged(object sender, TextChangedEventArgs e)
    {
        if (!isReady || isTrimmingLetters) return;

        var typed = IconKeys.FirstElements(LettersBox.Text);
        if (typed != LettersBox.Text.Trim())
        {
            isTrimmingLetters = true; // cut to three characters; this change must not run the handler again
            LettersBox.Text = typed;
            LettersBox.CaretIndex = typed.Length;
            isTrimmingLetters = false;
        }

        if (typed.Length > 0) pickedIcon = IconKeys.TextPrefix + typed;
        else if (IconKeys.IsText(pickedIcon)) pickedIcon = ShortcutIcons.ItemIcon;
        Refresh();
    }

    // ------------------------------------------------------------------------------------------------ state

    // Brings everything on show up to date with what has been typed and picked: the checks on the target, the item's
    // own icon in the first cell, which cell is ringed, the preview, and whether OK can be pressed.
    private void Refresh()
    {
        if (!isReady) return;

        var target = TargetBox.Text.Trim();
        var isOpenable = ShortcutTarget.IsOpenable(target);

        if (target.Length > 0 && !isOpenable)
        {
            TargetHint.Text = "That path doesn't exist. Check the spelling, or use File… or Folder… to pick it.";
            TargetHint.Foreground = (Brush)FindResource("DialogProblem");
        }
        else
        {
            TargetHint.Text = "A folder, file or program, a web address, or a Windows location such as shell:Personal.";
            TargetHint.Foreground = (Brush)FindResource("DialogHint");
        }

        // The first cell shows what the item's own icon looks like; with no such icon it falls back to the folder picture.
        itemImage.Source = ShortcutTarget.ItemIcon(target);
        var hasItemIcon = itemImage.Source is not null;
        itemImage.Visibility = hasItemIcon ? Visibility.Visible : Visibility.Collapsed;
        itemFallback.Visibility = hasItemIcon ? Visibility.Collapsed : Visibility.Visible;

        ShowPickedGlyphUpFront();
        foreach (var (key, cell) in cells)
        {
            var isPicked = key == pickedIcon;
            cell.Background = isPicked ? CellPicked : CellRest;
            cell.BorderBrush = isPicked ? PickedBorder : Brushes.Transparent;
        }

        PictureBox.Source = IconKeys.IsImage(pickedIcon) ? IconImages.Load(pickedIcon) : null;
        ShowPreview(target);
        OkButton.IsEnabled = isOpenable; // a label is optional: without one the button shows just its icon
    }

    // An icon found by search isn't one of the usual cells, so once picked it gets a cell of its own beside the item's
    // icon; that way the choice stays visible (and ringed) after the search is cleared or the dialog is reopened.
    private void ShowPickedGlyphUpFront()
    {
        var wanted = pickedIcon.StartsWith(IconKeys.GlyphPrefix, StringComparison.Ordinal) ? pickedIcon : null;
        if (wanted == extraKey) return;

        if (extraCell is { } old)
        {
            ItemIconPanel.Children.Remove(old);
            cells.RemoveAll(entry => entry.Cell == old);
        }

        extraKey = wanted;
        extraCell = wanted is null
            ? null
            : MakeCell(wanted, "The icon you picked", Glyph(IconFaces.GlyphOf(wanted), Brushes.White));
        if (extraCell is not null) ItemIconPanel.Children.Add(extraCell);
    }

    // The button as it will look: its colour, and a glyph, letters or picture on its disc.
    private void ShowPreview(string target)
    {
        var entry = new ShortcutEntry(id, LabelBox.Text, target, pickedIcon, colors.Picked, pickedBackground);
        var face = IconFaces.For(entry);
        RoundButton.Paint(PreviewDisc, entry, face, TilePalette.Find(colors.Picked));
        ShowBackgroundChoice(entry, face);

        PreviewImage.Source = face.Image;
        PreviewImage.Visibility = face.Image is null ? Visibility.Collapsed : Visibility.Visible;
        PreviewText.Visibility = face.Image is null ? Visibility.Visible : Visibility.Collapsed;
        PreviewText.Text = face.Text;
        PreviewText.FontFamily = face.Font;
        PreviewText.FontSize = face.FontSize;
        PreviewText.FontWeight = face.Weight;
    }

    // The choice of what a picture sits on is offered only while there is a picture, and shows the one in effect.
    private void ShowBackgroundChoice(ShortcutEntry entry, IconFace face)
    {
        BackgroundRow.Visibility = face.IsPicture ? Visibility.Visible : Visibility.Collapsed;

        isSyncingBackground = true; // setting the radio buttons here is not the user choosing
        var effective = IconBackgrounds.For(entry);
        BgPlate.IsChecked = effective == IconBackgrounds.Plate;
        BgColor.IsChecked = effective == IconBackgrounds.Color;
        BgNone.IsChecked = effective == IconBackgrounds.None;
        isSyncingBackground = false;
    }

    private void OnBackgroundChosen(object sender, RoutedEventArgs e)
    {
        if (!isReady || isSyncingBackground) return;

        pickedBackground = sender == BgPlate ? IconBackgrounds.Plate
            : sender == BgNone ? IconBackgrounds.None
            : IconBackgrounds.Color;
        Refresh();
    }

    private void OnChanged(object sender, TextChangedEventArgs e) => Refresh();

    private void OnBrowseFile(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFileDialog { Title = "Choose a file or program", CheckFileExists = true };
        if (dialog.ShowDialog(this) == true) Choose(dialog.FileName);
    }

    private void OnBrowseFolder(object sender, RoutedEventArgs e)
    {
        var dialog = new OpenFolderDialog { Title = "Choose a folder" };
        if (dialog.ShowDialog(this) == true) Choose(dialog.FolderName);
    }

    // A path picked with Browse goes in the target box, and names the button if it has no name yet.
    private void Choose(string path)
    {
        TargetBox.Text = path;
        if (LabelBox.Text.Trim().Length == 0)
        {
            LabelBox.Text = Path.GetFileNameWithoutExtension(path.TrimEnd('\\', '/')) is { Length: > 0 } name
                ? name
                : path;
        }
    }

    // A picture chosen in this dialog is still where it was found. It is copied into the settings folder now, so the
    // button doesn't depend on the original; if that fails, the dialog stays open and says why.
    private void OnOk(object sender, RoutedEventArgs e)
    {
        resultIcon = pickedIcon;
        if (IconKeys.IsImage(pickedIcon) && Path.IsPathRooted(pickedIcon[IconKeys.ImagePrefix.Length..]))
        {
            var imported = IconImages.Import(pickedIcon[IconKeys.ImagePrefix.Length..], out var problem);
            if (imported is null)
            {
                ShowPictureProblem(problem ?? "The picture couldn't be used.");
                return;
            }
            resultIcon = imported;
        }
        DialogResult = true;
    }
}
