# Folder Tiles

A phone-style home screen for the Windows 11 desktop. Folders become frosted-glass tiles that sit on the desktop layer
(over the wallpaper, under every app), with an app drawer, round shortcut buttons, a notification bell and a Recycle Bin
button.

Built with .NET 9 and WPF.

## Features

- **Folder tiles** on the desktop: drag files in and out, rename, recolour, set transparency, pin a tile open to show its
  contents, align and tidy tiles (with undo).
- **App drawer** (Ctrl+Alt+A): every installed app in pages, with search, drag-to-reorder, a pinned row, and removal
  with undo.
- **Round buttons** you can drag, recolour and relabel: All apps, Notifications, Recycle Bin, plus your own shortcut
  buttons that open any folder, file, program, web address or Windows location. Icons can come from the full Windows
  icon font (searchable), a picture, or letters or an emoji.
- **Keyboard access** (Ctrl+Alt+B): a searchable list of every button and tile.
- Dark, consistent dialogs and menus; friendly error messages; undo for removals.

## Requirements

Windows 11 (build 19041 or later) on x64. The installer is self-contained, so the .NET runtime isn't needed.

## Build

```powershell
dotnet build -c Release
```

To build the installer (needs [Inno Setup 6](https://jrsoftware.org/isinfo.php)):

```powershell
installer\build.ps1
```

The setup program is written to `installer\Output\`.

## Where your data lives

Layout and settings are kept in `Documents\Folder Tiles Settings` (`layout.json`, `settings.json`, and an `icons` folder
for pictures chosen for buttons), so reinstalling or updating keeps your tiles and buttons.

## Notes

- Windows may show a SmartScreen warning for the installer, because it isn't code-signed.
- Emoji icons are drawn in a single colour (WPF can't render colour emoji).
