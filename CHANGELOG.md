# Changelog

Notable changes to FlowDesk, written for users. This file follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [2.2.1] - 2026-12-23

### Fixed
- A rare crash in the command palette when another key was pressed while **Enter** was still starting a program.

## [2.2.0] - 2026-12-22

### Added
- **Find a setting:** a search box on the Settings page jumps straight to any setting.
- **Workspace backups:** FlowDesk keeps your workspaces as they were before the first change of each day, for the last 7 days you changed them, in the `backups` folder of the data folder.

### Changed
- **Simpler Settings:** the first screen shows only everyday settings. Window shortcuts, the command palette, AI answers and clipboard history each have their own screen. Quick Look, hot corners, game mode, snippets, custom commands, backup and other extras are under **More settings**.
- **App placement rules** moved from the Workspaces page to Settings > **More settings**.
- FlowDesk does much less work in the background while you are not using it.

### Fixed
- **Exit** in the tray menu closes FlowDesk cleanly. It saved your data, but then crashed at the very last step.
- Saving your open windows keeps their size. A window joins a layout zone only when it already fills most of it (80%); before, a quarter-size window could come back as half the screen.
- A damaged focus history file no longer replaces its own backup. FlowDesk loads the last good copy.
- Recent files no longer go missing from the palette at random.
- Pressing Enter in the palette no longer searches the web when a matching file arrives a moment later.
- Typing after `help` in the palette starts a new search, and "sound settings" finds the Windows Settings page.
- The tour points at the right row in Settings and works with the keyboard from start to finish.
- The workspace editor opens on the first desktop that has an app.
- Narrator reads workspace colours by name.
- Clipboard history keeps copied pictures from Print Screen and most apps; it ignored them before.
- **Alt+Shift+arrow** focus picks the window in line with the active one first. Up and Down could jump to a tall window on the other monitor.
- Screen overlays of other apps no longer stop **Alt+Ctrl+arrow** resizing or get picked by **Alt+Q** and the focus shortcuts.
- Turning a main switch in Settings on or off keeps the keyboard focus on it.
- The Hotkeys filter also finds keys typed with spaces, such as "Alt + F".
- The clipboard history card in Settings says correctly whether the history is kept after FlowDesk exits.
- **New workspace** keeps its colour in every state, and a workspace you left no longer says "changes pending".

## [2.1.0] - 2026-12-21

### Added
- **Agent instructions:** put a short Markdown file (about 1,000 characters) at `%LOCALAPPDATA%\FlowDesk\agent.md`. FlowDesk puts it first in the system prompt of AI answers and chats with any provider, read once per chat, so the provider's prompt cache keeps working. Edit the file and the next new chat uses it; no restart needed.
- **Desktop shortcut log:** the desktop number shortcuts and their result go to a small local log, `%LOCALAPPDATA%\FlowDesk\logs\desktop-hotkeys.log`, to explain a shortcut that sometimes does nothing. It stays on your PC.

### Fixed
- The AI settings undo reminder no longer appears in the status bar on every start. **Undo AI settings changes** in the palette still restores the previous Windows settings, including after a restart.
- FlowDesk no longer updates its tray icon and tray menu every second when nothing changed. This stops a small, slow memory leak while it runs in the background.

## [2.0.2] - 2026-12-14

### Fixed
- The **Arrange open windows** dialog always starts on **Close**, so pressing Enter right after it opens no longer moves your windows.
- **Advanced mode** confirmations always start on **Cancel**.

## [2.0.1] - 2026-12-14

### Fixed
- The **Arrange open windows** dialog shows its title once, not twice.

## [2.0.0] - 2026-12-14

One update that replaces 1.4.8 to 1.4.14.

### New
- **AI on selected text.** Select text in any app, open the palette and choose **Rewrite selection**, **Fix spelling and grammar**, **Make shorter**, **Make more formal**, **Translate selection to…**, **Explain selection** or **Summarise selection**. You see what will be sent first; a second Enter sends. **Replace selection** puts the result back in place, and your clipboard is restored.
- **Your own AI commands.** Settings has a new **AI commands** list: save a prompt with `{selection}`, `{clipboard}` or `{query}`, choose to show, replace or copy the result, and find it by name or keyword in the palette. Four editable examples are included.
- **Answer actions.** AI answers can be pasted into the app you came from, code blocks can be copied on their own, and an answer can be saved as a snippet.
- **More AI actions.** Palette AI can now snap an app window, move it to another monitor, bring it to the front, minimize other windows, save your open windows as a new workspace, start Focus with blocked apps, and set timers and reminders. Every plan is shown first and runs only after you press Enter.
- **Timers and reminders.** Type `timer 10m tea` or `remind 17:00 call mom`. A Windows notification comes at the time, with **Snooze 5 min**. `timers` and `reminders` list and cancel them.
- **Find files with AI.** Type `find: pdf files from last week`. Only your words go to the AI; the search runs on your PC and shows what it searched for.
- **Attachments.** Attach text files, images and (where the provider supports it) PDFs to an AI question with **Attach file**, Ctrl+O, drag and drop or Ctrl+V.
- **Recent chats.** AI conversations are saved on this PC, encrypted, and listed as **Recent chats**. Open one to read it again or continue it. Turn saving off or clear everything in AI settings.
- **Find files by what they say.** `find:` also searches the text inside your files. Type `find: the essay where I mentioned Morocco` and FlowDesk looks for documents whose name or text mentions Morocco. It uses the Windows Search index when it is on. Without it, FlowDesk reads your Word, OpenDocument, PowerPoint, Excel, text and PDF files in Documents, Desktop, Downloads and OneDrive only while you search, and writes nothing to disk. Scanned PDFs without a text layer are not matched.
- **Search remembers your pick.** The result you choose for a search comes first the next time you type the same text, or a shorter or slightly mistyped version of it. Your aliases still come first.
- **Typo-tolerant search.** The palette finds apps, settings and commands even with a wrong, missing, extra or swapped letter, for example `dispaly` finds Display. Exact matches always rank higher.
- **Typo-tolerant file search.** When few files match exactly, file search also shows names one typo away, below the exact hits. Recent files accept small typos too.
- **Clear search memory.** Settings > Command palette options has a new **Search memory** card. **Clear memory** forgets the results the palette remembered for your searches. How often you use a result still counts, and run history is kept.

### Fixed
- **Reopen my last tabs is back.** Choose it for each browser in a workspace. Browsers you add by hand still start with a blank window unless you turn it on.
- **Arrange open windows** tells you to close the open dialog first instead of failing, and follows the FlowDesk theme.
- Asking the AI for a solid background colour works when a picture is showing, even if the colour was already stored. Undo brings the picture back.
- Workspaces with zones no longer report a failed placement on the first desktop when desktop switching is unavailable.
- Keyboard focus returns to the workspace you opened.
- Everything file search skips the Recycle Bin itself, so deleted files no longer take places in the result list.
- Files in the Recycle Bin no longer show up in palette file search, AI file finding or recent files.
- **End process** is no longer offered for File Explorer windows, and FlowDesk refuses to end Windows Explorer, because that would also close the taskbar and desktop.
- **End process** no longer refuses a normal app by mistake around daylight-saving changes.
- Image and PDF attachments now work with newer Claude models (Opus 5, Fable, Haiku 5) and GPT-5.x models.
- A missed timer without a name now says "Timer finished" in its notification.
- **Replace selection** and **Paste into app** fall back to Copy when the app did not take the text, and never overwrite something you copied in the meantime.
- Reminders keep the right time across daylight-saving changes. A timer or reminder whose notification cannot be shown is kept as missed instead of lost.
- Long selected-text questions are saved to Recent chats, and one damaged record no longer clears the whole history.
- Importing settings no longer turns **Save AI conversations** back on.
- AI actions never control administrator windows, even when FlowDesk runs as administrator.

### Removed
- The **FlowPlus** preview page. It was a demo: nothing was for sale and no feature depended on it.

## [1.4.7] - 2026-12-01

### Fixed
- **AI settings changes apply again.** Asking the palette for a setting change (for example "change to light mode") showed a plan, but pressing Enter only said **Stopped** and asked you to undo first. A pointer size or style change could fail even though Windows had applied it, and its saved Undo could never finish, so every later change was refused. Pointer changes now apply, and **Undo AI settings changes** clears.
- **You can make more than one AI settings change.** After one change applied, the next one (light mode, then dark mode) was refused until you used Undo. A new change now joins the saved Undo, and **Undo AI settings changes** still returns to your settings from before the first AI change.


## [1.4.6] - 2026-12-01

### Fixed
- **Switching back brings your apps back.** After A -> B -> A, or **Put back**, apps you had minimized come back up in their place. Keep up to date no longer saves a short minimize as the way an app starts. Only an app set to **Start minimized** in the editor stays minimized.
- **Tray apps come back.** Discord, Slack and other apps you closed with X (they keep running in the tray) now show again when you open or switch back to their workspace, instead of staying hidden.
- **Each workspace keeps its own windows.** Opening a workspace no longer takes another workspace's window of the same program when the two start it differently (for example VS Code on two folders). One shared app, such as one Discord in both workspaces, still moves with you.
- **Add apps list:** open File Explorer folders now show as **Open now**, and a window on another desktop says **Open on Desktop 3** instead of **Open now**.

### Changed
- **Moving apps in the editor feels natural.** Drop an app on a taken zone and the two swap places; drop it on its own zone and nothing changes. Dragging an app to the tray keeps its position. Changing a layout sends each app to the nearest free zone. Zone and tray apps can be dragged with the mouse again.
- **Window sizes stay real.** Minimized or maximized windows open straight at their place instead of jumping. On another monitor or resolution, a floating window keeps its size; only snapped sides stretch. A window bigger than its zone stays on its monitor.
- **Put back:** clicking the active workspace again puts its windows back into the saved layout.
- **Apps without a zone** (the tray) show **More options** and a visible **Remove** button. The **New window** bar only shows when you turn on **Ask about new windows** for a workspace, so new windows are no longer added by accident.

## [1.4.5] - 2026-12-01

### New
- **AI web search with Anthropic and OpenAI.** Turn on **Search the web** in AI settings and Claude models (Anthropic) or OpenAI's own API (api.openai.com) look things up before they answer, show **Searching the web…** while they search, and list their **Sources**. DeepSeek search works as before.

### Known limits
- OpenCode Go does not offer web search: it accepts the search request but answers without searching, so FlowDesk hides the switch for it. Other OpenAI-compatible servers and OpenRouter do not search either.

## [1.4.4] - 2026-12-01

### New
- **Block websites during Focus.** Add sites under **Blocked websites** on the Focus page. In Chrome, Edge, Brave, Vivaldi, Opera and Firefox, a tab on a blocked site closes and a notification says why. In Normal mode, **Allow 5 minutes** lets the site through for a while; Strict mode never allows it. Typing in the address bar never closes a tab.
- **Your focus card** on the Focus page: focused minutes today and this week, a streak of days with a finished session, blocked attempts today, and a seven-day bar row.
- **Open a workspace when you dock.** Turn on **Open when these monitors connect** for a workspace, and FlowDesk opens it a few seconds after that set of monitors connects. A notification lets you cancel; game mode skips it.
- **App placement rules** on the Workspaces page: send an app to the same monitor and zone (for example the right half of monitor 2) every time it opens. **Apply now** moves its open windows straight away.
- **Choose where the palette opens:** active monitor, main monitor, or the monitor with the mouse pointer (Settings > **Show the palette on**).
- **Preview a file from the palette:** select a file result and press **Ctrl+Y** to see it in Quick Look before you open it. Ctrl+Y or Esc closes the preview.
- **Keep a window on top** with **Alt+Shift+T** (press again to stop). The window gets an amber frame while it stays on top.
- **Open a workspace by number** with **Ctrl+Alt+1** to **Ctrl+Alt+9**, in the order of the Workspaces page.
- **Shortcut sheet:** press **Alt+Shift+K**, or type **keys** in the palette, to see and search every FlowDesk shortcut.
- **Focus breaks:** turn on **Take a 5-minute break after each session** on the Focus page, and FlowDesk reminds you when the break is over.
- **Start apps later:** on Calm Windows, tick **1 min later** on a startup app and FlowDesk opens it one minute after you sign in, so your PC is ready sooner. Needs **Start with Windows**.

### Changed
- **Focus the window above / left / below / right** (Alt+Shift+W/A/S/D or arrows) now picks the nearest window by its edges in that direction. The Hotkeys page shows each direction once, with both key sets.
- Long shortcut names on the Hotkeys page are shorter, with the details on a second line, so nothing is cut off.
- Startup apps on Calm Windows show the app's real name and icon (for example "Firefox" instead of "Mozilla-Firefox-308046B0AF4A39CB").

### Fixed
- On the Focus page, the blocked and allowed app lists no longer touch the left edge, and **Blocked apps** has a description line.
- On Calm Windows, the On/Off switches of startup apps are no longer cut off at the right edge.

## [1.4.3] - 2026-12-01

### New
- **AI answers can search the web** with DeepSeek. While it searches, the palette shows **Searching the web…**, and the answer ends with a **Sources** list of links. Turn it off with **Search the web** in AI settings (DeepSeek only). Safe actions and text actions never search.

### Fixed
- A Windows-key tap sometimes opened Start instead of the command palette, and then kept doing so until you locked the PC or restarted FlowDesk. Keys that other programs send while they type text no longer block the tap. Win taps from key remappers still open the palette.
- In dark mode, a thin light line no longer shows along the top edge of the FlowDesk window: the window frame now follows the app theme.
- **Run check-up** on the Calm Windows page now shows that it ran: the progress bar stays visible briefly and the page says **Checked just now**. Before, a click often looked like it did nothing.

## [1.4.2] - 2026-11-30

### New
- **New workspace** opens the layout editor straight away: choose a layout per monitor, then add apps.
- An **Add apps** panel sits beside the layout with installed apps and open windows. Drag an app onto a zone, or select it and press Enter to choose a zone from a menu.
- Click a workspace card, or its new **Edit layout** button, to open the layout editor.
- **OpenCode Go** is its own AI provider, with its own key and model (default `deepseek-v4.1-flash`).

### Fixed
- An AI follow-up answer stays at the top of the palette while it streams, so you no longer have to scroll up to read it. Scrolling with the mouse wheel stops the automatic scroll.
- On wide or maximized windows, page content is centred again. Before, it moved to the right, and the workspace page cut off **Open workspace** and the app panel.

## [1.4.1] - 2026-11-30

### Fixed
- Discord, Slack and other self-updating apps are recognized as the same app whether you added them from the app picker or saved them from an open window, so **One window across desktops** and window reuse work for both. Workspaces saved by 1.4.0 are updated when they load.
- The **Arguments** field of a self-updating app shows only the app's own arguments, and they reach the app correctly, including paths with spaces, quotes or a trailing backslash.
- Editing the workspace that is open now updates **One window across desktops** at once: new zones apply on the next desktop switch, and turning it on or off takes effect without reopening the workspace.
- A shared window that resizes itself after it starts is placed in its zone once more.
- Windows placed in a zone now fill it exactly, also when they start minimized, with no gap at the edges.
- **Undo** of an AI wallpaper change works after a solid-colour background.
- In pickers that allow several apps, pressing Down in the search box no longer clears the apps you already chose.
- Workspaces keep zones on desktops up to 20; one open still creates at most 8 new desktops.


## [1.4.0] - 2026-11-30

### New
- Visual workspace editor: page through desktops, choose Full, Halves, Thirds, Main + side or Grid per monitor, then place app windows in zones with drag and drop or the keyboard. Add several windows of the same app independently.
- One app picker everywhere you choose an app: installed apps with their icons (including Microsoft Store apps) and a list of windows that are open now, with search. **Browse for a program** stays as a fallback.
- One window across desktops: an app that keeps a single window (for example Discord) can sit in a different zone on each desktop of a workspace. FlowDesk moves the window to that desktop's zone when you switch, and minimizes it on desktops without a zone. A pin to all desktops that you set yourself is used and never removed.
- AI safe actions can change 22 per-user Windows settings (mouse, keyboard, theme and accent, taskbar and File Explorer). You see each change as old → new value before anything runs, and **Undo** restores the previous values, also after a restart.
- AI guides: for settings FlowDesk does not change itself (for example Night light), the AI opens the right Settings page and lists the steps.
- Optional PC summary for the AI: `machine.md` in FlowDesk's data folder holds Windows version, displays, CPU, RAM, GPU, default browser and installed Advanced tools (no names, accounts or file paths), plus your own notes. Turn it off in AI settings.
- Advanced page: Windhawk card, and **Open with FlowDesk** for each installed tool, which starts it quietly with FlowDesk when it is not running.
- Workspace zones adapt to display resolution. Missing monitors fold their apps onto connected monitors, with a note in the restore report. Missing desktops are created in order when Windows supports it.
- The palette AI keeps a short conversation: ask a follow-up after an answer. **New question** (Ctrl+N) starts over; closing the palette ends the conversation. Questions are still sent only when you press Enter.
- AI answers show headings, bullet and numbered lists, quotes, tables, links (http and https only) and dividers.
- Window shortcuts (snap, move, centre) also work on FlowDesk's own main window.
- Optional shortcut diagnostics (Shortcuts page, off by default): a small local log of missed shortcuts that you can attach to a bug report. It never records typed text or window titles.
- OpenCode Go works as an OpenAI-compatible provider (FlowDesk sends the session header it needs).

### Changed
- Layouts now live inside Workspaces. **Arrange open windows** is available on Workspaces and in the palette; the separate Layouts page and the Cascade preset are gone. Existing pixel-position workspaces are not migrated until you choose a layout.
- Focus Mode has two levels: Normal and Strict. Gentle is gone; sessions, workspaces and imports saved with Gentle now use Normal.
- AI settings: **Save AI settings** also saves a key you typed, and **Test** uses the typed key. The separate key Save button is gone.
- Discord, Slack and other self-updating apps start through their own launcher, like their Start menu shortcut.

### Fixed
- After Focus closed a blocked app such as Discord, pausing or ending the session left its window hidden and minimized, so the app seemed not to open. FlowDesk now restores the windows it minimized.
- Opening a workspace with a tray app that is already running (Discord) now brings its window back and places it, instead of "Opened, but its window was not found in time".
- Advanced page tool cards line up their text and links, and a tool that is not installed shows its own icon.
- The selected tile on the Layouts page keeps its caption in place.
- Changelog links for releases before 1.3.1 point to the FlowDesk-legacy repository.
- A palette request that starts with `do:` always goes to the AI and never opens a web search by mistake.
- Opening a second dialog while one is open no longer closes FlowDesk.

## [1.3.1] - 2026-11-29

### Security
- Icons never come from network or device paths. An imported pin could name an icon on a remote share, and showing it made Windows contact that host.

### Fixed
- AI questions that start with "Do ..." get a normal answer again. Safe actions now start with `do:`, `actions` or `safe actions`.
- If Windows removes only the keyboard (or only the mouse) hook, FlowDesk notices and reinstalls it, so shortcuts and text expansion come back.
- Pinned snippets show and work again. Tool, colour and emoji results can no longer be pinned or given an alias, and ghost pins saved by 1.3.0 are removed.
- One failed text expansion no longer turns text expansion off until restart; FlowDesk shows a short notice instead.
- FlowDesk starts even when its lock file cannot be created, instead of exiting with no window.
- Starting FlowDesk while it is closing now opens it once the old copy has exited, instead of doing nothing.
- A snippet whose {clipboard} text is too long shows the right message instead of "app or file missing".
- Settings export and import include snippets. Text expansion stays off until you turn it on on each PC.
- `sha256 hash hello` (and the other "<algorithm> hash" forms) hashes "hello", not "hash hello".
- "Copy file" is kept out of Windows clipboard history, like every other FlowDesk copy.
- An AI plan wrapped in a code block is accepted.

## [1.3.0] - 2026-11-29

### New
- Palette v3: window actions (switch, snap, move monitor/desktop, end process after confirmation), clipboard history with optional encrypted persistence, snippets and text expansion, colour and emoji tools, offline developer tools, a bounded shell output pane, pins and aliases.
- AI answer providers: Anthropic, OpenAI-compatible, OpenRouter and DeepSeek, each with its own model, endpoint and Windows Credential Manager key. AI text actions preview what will be sent and send only on a second Enter.
- AI safe actions plan only from a fixed allow-list, show every step, and run only after a fresh plain Enter. The plan request sends app, workspace and settings names to the provider so it can plan.
- App icons are resolved once and cached, so the palette and lists show real icons without starting apps.

### Improved
- Workspace matching prefers the saved monitor and placement for same-title windows, and a reused window has one owner.
- Workspace restore removes a desktop it created when nothing ended up on it; saved positions replace a stale session snapshot at the next open.
- Advanced detection and retry failures show on every tool card; import previews describe network custom commands truthfully.
- Palette confirmations, AI streaming, pins, aliases and settings transfer are bounded and easier to cancel.

### Fixed
- Same-title windows no longer swap between workspaces (issue #17), and one FlowDesk runs per data folder across exe paths (issue #1). Contributed by JianHua-Deng (#20, #21).
- A bare Enter on the empty palette list no longer sleeps, hibernates, signs out, restarts or shuts down without a confirmation.
- A custom command argument like `"prefix {query}"` is no longer quoted a second time inside the quotes.
- A failed AI `open_settings` action is reported as failed instead of counted as succeeded.
- Smaller live-test fixes: HSL values print whole numbers, emoji rows stay below mixed results, consecutive AI list items stay in one block, default-browser launch failures are reported instead of crashing, and the end-process prompt is shorter.

### Privacy
- Safe actions send the names of your apps, workspaces and settings to the chosen AI provider so it can plan. AI text is sent only after the preview is confirmed. Clipboard history stays in memory unless you turn on encrypted persistence.

## [1.2.1] - 2026-11-22

### New
- FlowDesk checks for a new version once a day and shows **Install now / Release notes / Not now** when one is available (also in the tray menu). The update downloads only from this project's GitHub releases, is checked against its SHA256 checksum, installs silently and restarts FlowDesk. Nothing installs without your click. Turn it off with **Check for updates** in Settings > About.
- Alt+Ctrl+Left/Right/Up/Down move the active window's border and resize the windows that touch it, so snapped layouts keep fitting. **Resize touching windows together** in Settings > Window shortcuts is on by default and also applies to Alt+Shift+Wheel.
- Dragging a shared border with the mouse resizes the touching windows when you release the mouse button.

### Fixed
- After a shortcut that game mode blocks, the next Ctrl+Alt+G that turns game mode off was ignored and needed a second press. It now works on the first press.

### Privacy
- The daily version check is an anonymous request to the public GitHub releases API. It sends no user data and can be turned off.

## [1.2.0] - 2026-11-22

### New
- Command palette with modes for apps, windows, files, bookmarks, web search, calculations, unit conversions and time zones; Windows actions, custom commands and explicit run mode.
- Optional AI answers in the palette: questions are sent only on explicit submission, with securely stored keys and cancellable streaming.
- Quick Look previews for selected Explorer/desktop files, including images, PDF, media, text and folders; palette files can use the same preview window.
- Configurable hot corners with dwell and full-screen safeguards.
- Hotkeys page to view, enable and rebind shortcuts, with conflict checks and live status.
- Calm Windows: a Windows check-up and opt-in changes to suggestions and distractions, with a durable undo journal.
- Advanced page for optional tools, detection and consent-based installation.
- Workspace Contexts for audio output, Do Not Disturb and Focus preferences.
- Optional memory-only text clipboard history in the palette, with guarded paste-back.
- Settings export/import with preview, Add/Replace choices, backups and undo before the next change.
- Game mode suspends input features other than the command palette; toggle it with Ctrl+Alt+G and see on-screen status, or enable automatic full-screen detection.
- Tray actions to open a workspace or start a Focus session; Settings > About now links to release notes and updates.

### Improved
- Physical monitor identities and friendly display names make saved positions and monitor choices clearer.
- Undo workspace deletion, edit individual workspace items, start an empty workspace, and extend a Focus session by five minutes.
- Focus shows its expected finish time; Calm Windows shows when it last checked Windows.
- Settings are grouped by task, shortcut status is easier to read, and the eight-step tour covers newer features.
- Sign-in launches can stay in the tray; the tray menu follows the app theme.
- The navigation label is now **Calm Windows**. **Hotkeys** lists all shortcuts; **Window shortcuts** remains the separate feature switch, with an Open Hotkeys link when enabled.

### Fixed
- Stopped the Hotkeys page repeatedly raising unchanged row properties, which caused long-running memory growth.
- Fixed a display-enumeration startup failure that prevented window resume, game-mode checks, the first Windows check-up and the tour from running.
- Fixed nested Settings expanders crashing when opened, and improved tour target positioning and running-app picker rows.
- Hardened workspace switching, window identity and saved layout/show-state restoration, including apps that clamp restored rectangles.
- Improved dialog/shutdown race handling, shortcut hook cleanup and warnings, and the in-app fallback for Focus's Allow 5 minutes action.
- Bounded Quick Look PDF rendering and hardened corrupt-store recovery and settings import validation.
- Accumulated high-resolution wheel input correctly and limited workspace restore to creating at most one adjacent virtual desktop.

### Behaviour changes
- Clicking a palette result no longer confirms **Shut down**, **Restart**, **Sign out** or **Empty Recycle Bin**. Confirm with Enter instead.
- Import keeps this PC's local AI provider and endpoint. Import Undo expires after the first later change.
- If an unreadable data/settings file cannot be safely set aside, saving is disabled for that run with a warning rather than overwriting it.
- Imported workspace items with network/UNC or reparse-point paths are skipped with a warning.

[1.4.1]: https://github.com/kiraa000/FlowDesk/releases/tag/v1.4.1
[1.4.0]: https://github.com/kiraa000/FlowDesk/releases/tag/v1.4.0
[1.3.1]: https://github.com/kiraa000/FlowDesk/releases/tag/v1.3.1
[1.3.0]: https://github.com/kiraa000/FlowDesk-legacy/releases/tag/v1.3.0
[1.2.1]: https://github.com/kiraa000/FlowDesk-legacy/releases/tag/v1.2.1
[1.2.0]: https://github.com/kiraa000/FlowDesk-legacy/releases/tag/v1.2.0
