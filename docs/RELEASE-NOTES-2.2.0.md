# FlowDesk 2.2.0

A shorter Settings page, daily backups of your workspaces, and a clean Exit.

**Install or upgrade:** run `FlowDesk-2.2.0-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v2.2.0/GETTING-STARTED.md) for SmartScreen guidance.

## Added

- **Find a setting:** a search box on the Settings page jumps straight to any setting.
- **Workspace backups:** FlowDesk keeps your workspaces as they were before the first change of each day, for the last 7 days you changed them. They are in the `backups` folder of the data folder.

## Changed

- **Simpler Settings:** the first screen shows only everyday settings. Window shortcuts, the command palette, AI answers and clipboard history each have their own screen. Everything else, including app placement rules, is under **More settings**.
- FlowDesk does much less work in the background while you are not using it.

## Fixed

- **Exit crash:** **Exit** in the tray menu saved your data, but then crashed at the very last step. It now closes cleanly.
- **Window sizes:** saving your open windows keeps their size. Before, a quarter-size window could come back as half the screen.
- **Clipboard history** keeps copied pictures from Print Screen and most apps.
- **Palette:** Enter no longer searches the web when a matching file arrives a moment later, and recent files no longer go missing at random.
- **Window shortcuts:** Alt+Shift+arrow picks the window in line with the active one first, and screen overlays of other apps no longer get in the way.
- **Focus history:** a damaged file no longer replaces its own backup.
- **Keyboard and Narrator:** the tour works from the keyboard from start to finish, switches in Settings keep the focus, and Narrator reads workspace colours by name.

The full list is in the [changelog](https://github.com/kiraa000/FlowDesk/blob/v2.2.0/CHANGELOG.md).
