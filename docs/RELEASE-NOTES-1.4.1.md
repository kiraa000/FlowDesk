# FlowDesk 1.4.1

A bug-fix release for 1.4.0: self-updating apps, one window across desktops, zone placement and two small AI and
picker fixes.

**Install or upgrade:** run `FlowDesk-1.4.1-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.1/GETTING-STARTED.md) for SmartScreen guidance.

## Fixed

- **Discord, Slack and other self-updating apps** are the same app whether you added them from the app picker or
  saved them from an open window, so **One window across desktops** and window reuse work for both. Workspaces saved
  by 1.4.0 are updated when they load.
- The **Arguments** field of a self-updating app shows only the app's own arguments, and they now reach the app
  correctly, including paths with spaces, quotes or a trailing backslash.
- **Editing the open workspace** updates One window across desktops at once: new zones apply on the next desktop
  switch, and turning it on or off works without reopening the workspace.
- A shared window that resizes itself after it starts is placed in its zone once more.
- **Windows fill their zone exactly**, also when they start minimized. No more gap at the edges.
- **Undo** of an AI wallpaper change works after a solid-colour background.
- In pickers that allow several apps (Focus Mode), pressing Down in the search box keeps the apps you already chose.
- Workspaces keep zones on desktops up to 20; opening one still creates at most 8 new desktops.

## Known limits

- Exact open browser tabs are not restored; website items reopen their links.
- One window across desktops needs FlowDesk running. If FlowDesk is closed unexpectedly, its own pin stays on the
  window until FlowDesk starts again.
- Windows running as administrator may not be moved.
