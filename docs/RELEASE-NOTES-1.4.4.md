# FlowDesk 1.4.4

Focus can block websites and shows your focus history, workspaces can open when you dock, and apps can always open
in the same spot.

**Install or upgrade:** run `FlowDesk-1.4.4-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.4/GETTING-STARTED.md) for SmartScreen guidance.

## New

- **Block websites during Focus.** Add sites under **Blocked websites** on the Focus page. In Chrome, Edge, Brave,
  Vivaldi, Opera and Firefox, a tab on a blocked site closes and a notification says why. Normal mode offers
  **Allow 5 minutes**; Strict mode never allows the site. Typing in the address bar never closes a tab.
- **Your focus card.** Focused minutes today and this week, a streak of days with a finished session, blocked
  attempts today, and a seven-day bar row.
- **Open a workspace when you dock.** Turn on **Open when these monitors connect** for a workspace. When that set of
  monitors connects, FlowDesk waits a few seconds and opens it; a notification lets you cancel. Game mode skips it.
- **App placement rules** (Workspaces page): send an app to the same monitor and zone every time it opens, for
  example the right half of monitor 2. **Apply now** moves its open windows straight away.
- **Choose where the palette opens:** active monitor, main monitor, or the monitor with the mouse pointer
  (Settings > **Show the palette on**).
- **Preview a file from the palette:** select a file result and press **Ctrl+Y** to open it in Quick Look before
  you open it. Ctrl+Y or Esc closes the preview.
- **Keep a window on top** with **Alt+Shift+T** (press again to stop); the window gets an amber frame.
- **Open a workspace by number** with **Ctrl+Alt+1** to **Ctrl+Alt+9**, in the order of the Workspaces page.
- **Shortcut sheet:** press **Alt+Shift+K**, or type **keys** in the palette, to see and search every shortcut.
- **Focus breaks:** turn on **Take a 5-minute break after each session**, and FlowDesk reminds you when the break
  is over.
- **Start apps later:** on Calm Windows, tick **1 min later** on a startup app and FlowDesk opens it one minute
  after you sign in. Needs **Start with Windows**.

## Changed

- **Directional focus** (Alt+Shift+W/A/S/D or arrows) picks the nearest window by its edges in that direction. The
  Hotkeys page shows each direction once, with both key sets.
- Long shortcut names on the Hotkeys page are shorter, with details on a second line, so nothing is cut off.
- Startup apps on Calm Windows show the app's real name and icon instead of the raw registry or shortcut name.

## Fixed

- On the Focus page, the app lists no longer touch the left edge, and **Blocked apps** has a description line.
- On Calm Windows, the On/Off switches of startup apps are no longer cut off at the right edge.

## Known limits

- Website blocking reads the browser's address bar, so it works only in the browsers listed above, and only for
  the tab in front.
- With Windows **Do not disturb** on, Focus notifications go to the notification center without a banner.
- Placement rules skip dialog-style windows (for example Character Map) and windows that run as administrator.
- Exact open browser tabs are not restored; website items reopen their links.
