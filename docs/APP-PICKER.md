# Shared app picker

## Design pass (TASK-046)

Operate mode: choose apps, not executable files. Primary action: **Add app(s)**.
Reference: Windows 11 Start > All apps for icon/name rows, Windows Settings for native search.
Considered: (1) tabs above a search/list; (2) search with a left source rail; (3) a mixed list with section headings.
Use (1), matching the brief: two sources need neither a rail nor a mixed ranking system.

```
Add app                         (native ContentDialog title)
[Installed] [Open now]           (SelectorBar)
[Find an app________________]
Loading / empty / error hint
icon  App name                  (virtualized ListView)
icon  App name
Browse for a program…            (secondary link)
                  [Add app] [Cancel]
```

Same structure at narrow width (280 content minimum), 480 content maximum. Native theme resources,
Body/Caption type, 8/12 spacing, 24 app icons. Built-in focus/selection/contrast. No custom colour palette.
Search takes focus; Down moves into the list; Enter adds; Esc cancels. Focus supports multiple selection.
Changing source clears selection; filtering removes hidden selections, so Enter never adds invisible results.
The custom-command editor closes its dialog before the shared picker opens, then restores the same unsaved form.

## Audit

- Workspace editor: previously bespoke name-only Installed/Open windows dialog with ComboBox. Shared picker now.
- Workspace details: previously .exe file picker and separate running-window picker. Shared picker now.
- Focus blocked/allowed lists: previously running-window picker or .exe browse. Shared multi-select picker now.
- Settings > More settings > Custom commands > Program: previously .exe browse. Shared picker now; arguments retained,
  packaged targets use shell:AppsFolder and cannot request administrator/arguments.
- Palette personalization: pins/aliases are actions on existing indexed results, not a separate app browser.
  It already uses Shell installed apps with icons; no .exe prompt. Preserved to retain stable result IDs.
- Capture workspace: deliberate multi-window capture (positions, browser links, desktop context), not an app
  chooser. Preserved. Arrange windows likewise operates only on already-open windows.
- File/folder selection and icon-file selection are not app selection; their native pickers remain.

## Identity and restore

The picker catalog reads Start-menu .lnk targets, arguments and working directories plus packaged AppsFolder
AUMIDs on a background STA. No COM objects cross threads. Squirrel conversion reuses ShellLauncher helpers.
Matching understands Update.exe --processStart's actual window executable, not Update.exe.
Store apps are persisted with AUMID only; existing ShellLauncher activates shell:AppsFolder. Existing window
enumeration resolves ApplicationFrameWindow child/detached CoreWindow processes and reads their AUMID;
packaged Win32 uses the process AUMID. WindowMatcher already requires exact AUMID (never the host exe).
Unresolved/suspended UWP without an identifiable CoreWindow is intentionally not placed; elevated/inaccessible
apps, apps without a normal top-level window, and apps that hand off to another AUMID may also time out.
No zone geometry, fold or placement code changed.

Runtime review is queued for Opus: both themes, installed/open lists, loading/empty/error, long names,
search/Down/Enter/Esc, multiselect, browsing, cancel/reopen, custom-command form return, Squirrel after update,
Store packaged Win32 and minimized ApplicationFrameHost UWP capture/open/placement. No desktop used here.
