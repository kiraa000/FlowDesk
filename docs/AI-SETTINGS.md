# AI settings and PC information

Safe actions still require an explicit planner request and a second Enter to apply the preview. Escape cancels.
The model supplies a fixed setting id and a JSON integer or boolean, never a registry key, executable, URI or path.
The preview reads the previous values. Apply refuses stale values, writes and flushes the undo journal first,
then applies the settings as a batch. A failure attempts a rollback and keeps the journal for another Undo.
The palette command **Undo AI settings changes** is available after a restart too. A pending journal blocks a
second settings batch, so the only recovery copy cannot be overwritten. Undo applies to `set_setting` and legacy
`theme` changes, not unrelated actions such as opening an app or starting Focus. Exact snapshots include missing
registry values, registry types, mouse thresholds and per-monitor wallpaper state. Old SPI-only journals still load.

## Supported catalogue

| Id | JSON value | Read / write |
| --- | --- | --- |
| `pointer_speed` | integer 1–20 | SPI_GET/SETMOUSESPEED |
| `scroll_lines` | integer 1–100 | SPI_GET/SETWHEELSCROLLLINES |
| `double_click_ms` | integer 1–5000 milliseconds | GetDoubleClickTime / SPI_SETDOUBLECLICKTIME |
| `mouse_trails` | integer 0–7; 1 is treated as 0 (off), 2–7 set the length | SPI_GET/SETMOUSETRAILS |
| `keyboard_delay` | integer 0–3 | SPI_GET/SETKEYBOARDDELAY |
| `keyboard_rate` | integer 0–31 | SPI_GET/SETKEYBOARDSPEED |
| `client_animations` | boolean | SPI_GET/SETCLIENTAREAANIMATION |
| `pointer_precision` | boolean | SPI_GET/SETMOUSE; on (6,10,1), off (0,0,0); exact old tuple restored |
| `pointer_size` | integer 1–15 | Cursors CursorBaseSize = 32 + 16 × (size - 1); Accessibility CursorSize |
| `pointer_style` | white / black / inverted | Accessibility CursorType 0 / 1 / 2; SPI_SETCURSORS |
| `app_theme`, `windows_theme` | dark / light | Personalize AppsUseLightTheme / SystemUsesLightTheme |
| `accent_colour` | #RRGGBB or black/white/red/green/blue/orange | DWM AccentColor (ABGR), ColorizationColor (ARGB), Explorer AccentColorMenu / StartColorMenu, Desktop AutoColorization = 0 |
| `accent_title_bars`, `accent_taskbar` | boolean | DWM / Personalize ColorPrevalence |
| `transparency` | boolean | Personalize EnableTransparency |
| `taskbar_alignment` | left / centre | Explorer Advanced TaskbarAl 0 / 1 |
| `taskbar_autohide` | boolean | ABM_GETSTATE / ABM_SETSTATE; other state bits preserved |
| `file_extensions`, `hidden_files` | boolean | Explorer Advanced HideFileExt (inverted) / Hidden (1 shown, 2 hidden) |
| `background_colour` | same colour strings | IDesktopWallpaper colour, position, enable state, wallpaper per monitor |
| `cursor_blink_ms` | integer 0–1200; 0 disables blinking | Desktop CursorBlinkRate REG_SZ (-1 disabled), Get/SetCaretBlinkTime |

All registry writes are HKCU-only and the slots are fixed in `WindowsAiSettingsBackend.Slots`. No journal entry
or AI response can supply a key, value name or write type. Missing values are deleted on Undo rather than replaced
by inferred defaults; unexpected types are refused. Taskbar/Explorer/theme broadcasts use TraySettings, Policy,
ImmersiveColorSet and WindowsThemeElement respectively. Cursor changes reload with SPI_SETCURSORS and notify
Accessibility. Explorer flags send SHCNE_ASSOCCHANGED and refresh existing Explorer windows via their COM Refresh
method. Explorer is never restarted. Taskbar accent is only visible in dark Windows theme; enabling it does not
silently change the theme. Auto-hide targets the primary taskbar; propagation to secondary taskbars is not guaranteed.
Registry-based visual changes, especially cursor styles and taskbar alignment, need live verification on the target
Windows build; their mappings are not stable public Windows APIs.

The wallpaper setter disables pictures without erasing their paths, then displays the requested colour. Undo restores
position, per-monitor paths, colour and enabled state. Slideshows are explicitly refused before journaling or writing.
UNC wallpapers and oversized/invalid snapshots are refused; file paths come only from an OS capture, never the model.

All writes use `SPIF_UPDATEINIFILE | SPIF_SENDCHANGE` (current user profile + broadcast). Pointer speed and
client animation setters take the value in `pvParam`; the other setters take `uiParam`. A previous value outside
the catalogue (for example scroll-by-page) is refused, not coerced into a different setting. Trail length 7 is
FlowDesk's deliberately small upper limit; animation controls app client areas, not every Windows animation.

Microsoft API references, read during implementation:
- [SystemParametersInfoW](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-systemparametersinfow)
  documents every SPI pair above, value types/ranges and the profile/broadcast flags.
- [GetDoubleClickTime](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-getdoubleclicktime)
  documents the current time and 5000 ms maximum.
- [SetCaretBlinkTime](https://learn.microsoft.com/en-us/windows/win32/api/winuser/nf-winuser-setcaretblinktime)
  is used with a separate snapshot of both the registry and live blink time; profile and native values are restored
  independently, then WM_SETTINGCHANGE notifies the Desktop section.
- [ABM_SETSTATE](https://learn.microsoft.com/en-us/windows/win32/shell/abm-setstate) and
  [ABM_GETSTATE](https://learn.microsoft.com/en-us/windows/win32/shell/abm-getstate) document primary-taskbar states.
- [IDesktopWallpaper](https://learn.microsoft.com/en-us/windows/win32/api/shobjidl_core/nn-shobjidl_core-idesktopwallpaper)
  provides the wallpaper state and setter methods. COM calls and Explorer refresh run on temporary STA threads.

## Deliberately not offered

- Custom pointer colour: not included; recolouring the full cursor scheme and preserving a third-party/custom
  scheme needs more than an unverified CursorColor write. The three built-in styles are offered instead.
- Night light remains excluded rather than using binary CloudStore data.
- All prohibited machine/security/power/network/display/account changes and swapping the primary button stay out.

## Machine notes and privacy

On startup, FlowDesk refreshes `machine.md` in its data folder. A fixed facts model contains only Windows
edition/version/build, monitor count/resolution/scale, CPU model, RAM, GPU model, a known default-browser label,
installed catalogue tool names and FlowDesk version. It never emits inventory identifiers or detection paths.
Everything starting with the `## My notes` section is preserved. The generated part is only rewritten when it
changes; unreadable inventory does not prevent startup. Unknown browsers are labelled Other or unavailable.
Inventory errors may leave a previous file unchanged or absent; they are not logged with private details.

**Share PC info with AI** defaults on and takes effect immediately when switched off. Questions, follow-ups,
clipboard AI requests and safe-action plans include at most 2048 UTF-8 bytes of notes, marked as untrusted
reference data. Opening the notes file never sends anything. User-written notes are shared too, so the panel
explicitly warns about that. The connection-only Test button does not send machine notes.

No automated tests call the native settings platform. Fake-backend and fake-platform tests cover validation,
Windows backend mappings/broadcasts, previews, journal ordering, stale data, refusal to overwrite pending undo,
partial failures and recovery through a new instance.
Native application, restart recovery and both themes must still be checked on a disposable real desktop.

## Guidance for settings FlowDesk cannot change

When a request is outside the fixed setting catalogue, the planner may return
`{"name":"guide","page":"night-light","steps":["Turn Night light on."]}` instead of changing anything.
The prompt prefers `set_setting` for supported settings and guides for night light, scaling, primary mouse
button, power, network, privacy permissions, updates, default apps and other manual settings. Requests to
perform destructive operations are still refused; an explicit question about doing it manually may point to a page.

`page` is a code-owned catalogue id, never a URI, executable, file path, applet name or command line. After
the existing explicit Apply confirmation, FlowDesk opens only that page and shows up to five steps (160
characters each) in the palette answer pane. The guide stays visible when Settings takes focus; Escape closes it.
Step text is rendered literally with `Run.Text`, not Markdown links, HTML, hyperlinks or commands. Unknown page
ids are discarded: **I can't open that page** is shown with the steps and nothing is launched. Launch failures
also retain the instructions. A guide never applies a setting and needs no undo; an accompanying settings batch
keeps its usual Undo. Limits and duplicate/extra JSON field checks apply to both provider tool envelopes too.

The existing `SettingsPageCatalog.All` contains modern pages. It now includes typing/touchpad/accessibility,
personalization sub-pages, network and privacy pages and update options/history. `SettingsPageCatalog.Classic`
adds fixed ids for Mouse, Display, System, Sound, Power, Network and Programs and Features. `Targets` combines
both for guide and `open_settings` planning. Modern launches use only the fixed ms-settings URI. Classic launches
use the system directory's `control.exe` and one fixed, fully-qualified `.cpl` argument; no model text goes into it.
Opening the page does not approve or perform any later changes the user chooses there. Some pages depend on
Windows version/SKU/hardware and may redirect or be unavailable; there is no shell-command fallback.

Microsoft's [Launch Windows Settings URI reference](https://learn.microsoft.com/en-us/windows/apps/develop/launch/launch-settings)
was checked for the added modern targets, including `ms-settings:nightlight`, `powersleep`, `mousetouchpad`,
`typing`, `personalization-*`, `network-*`, `privacy-*`, `windowsupdate`, `defaultapps`, `sound` and `bluetooth`.
Classic applet launches are explicit code mappings, not additional ms-settings URIs. Automated tests use a fake
launch delegate and never open Settings, Control Panel or a browser.
