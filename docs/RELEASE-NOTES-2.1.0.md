# FlowDesk 2.1.0

Give the AI your own standing instructions, and a small memory leak is gone.

**Install or upgrade:** run `FlowDesk-2.1.0-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v2.1.0/GETTING-STARTED.md) for SmartScreen guidance.

## Added

- **Agent instructions:** put a short Markdown file at `%LOCALAPPDATA%\FlowDesk\agent.md`, and AI answers and chats follow it with any provider. About 1,000 characters is a good length. Changes apply to the next new chat; no restart needed.
- **Desktop shortcut log:** FlowDesk writes the desktop number shortcuts (Alt+1 to Alt+9) and their result to a small log on your PC, `%LOCALAPPDATA%\FlowDesk\logs\desktop-hotkeys.log`, to help explain a shortcut that sometimes does nothing. It is never sent anywhere.

## Fixed

- FlowDesk no longer updates its tray icon and tray menu every second when nothing changed. This stops a small, slow memory leak while it runs in the background.
- The AI settings undo reminder no longer appears in the status bar on every start. **Undo AI settings changes** in the palette still works.
