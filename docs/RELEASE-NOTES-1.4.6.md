# FlowDesk 1.4.6

Switching between workspaces is more reliable, and moving apps in the editor feels natural.

**Install or upgrade:** run `FlowDesk-1.4.6-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.6/GETTING-STARTED.md) for SmartScreen guidance.

## Fixed

- **Switching back brings your apps back.** After switching to another workspace and back, or clicking **Put back**,
  apps you had minimized come back up in their place. Keep up to date no longer saves a short minimize as the way an
  app starts. Only an app set to **Start minimized** in the editor stays minimized.
- **Tray apps come back.** Discord, Slack and other apps you closed with X (they keep running in the tray) show again
  when you open or switch back to their workspace.
- **Each workspace keeps its own windows.** Opening a workspace no longer takes another workspace's window of the same
  program when the two start it differently (for example VS Code on two folders). One shared app, such as one
  Discord in both workspaces, still moves with you.
- **Add apps list:** open File Explorer folders show as **Open now**, and a window on another desktop says
  **Open on Desktop 3**.

## Changed

- **Moving apps in the editor:** drop an app on a taken zone and the two swap; drop it on its own zone and nothing
  changes. Dragging an app to the tray keeps its position. Changing a layout sends each app to the nearest free zone.
  Zone and tray apps can be dragged with the mouse again.
- **Window sizes stay real:** minimized or maximized windows open straight at their place instead of jumping. On
  another monitor or resolution, a floating window keeps its size; only snapped sides stretch. A window bigger than
  its zone stays on its monitor.
- **Put back:** clicking the active workspace again puts its windows back into the saved layout.
- **Apps without a zone** show **More options** and a visible **Remove** button. The **New window** bar only shows
  when **Ask about new windows** is on for a workspace.

## Known limits

- An app that allows only one window, started with different arguments in two workspaces, can take a few seconds
  longer to switch: FlowDesk starts it first and then uses its one window.
