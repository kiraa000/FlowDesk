# Changelog

Notable changes to FlowDesk, written for users. This file follows [Keep a Changelog](https://keepachangelog.com/en/1.1.0/).

## [Unreleased]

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

[1.3.1]: https://github.com/kiraa000/FlowDesk/releases/tag/v1.3.1
[1.3.0]: https://github.com/kiraa000/FlowDesk/releases/tag/v1.3.0
[1.2.1]: https://github.com/kiraa000/FlowDesk/releases/tag/v1.2.1
[1.2.0]: https://github.com/kiraa000/FlowDesk/releases/tag/v1.2.0
