# FlowDesk — Getting started (for the group)

This guide is for everyone in the group. Part 1 is for **using** FlowDesk. Part 2 is for **working on the code**.
Part 3 explains how we **make a release**. If something here is wrong or unclear, fix this file in your next PR.

---

## Part 1 — Use FlowDesk

### 1.1 What FlowDesk does

FlowDesk remembers which windows you have open (apps, files, folders, website links) and **where** each window
is. Later you click **Open** and FlowDesk starts what is missing and moves every window back to its place, on the
right monitor, maximized or not. It can also arrange windows into **layouts** and run **focus sessions** that
close distracting apps.

Press **Win+Alt+Space** for the **command palette**: search apps, windows, files and bookmarks; act on a window
(switch, snap, move, end its process); open clipboard history (**Win+Alt+V**), snippets, colour and emoji tools,
offline developer tools and AI answers or safe actions. See [docs/PALETTE-CONTENT.md](docs/PALETTE-CONTENT.md)
for the full list.

### 1.2 Install

1. Open the [Releases page](https://github.com/kiraa000/FlowDesk/releases) and download
   `FlowDesk-1.3.0-win-x64-setup.exe` from the newest release.
2. Run it. You do **not** need administrator rights.
3. Windows may show **"Windows protected your PC"** (SmartScreen). This is normal: the app is not code-signed.
   Click **More info**, then **Run anyway**.
4. Keep the default folder (`%LOCALAPPDATA%\Programs\FlowDesk`). Tick "desktop shortcut" if you want one.
5. Click **Finish**. FlowDesk starts and shows a short tour (8 steps). You can replay it later from Settings → **More settings**.

Updates: from 1.2.1 on, FlowDesk checks for a new version once a day and offers **Install now**. The update is
checked against its SHA256 checksum, installs silently and restarts FlowDesk. Turn this off with
**Check for updates** in Settings > About. Version 1.2.0 cannot update itself: install 1.2.1 by hand once.

Requirements: Windows 11, 64-bit (Windows 10 version 2004 or newer should work but is not tested). Nothing else
needs to be installed; the setup contains everything.

### 1.3 Your first workspace

1. Open the apps, files and folders you use for one task (for example: VS Code, a project folder, a browser).
2. Put the windows where you like them.
3. In FlowDesk: **Workspaces → Save open windows**.
4. Tick the windows you want, give the workspace a name (for example "Coding"), and save.
5. Close those windows. Click **Open** on the workspace: everything comes back to the same place.

Tips:
- Make a second workspace (for example "Study"). Switching **Coding → Study → Coding** puts Coding back exactly as
  you left it. By default the windows of the workspace you leave are minimized (Settings → **When switching workspaces**).
- FlowDesk **keeps the active workspace up to date**: if you move a window, the new position is kept.
- Click a workspace to edit it: rename it, remove items, or add apps, files, folders and website links.
- Browsers: FlowDesk cannot read your tabs. A browser item reopens the browser; turn on the browser's own
  "Continue where you left off" setting to get your tabs back. Website items open their saved links.

### 1.4 Place apps in a workspace

Open a workspace's editor. Each desktop shows all monitors. **Choose a layout** on each monitor first:
Full, Halves, Thirds, Main + side or Grid. **Add app** offers installed apps and open windows; each addition is a
separate window. Drag an app into a zone, or select a zone and choose an app. Several windows can share a zone.
Tab moves through controls; Enter opens a zone; Ctrl+Left/Right changes desktops; Delete removes a placed app
with Undo. A zone's flyout has links or folder details, **Start minimized**, and extra launch options under **More**.

Old workspaces keep their original positions and show **Custom position** until you explicitly choose a layout.
Zones adapt to the connected monitor's work area. If a monitor is missing, its apps move to connected monitors;
the restore report explains the move. Extra monitors are left alone. Missing desktops are created in order;
if creation fails, affected apps go to the last available desktop and the report says so.

To arrange windows without editing a workspace, use **Arrange open windows** on Workspaces or in the palette.
Choose a monitor and one of the same five presets. Windows beyond the zone count share zones in order.

### 1.5 Focus sessions

**Focus** runs a 25, 50 or 90 minute session. Add apps to **Blocked** (or use **Allowed** only). Modes:
- **Normal:** the blocked app's window is closed; the notification offers "Allow 5 minutes".
- **Strict:** the blocked app is closed every time until the session ends.

FlowDesk closes windows politely (like clicking X). It never kills processes, so you are asked to save if needed.
During a session FlowDesk keeps running in the system tray.

### 1.6 Window shortcuts (optional, off by default)

Settings → **Window shortcuts**. Turn it on to use:

| Shortcut | Action |
| --- | --- |
| Alt+1 … Alt+5 | Go to virtual desktop 1–5 |
| Alt+Shift+1 … 5 | Move the active window to desktop 1–5 and follow it |
| Alt+W / A / S / D (or arrows) | Snap up / left / down / right; repeated presses cycle 1/2 -> 1/3 -> 2/3 of the height or width |
| Alt+Shift+W / A / S / D (or arrows) | Focus the window above / left / below / right |
| Alt+F | Maximize or restore the active window |
| Alt+M | Minimize the active window |
| Alt+Q | Minimize the active window and focus the next one |
| Alt+Shift+Space | Center the active window |
| Alt+Enter | Open a terminal in your profile folder |
| Alt+Shift+R | Reload the shortcut engine and re-check the desktop library |
| Alt+Shift+E | Pause window shortcuts |
| Alt+Shift+0 | Toggle pause/resume for window shortcuts |
| Alt+Shift+Wheel | Resize the active window |
| Win+Wheel | Switch to the previous/next virtual desktop (wheel up/down) |
| Win+Shift+Wheel | Move the active window to the previous/next desktop and follow it |
| Win+Alt+Wheel | Search open windows: wheel up cycles, wheel down undoes or minimizes |

Alt+Enter uses the program in **Settings > Window shortcuts > Terminal program**. Leave the field blank to use
Windows Terminal when it is available, otherwise Command Prompt; **Use default** clears a custom program. FlowDesk
starts the terminal in your profile folder, never elevated, and adds no arguments.

The virtual-desktop shortcuts (Alt+1…5, Alt+Shift+1…5) use the third-party file `VirtualDesktopAccessor.dll`,
which is **included** and works on **Windows 11 24H2 or newer** (Settings → About in Windows shows your version).
On an older Windows version, download the matching build from the VirtualDesktopAccessor project's releases on
GitHub and use Settings → Window shortcuts → **Choose file…**; your file is then used instead of the included one.
All other shortcuts work on any version.

### 1.7 Quick Look (optional, off by default)

Settings → **More settings** → **Quick Look**. Select a file in File Explorer or on the desktop and press **Space**:
- **Space** or **Esc** closes the preview.
- **Enter** opens the file in its default app and closes the preview.
- **Arrow keys** still move the Explorer selection; the preview follows.
- It previews images (jpg/jpeg/png/gif/bmp/webp/ico/tif/tiff; HEIC and AVIF when Windows has the codec), PDF, video
  and audio, text and code files (first 1 MB), and folders. Other files show a thumbnail, name, type, size and dates,
  plus an **Open** button.
- **Office documents** are not previewed in this version.

If QuickLook or PowerToys Peek is running, the Settings card shows a short note. QuickLook uses Space; PowerToys
Peek uses Ctrl+Space by default. FlowDesk takes plain Space only in Explorer and on the desktop. Turn the module off in Settings →
**Quick Look**; FlowDesk then leaves Space to Explorer.

Two limits: playback uses the codecs Windows already has, so a format that does not play in Windows Media Player
may not preview here either. Quick Look does not take Space with a Chinese, Japanese or Korean keyboard layout
active (v1 limit).

### 1.8 Where your data is

- Workspaces and settings: `%LOCALAPPDATA%\FlowDesk\` (Settings → **More settings** → **Open folder**).
- Crash logs: `%LOCALAPPDATA%\FlowDesk\logs\` (Settings → About → **Open log folder**). Logs contain only error
  types and code locations, never window titles or your file paths. Nothing is sent anywhere.
- To start fresh: quit FlowDesk (tray icon → Exit) and delete `%LOCALAPPDATA%\FlowDesk`.

### 1.9 Update and uninstall

- **Update:** run the newer setup. It replaces the program and keeps your workspaces. If FlowDesk is running,
  the setup closes it first; if that fails, exit FlowDesk from the tray and run the setup again.
- **Uninstall:** Windows Settings → Apps → Installed apps → FlowDesk → Uninstall. Your data folder is kept on
  purpose; delete it yourself if you want everything gone.

### 1.10 Known limits

- Apps running **as administrator** cannot be moved unless FlowDesk also runs as administrator.
- Windows on **other virtual desktops** are not captured.
- **Chrome** sometimes insists on its own window size. FlowDesk then says "The browser controls its window size"
  instead of pretending it worked.
- FlowDesk cannot restore what is inside an app (open tabs, unsaved documents) — only the windows.

### 1.11 Report a problem

Open an issue on GitHub with:
1. What you did, what you expected, what happened (a screenshot helps).
2. The FlowDesk version (Settings → About).
3. The newest file from the log folder, if there is one.

---

## Part 2 — Work on the code

### 2.1 Install the tools (once)

1. **Git** and a GitHub account with access to the repo (ask the repo owner to add you as a collaborator).
2. **.NET 10 SDK** (10.0.400 or newer): <https://dotnet.microsoft.com/download>. Check with `dotnet --version`.
3. **Visual Studio 2022** with the workload ".NET desktop development" and the "Windows App SDK C# Templates"
   component, **or** "Build Tools for Visual Studio 2022" with the Windows 11 SDK (10.0.26100 or newer).
4. Optional, only to build the setup file: **Inno Setup 6** (`winget install JRSoftware.InnoSetup`).

### 2.2 Get the code and run it

```powershell
git clone https://github.com/kiraa000/FlowDesk.git
cd FlowDesk
dotnet build FlowDesk.slnx -c Debug
dotnet test FlowDesk.slnx
.\src\FlowDesk.App\bin\Debug\net10.0-windows10.0.19041.0\win-x64\FlowDesk.App.exe
```

In Visual Studio: open `FlowDesk.slnx`, set **FlowDesk.App** as startup project, platform **x64**, press **F5**.

Note: the app you run from the code uses the same data folder (`%LOCALAPPDATA%\FlowDesk`) as an installed
FlowDesk. Copy that folder somewhere safe before you test changes that save data. Only one FlowDesk can run at a
time: a second start just brings the running one to the front.

### 2.3 Find your way around

| Folder | What is in it |
| --- | --- |
| `src/FlowDesk.Core` | The engine: reading open windows, matching them to saved items, starting apps, moving windows, layouts, switching workspaces, focus enforcement, JSON storage. No UI code. |
| `src/FlowDesk.App` | The WinUI 3 app: pages in `Views/` (XAML), view models in `ViewModels/`, helpers in `Services/`. |
| `tests/FlowDesk.Core.Tests` | Unit tests for the engine. They use a fake window system, so they never touch real windows. |
| `tests/FlowDesk.App.Tests` | Unit tests for app logic that does not need WinUI (tour, single instance, crash log, …). |
| `tools/FlowDesk.Probe` | A console tool that runs the engine on your real desktop (`list`, `capture`, `restore`, `layout`, …). |
| `tools/RealApp-Test.ps1` | Full end-to-end test with real Notepad/Paint/Calculator/Explorer/Chrome windows. |
| `installer/` + `tools/Build-Installer.ps1` | The Inno Setup installer. |
| `docs/ARCHITECTURE.md` | How everything fits together. **Read this first.** |
| `docs/UI-CRAFT.md` | The UI rules every screen follows (Windows 11 / Fluent look). |

### 2.4 How we work

1. **Never commit straight to `main`.** Make a branch per change:
   ```powershell
   git switch main
   git pull
   git switch -c feature/short-name
   ```
2. Keep changes small and focused. Follow the existing style (MVVM with CommunityToolkit, nullable on,
   0 build warnings).
3. Before you push, both must pass:
   ```powershell
   dotnet build FlowDesk.slnx
   dotnet test FlowDesk.slnx
   ```
4. **Add a unit test** for every bug fix or new rule in `FlowDesk.Core`.
5. If you changed how windows are restored, switched or arranged, also try it on the real desktop (Probe, or
   `tools\RealApp-Test.ps1 -Mode Full` — it starts and closes its own test apps; do not touch the mouse while it
   runs, and close your other work first).
6. If you changed a screen, check it in **light and dark** theme and follow `docs/UI-CRAFT.md`.
7. Push your branch and open a **Pull Request** to `main`. Someone else reviews it before it is merged.
   ```powershell
   git push -u origin feature/short-name
   ```
8. **Never commit** personal data: your name in file paths (`C:\Users\<you>\…`), e-mail addresses, keys or
   passwords, or the `builds/` folder.

---

## Part 3 — Make a release (repo owner)

1. Make sure `main` builds with 0 warnings and all tests pass.
2. Raise the version in `src/FlowDesk.App/FlowDesk.App.csproj` (`<Version>1.0.1</Version>`) and commit.
3. Build the setup into **new** folders (the scripts refuse to overwrite an existing build):
   ```powershell
   .\tools\Build-Installer.ps1 `
       -IsccPath "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe" `
       -PublishOutput "builds\FlowDesk-1.0.1" `
       -InstallerOutput "builds\installer-1.0.1"
   ```
   The script also writes `SHA256SUMS.txt` next to the setup.
4. Install the new setup over the old version once and check that your workspaces are still there.
5. Tag, push and publish the release. **Upload both files**: the in-app updater only offers releases that have
   the setup named `FlowDesk-<version>-win-x64-setup.exe` and a `SHA256SUMS.txt` that lists it. Do not mark
   the release as a draft or pre-release, or the updater ignores it.
   ```powershell
   git tag -a v1.0.1 -m "FlowDesk 1.0.1"
   git push origin main
   git push origin v1.0.1
   gh release create v1.0.1 "builds\installer-1.0.1\FlowDesk-1.0.1-win-x64-setup.exe" "builds\installer-1.0.1\SHA256SUMS.txt" --title "FlowDesk 1.0.1" --notes-file "docs\RELEASE-NOTES-1.0.1.md"
   ```
