# FlowDesk

**Get back to work in one click.** FlowDesk remembers the apps, files, folders and websites you use for a task, and
where every window belongs. Click a workspace and it all comes back: on the right monitor, on the right desktop, at
the right size.

[Download for Windows 11](https://github.com/kiraa000/FlowDesk/releases/latest) ·
[Getting started](GETTING-STARTED.md) · [What is new](CHANGELOG.md)

## Why

Changing from studying to coding on Windows means opening the same apps and dragging the same windows, several
times a day. FlowDesk turns that into one action:

1. **Arrange** your windows the way you like them for one task.
2. **Save** them as a workspace, for example "Coding".
3. **Switch.** Open "Study" and your coding windows step aside. Go back, and they return exactly as you left them.

## The three things it does

- **Workspaces** bring back a whole task: apps, files, links, monitors and virtual desktops.
- **Window shortcuts** snap, move and focus windows from the keyboard, and jump between virtual desktops.
- **The command palette** (Win+Alt+Space) finds apps, windows, files, answers and actions from one box.

**Focus sessions** help you stay there: they close distracting apps and websites for 25, 50 or 90 minutes.

FlowDesk runs on your PC without an account or telemetry. AI answers are optional, use your own key, and send
nothing until you press Enter.

Built with C#, .NET 10 and WinUI 3. The installer needs no administrator rights. It is not code-signed yet, so
Windows may show a warning; [Getting started](GETTING-STARTED.md) explains what to do.

## Everything else

Most extras are off, or out of the way under Settings > **More settings**, until you want them.

<details>
<summary>Full feature list</summary>

- **Reviewed AI actions:** plan window snapping, monitor moves, focusing, minimizing other apps, saving open windows as a new workspace, timers and reminders. Review the plan, then press Enter to apply it once.
- **AI file finder:** use `find:` to turn a file request into a local Everything/Windows Search filter; file paths and results are never sent to AI.
- **Workspaces:** save what's open now, including windows on other virtual desktops and the desktop each one
  is on, edit items (apps, files, folders, website links), open a workspace and watch each window come back
  into place. Switching A -> B -> A returns A exactly as you left it.
- **Visual workspace editor:** page through desktops and see monitors in their real arrangement. Choose Full,
  Halves, Thirds, Main + side or Grid before placing apps. Add multiple windows of the same app, drag them into
  zones or use the keyboard. Missing monitors fold onto connected ones when you open the workspace.
- **Arrange open windows:** apply the same five presets immediately from Workspaces or the palette.
- **Focus:** 25 / 50 / 90 minute sessions with blocked and allowed apps. Normal (closes the
  app, "Allow 5 minutes" from the notification) or Strict (closes it every time). Blocked websites close their
  tab in Chrome, Edge, Brave, Vivaldi, Opera and Firefox. A **Your focus** card shows minutes, streak and blocked
  attempts. Keeps running in the tray.
- **Docking and app placement:** a workspace can open by itself when its monitors connect, and placement rules
  send an app to the same monitor zone every time it opens.
- **Onboarding tour:** eight teaching tips through workspaces, layouts, focus, the palette and Calm Windows. It opens on first run
  and can be replayed from Settings; Back, Next, Skip and Escape work throughout.
- **Settings:** system/light/dark theme, minimize on switch, 10-60 second launch timeout, start with Windows,
  the terminal program for Alt+Enter, the data folder and the app version.
- **Window shortcuts (optional, off by default):** snap and cycle window sizes, move focus, switch and move between
  virtual desktops, open a terminal, reload or pause the shortcut engine, and use Win+wheel for desktop switching,
  desktop moves and window search.
- **Quick Look (optional, off by default):** select a file in File Explorer or on the desktop and press **Space** to
  preview it; **Space** or **Esc** closes the preview, **Enter** opens the file, and arrow keys keep moving the
  selection while the preview follows.
- **Command palette (Win+Alt+Space):** search apps, windows, files and bookmarks; calculate, convert units, run
  commands, search the web or explicitly submit an AI question. **Window actions** switch to a window, snap it,
  move it to another monitor or desktop, or end its process after a confirmation. **Content tools** convert
  colours, find emoji and symbols, run offline developer tools (Base64, URL, hashes, JSON, case, timestamps) and
  search registry keys. **Pins and aliases** keep favourite rows on top. **Ctrl+Y** previews a selected file
  result before you open it.
- **Snippets and text expansion:** save named text snippets, search them in the palette, and expand a keyword into
  its text in the focused app when you type the keyword and press Space (off by default).
- **Timers and reminders:** type `timer 10m tea` or `remind 17:00 call mom` in the palette, list them with
  `timers` and `reminders`, and get a Windows notification with **Snooze 5 min** when one is due.
- **AI answer providers:** Anthropic, OpenAI-compatible, OpenRouter, DeepSeek and OpenCode Go, each with its own model,
  endpoint and securely stored key. AI text actions preview what will be sent and send only on a second Enter.
  Rewrite or explain selected text, create your own prompt commands, paste answers back, copy code blocks or
  open an answer in the snippet editor. Selection capture tries direct UI Automation first, then guarded Ctrl+C;
  a preview notice explains when Windows clipboard history may keep copied text. See [palette AI](docs/PALETTE-AI.md).
  **Search the web** lets DeepSeek, Anthropic and OpenAI (api.openai.com) look up current facts and list sources.
- **AI attachments and recent chats:** attach text/code, images or supported PDFs only on explicit submission;
  reopen locally encrypted conversations, continue with a follow-up, or copy/delete them. Save AI conversations
  can be turned off or cleared in AI settings; history never travels in settings exports.
- **AI safe actions:** ask for things like "lower brightness to 40" or "open Display settings"; FlowDesk plans a
  fixed allow-list of actions, shows every step, and runs the plan only after you confirm. The plan request sends
  the names of your apps, workspaces and settings to the provider so it can plan.
- **Hot corners:** choose actions for screen corners, with a dwell delay and full-screen safeguards.
- **Hotkeys:** view, enable and rebind shortcuts, with conflict and live availability information.
- **Calm Windows:** check Windows suggestions and distractions, apply chosen changes and undo them from a local journal.
- **Advanced:** opt-in tool detection and installation with explicit consent.
- **Contexts:** attach audio output, Do Not Disturb and Focus preferences to a workspace.
- **Clipboard history (Win+Alt+V):** opt-in, memory-only text history through the palette with guarded paste-back,
  image and file previews, pins, and optional DPAPI-encrypted persistence across restarts.
- **Settings transfer:** export and preview imports, choose Add or Replace, and undo an import before the next change.
- **Game mode:** suspend shortcuts other than the palette, with a Ctrl+Alt+G toggle and on-screen status.
- **Desktop conveniences:** friendly monitor names, workspace delete undo and item editing, Focus extensions, and tray workspace/Focus actions.
- Mica, light/dark theme, keyboard support, Windows notifications.

</details>

## Window shortcuts (optional)

Turn them on in Settings > **Window shortcuts**. The same section sets the terminal program used by Alt+Enter:
leave the field blank to use Windows Terminal when it is available, otherwise Command Prompt (FlowDesk adds no
arguments); **Use default** clears a custom program. **Resize touching windows together** (on by default) makes a
resize also move the windows that share the border, so snapped layouts keep fitting; turn it off to resize only the
active window. Dragging a shared border with the mouse updates the touching windows when you release the button.

| Shortcut | Action |
| --- | --- |
| Alt+1 … Alt+5 | Go to virtual desktop 1–5 |
| Alt+Shift+1 … Alt+Shift+5 | Move the active window to desktop 1–5 and follow it |
| Alt+W / A / S / D (or arrows) | Snap up / left / down / right; repeated presses cycle 1/2 -> 1/3 -> 2/3 of the height or width |
| Alt+Shift+W / A / S / D (or arrows) | Focus the window above / left / below / right |
| Alt+F | Maximize or restore the active window |
| Alt+M | Minimize the active window |
| Alt+Q | Minimize the active window and focus the next one |
| Alt+Shift+Space | Center the active window |
| Alt+Shift+T | Keep the active window on top, or stop keeping it on top |
| Ctrl+Alt+1 … Ctrl+Alt+9 | Open workspace 1–9 (the order on the Workspaces page) |
| Alt+Shift+K | Show all FlowDesk shortcuts in the palette |
| Alt+Enter | Open a terminal in your profile folder |
| Alt+Shift+R | Reload the shortcut engine and re-check the desktop library |
| Alt+Shift+E | Pause window shortcuts |
| Alt+Shift+0 | Toggle pause/resume for window shortcuts |
| Alt+Ctrl+Left / Right / Up / Down | Move the active window's border left / right / up / down; touching windows resize with it |
| Alt+Shift+Wheel | Resize the active window (touching windows resize with it) |
| Win+Wheel | Switch to the previous/next virtual desktop (wheel up/down) |
| Win+Shift+Wheel | Move the active window to the previous/next desktop and follow it |
| Win+Alt+Wheel | Search open windows: wheel up cycles, wheel down undoes or minimizes |

The Alt desktop shortcuts need `VirtualDesktopAccessor.dll`; see [GETTING-STARTED.md](GETTING-STARTED.md) for the
supported Windows versions.

## Quick Look (optional)

Turn it on in Settings > **More settings** > **Quick Look**. Select a file in File Explorer or on the desktop and press **Space**. **Space**
or **Esc** closes the preview, **Enter** opens the file in its default app, and arrow keys still move the Explorer
selection while the preview follows.

It previews images (jpg/jpeg/png/gif/bmp/webp/ico/tif/tiff; HEIC and AVIF when Windows has the codec), PDF, video and
audio, text and code files (first 1 MB), and folders. Other files show a thumbnail with name, type, size and dates
plus an **Open** button. Office documents are not previewed in this version. If QuickLook or PowerToys Peek is
running, the Settings card shows a short note (QuickLook uses Space; Peek uses Ctrl+Space by default).

Playback uses whichever codecs Windows has installed. Quick Look does not take Space with a Chinese, Japanese or
Korean keyboard layout active (v1 limit).

Turn it off in the same Settings card; while it is off FlowDesk does not take the Space key.

## Requirements

- Windows 11 (Windows 10 19041+ should work but is not tested).
- [.NET 10 SDK](https://dotnet.microsoft.com/download) 10.0.400 or newer.
- Visual Studio 2022 (workload ".NET desktop development" + Windows App SDK C# templates) **or** Build Tools 2022
  with the Windows 10/11 SDK (10.0.26100 or newer). NuGet restores everything else (Windows App SDK 2.6.5,
  CommunityToolkit, H.NotifyIcon).
- Only to build the installer: [Inno Setup 6](https://jrsoftware.org/isinfo.php) (`ISCC.exe`). It is not needed to
  build, publish or run FlowDesk, and the repo does not install or download it.

## Build, test, run

```powershell
git clone https://github.com/kiraa000/FlowDesk.git
cd FlowDesk
dotnet build FlowDesk.slnx -c Debug
dotnet test tests/FlowDesk.Core.Tests
dotnet test tests/FlowDesk.App.Tests
```

Run the app:

```powershell
.\src\FlowDesk.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\FlowDesk.App.exe
```

Or open `FlowDesk.slnx` in Visual Studio, set `FlowDesk.App` as the startup project (platform x64) and press F5.

Data is stored in `%LOCALAPPDATA%\FlowDesk\` (`flowdesk.json` for workspaces and focus settings,
`app-settings.json` for app settings). Settings > **More settings** has an "Open folder" button for it. The `backups`
folder keeps `flowdesk.json` as it was before the first change of each of the last 7 days you changed it: to go back,
exit FlowDesk from the tray and copy one of those files over `flowdesk.json`. Delete the folder to start
fresh. Unhandled errors are logged to `%LOCALAPPDATA%\FlowDesk\logs\flowdesk-YYYYMMDD.log`, keeping the last 7
daily files.

## Publish

`tools\Publish.ps1` produces a folder that runs on a PC without .NET or the Windows App SDK installed:

```powershell
.\tools\Publish.ps1 -Output builds\FlowDesk-<version>
```

Pass `-Output <folder>` to choose the destination. The folder must be new or empty: the script refuses to write
into a folder that already contains files, so an existing build is never overwritten or deleted. It publishes
self-contained win-x64 with trimming, single-file and ReadyToRun explicitly off, prints the measured file count,
size and app version, and fails if the bundled `VirtualDesktopAccessor.dll` or its licence is missing. The .NET 10 SDK is required
on the build machine.

## Build the installer

`tools\Build-Installer.ps1` publishes first, then compiles `installer\FlowDesk.iss` with Inno Setup 6's `ISCC.exe`:

```powershell
.\tools\Build-Installer.ps1 `
    -IsccPath "C:\Program Files (x86)\Inno Setup 6\ISCC.exe" `
    -PublishOutput "builds\FlowDesk-<version>" `
    -InstallerOutput "builds\installer-<version>"
```

`-IsccPath` is required and is checked, with a clear error, before anything is published. `-PublishOutput` and
`-InstallerOutput` default to `builds\FlowDesk-publish` and `builds\installer`. Both folders must be new or empty;
the script never overwrites or deletes a build. It reads the version from the published `FlowDesk.App.exe`
metadata, passes `/DSourceDir` and `/DOutputDirectory` to ISCC, and expects
`FlowDesk-<version>-win-x64-setup.exe` in the installer folder.

## Install, upgrade, uninstall

- **Install:** run `FlowDesk-<version>-win-x64-setup.exe` (for 1.0.0, `FlowDesk-1.0.0-win-x64-setup.exe`). It is a
  per-user install with no administrator rights; program files go to `%LOCALAPPDATA%\Programs\FlowDesk`, with a
  Start menu shortcut and an optional desktop shortcut.
- **Unsigned build:** neither the app nor the installer is code-signed, so SmartScreen may show "Windows protected
  your PC". Choose **More info > Run anyway**.
- **Upgrade:** run the newer installer. Installs share one application identity, so it upgrades in place and keeps
  your data. It uses Windows Restart Manager to ask a running FlowDesk to close before replacing files; if a Focus
  session or a busy prompt prevents that, exit FlowDesk from the tray and run the installer again.
- **Uninstall:** Settings > Apps > Installed apps > FlowDesk (or the Start menu uninstall entry). It removes the
  program and shortcuts. It does **not** delete `%LOCALAPPDATA%\FlowDesk`, so workspaces, settings and logs are
  kept; delete that folder yourself for a clean start.
- **Start with Windows:** the Settings toggle writes one HKCU Run value pointing at the running exe
  (`Environment.ProcessPath`). Enable it from the installed app so the entry points at
  `%LOCALAPPDATA%\Programs\FlowDesk\FlowDesk.App.exe`; upgrades then keep the same path. Toggle it off and on again
  if you move FlowDesk.
- **Data and logs:** `%LOCALAPPDATA%\FlowDesk\` holds `flowdesk.json`, `app-settings.json` and
  `logs\flowdesk-YYYYMMDD.log` (unhandled errors; the last 7 daily files are kept). A log line records the timestamp,
  source, thread, exception types and method names only; it omits exception messages, stack-trace file paths,
  activation arguments, window titles and the paths of your other apps. Settings > About has "Open log folder".
  Logging is local only: FlowDesk sends no telemetry.
- **VirtualDesktopAccessor.dll:** bundled (MIT, see `third_party/VirtualDesktopAccessor`) and used for
  workspace desktop capture/restore even when the window shortcuts are off. It needs Windows 11 24H2 or newer;
  on other versions choose a matching build in Settings > Window shortcuts > Choose file... (your file takes
  precedence over the bundled one). Without a working DLL, Windows' public COM fallback can still list known
  windows on other desktops but cannot move them, and the restore report says so per item.

## Repository layout

| Path | What it is |
| --- | --- |
| `src/FlowDesk.Core` | Window capture/restore, matching, layouts, workspace switching, focus enforcement, JSON storage. No UI dependency. |
| `src/FlowDesk.App` | WinUI 3 app: XAML pages (`Views/`), view models (`ViewModels/`, CommunityToolkit.Mvvm), services. |
| `tests/FlowDesk.Core.Tests` | xUnit tests for the core, run against a fake window system (no real windows touched). |
| `tests/FlowDesk.App.Tests` | Headless xUnit tests for app logic with no WinUI dependency (the tour state machine). |
| `tools/FlowDesk.Probe` | Console harness that runs the core on the real desktop (`list`, `capture`, `restore`, `layout`, `focus`). |
| `tools/Publish.ps1` | Builds the self-contained win-x64 release folder; refuses to overwrite an existing build. |
| `tools/Build-Installer.ps1` | Publishes, then compiles the installer with Inno Setup 6 (`ISCC.exe`). |
| `installer/FlowDesk.iss` | Inno Setup 6 script: per-user install, no administrator rights. |
| `tools/*.ps1` | Desktop smoke and screenshot scripts used during development. |
| `docs/ARCHITECTURE.md` | Architecture, core API and screen-by-screen design spec. **Start here.** |
| `docs/UI-CRAFT.md` | UI rules every screen follows (Fluent / Windows 11). |

## Known limits

- Browser tabs can't be read, so exact open tabs are not restored (issue #18). Website items reopen saved links in a new browser window.
- Some Microsoft Store (packaged) apps cannot be captured or restored reliably yet (issue #16).
- Windows of apps running as administrator can't be moved unless FlowDesk also runs as administrator.
- Workspaces capture windows on all virtual desktops and return each to its saved desktop when the desktop
  backend can move windows; without it, the read-only Windows fallback can see known other desktops but cannot
  move windows there. Layouts and focus stay on the current desktop.
- FlowDesk never kills processes: focus closes windows politely (like clicking X).

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md).

## License

[MIT](LICENSE)
