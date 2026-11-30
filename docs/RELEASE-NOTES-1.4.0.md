# FlowDesk 1.4.0

A feature release: a visual workspace editor, one app picker, one window that follows you across desktops, and AI
actions that change Windows settings with Undo.

**Install or upgrade:** run `FlowDesk-1.4.0-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.0/GETTING-STARTED.md) for SmartScreen guidance.

## New

- **Workspace editor.** Page through desktops, choose Full, Halves, Thirds, Main + side or Grid for each monitor,
  then place apps in zones with drag and drop or the keyboard. Zones adapt to the display resolution; apps on a
  missing monitor move to a connected one, and missing desktops are created in order.
- **One app picker.** Everywhere you choose an app you get your installed apps with icons (Microsoft Store apps
  included) and the windows that are open now, with search. **Browse for a program** stays as a fallback.
- **One window across desktops.** Apps with a single window, such as Discord, can sit in a different zone on each
  desktop of a workspace. FlowDesk moves the window when you switch desktops and minimizes it where it has no zone.
  If you pinned the app to all desktops yourself, FlowDesk uses that pin and never removes it.
- **AI changes Windows settings, with Undo.** Type `do:` and a request, for example `do: make my mouse faster`.
  FlowDesk shows every change as old → new value; nothing runs until you press Enter, and **Undo** puts the previous
  values back, also after a restart. 22 per-user settings are supported (mouse, keyboard, theme and accent, taskbar,
  File Explorer).
- **AI guides.** For settings FlowDesk does not change itself, such as Night light, the AI opens the right Settings
  page and lists the steps.
- **PC summary for the AI** (`machine.md`, optional): Windows version, displays, CPU, RAM, GPU, default browser and
  installed tools, plus your own notes. No names, accounts or file paths. Turn it off in AI settings.
- **Advanced page:** a Windhawk card, and **Open with FlowDesk** for each installed tool to start it quietly with
  FlowDesk.
- The palette AI keeps a short conversation (**New question**, Ctrl+N, starts over), and answers show lists, tables
  and links.
- Window shortcuts also work on FlowDesk's own window; optional shortcut diagnostics help with bug reports.
- OpenCode Go works as an OpenAI-compatible AI provider.

## Changed

- Layouts now live inside Workspaces; **Arrange open windows** is on Workspaces and in the palette. Existing
  workspaces keep their exact positions until you choose a layout.
- Focus Mode has two levels, Normal and Strict. Gentle sessions and workspaces now use Normal.
- **Save AI settings** also saves a key you typed, and **Test** uses the typed key.
- Discord, Slack and other self-updating apps start through their own launcher.

## Fixed

- After Focus closed a blocked app such as Discord, ending the session left its window hidden. FlowDesk now
  restores the windows it minimized.
- Opening a workspace with a tray app that is already running (Discord) brings its window back and places it.
- A `do:` request always goes to the AI and never opens a web search by mistake.
- Opening a second dialog while one is open no longer closes FlowDesk.
- Advanced tool cards line up, in Dark and Light.

## Known limits

- Exact open browser tabs are not restored; website items reopen their links.
- One window across desktops needs FlowDesk running. If FlowDesk is closed unexpectedly, its own pin stays on the
  window until FlowDesk starts again.
- Windows running as administrator may not be moved.
