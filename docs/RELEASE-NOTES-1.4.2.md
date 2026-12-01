# FlowDesk 1.4.2

New workspaces start in the layout editor, with an app panel you can drag from. Also: OpenCode Go as an AI
provider, AI follow-ups you can read while they stream, and pages that stay centred on wide windows.

**Install or upgrade:** run `FlowDesk-1.4.2-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.2/GETTING-STARTED.md) for SmartScreen guidance.

## New

- **New workspace opens the layout editor.** Choose Full, Halves, Thirds, Main + side or Grid for each monitor,
  then add apps. No app list to go through first.
- **Add apps panel** beside the layout: installed apps and windows that are open now, with search. Drag an app onto
  a zone, or select it and press Enter to choose a zone from a menu.
- **Click a workspace card**, or its new **Edit layout** button, to open the layout editor.
- **OpenCode Go** is its own AI provider, with its own key and model (default `deepseek-v4.1-flash`).

## Fixed

- An **AI follow-up answer stays at the top** of the palette while it streams, so you can read it from the start.
  Scrolling with the mouse wheel stops the automatic scroll.
- **Wide and maximized windows:** page content is centred again. Before, it moved to the right, and the workspace
  page cut off **Open workspace** and the app panel.

## Known limits

- Exact open browser tabs are not restored; website items reopen their links.
- One window across desktops needs FlowDesk running. If FlowDesk is closed unexpectedly, its own pin stays on the
  window until FlowDesk starts again.
- Windows running as administrator may not be moved.
