# Palette content tools and AI

User and developer reference for the command palette content work (TASK-036B): offline developer tools,
colour, emoji/symbols, snippets and text expansion, clipboard history, and AI actions.

**Status:** this describes the current source in this worktree only. The palette UI has not been run in this
task; a headless test bounds warm local content queries under 50 ms. The lead reports the real desktop checks
separately.

## Developer toolbox (offline)

An explicit toolbox prefix must be followed by one whitespace character before the argument. Leading
whitespace before the prefix is ignored; the argument keeps every character after that single separator,
including trailing spaces and newlines, so hashes and encodings cover exactly what you typed. A bare
prefix stays a discovery row (the argument-less GUID is the exception). Core functions accept up to
1,000,000 characters; the interactive palette limits a query to 2,000 characters.

| Prefix examples | Result (Enter copies; extra formats are copy actions) |
|---|---|
| `base64 encode hello` / `b64 encode` / `to base64` | UTF-8 Base64 |
| `base64 decode aGVsbG8=` / `b64 decode` / `from base64` | UTF-8 text; whitespace ignored, URL-safe input and missing padding accepted |
| `url encode hello world` / `urlencode` / `uri encode` | Percent-encoded text |
| `url decode hello%20world` / `urldecode` / `uri decode` | Decoded UTF-8 text; bad `%` hex and non-UTF-8 bytes are errors |
| `guid` / `new guid` / `uuid` | New version 4 GUID (takes no argument) |
| `md5 hello` / `md5 hash` | Lowercase MD5 hex |
| `sha1 hello` / `sha-1 hash` | Lowercase SHA-1 hex |
| `sha256 hello` / `sha-256 hash` | Lowercase SHA-256 hex |
| `json {"a":1}` / `json format` / `json pretty` | Indented JSON; invalid input reports line and position |
| `json minify { "a": 1 }` / `minify json` / `json compact` | Minified JSON |
| `unix 1700000000` / `epoch` / `timestamp` | Local ISO 8601 as the value, UTC in details |
| `iso 2026-11-23T10:00:00Z` / `date` | Unix seconds; UTC and local in details |
| `upper hello world` / `to upper` / `uppercase` | UPPER CASE |
| `lower Hello World` / `to lower` / `lowercase` | lower case |
| `title helloWorld` / `title case` | Title Case |
| `camel hello world` / `camel case` | camelCase |
| `snake helloWorld` / `snake case` | snake_case |
| `kebab helloWorld` / `kebab case` | kebab-case |

Hashes and encodings are computed locally; the text is never sent anywhere. Case conversion splits
identifiers and prose into words and is culture-invariant. Errors are shown in the row instead of a guess.

## Colour converter

Type `#RGB`, `#RGBA`, `#RRGGBB`, `#RRGGBBAA`, `rgb()/rgba()` (0-255 or 0%-100%, alpha 0-1 or 0%-100%) or
`hsl()/hsla()` (hue degrees, saturation/lightness percent). `colour `, `color ` or `clr ` before the value
also works. Input limit is 64 characters.

Each result returns three rows: small hex, rgb and hsl. Enter copies the format named by the row; the
other formats are copy actions. Open the palette action list with Ctrl+K and choose **Preview colour** to
see the swatch and all three values in the answer pane; a preview copies nothing.

## Emoji and symbols

Search by name, keyword or symbol (e.g. `smile`, `:rocket:`, `→`). A leading `emoji ` or `:` searches
emoji and symbols only, with the rest of the text as the query (e.g. `emoji grinning`, `:thumbs`); the Help
list shows both forms. In a mixed search emoji rows come after app, workspace, setting and FlowDesk rows and
at most three are shown. Name words match from their start; keywords are whole tags, so `smile` does not
match the CLDR `Smileys` category. The Unicode/CLDR table is embedded and loaded lazily on the first search;
nothing is fetched at run time. Results are capped at 50. With an empty query, pinned/recent items are
available subject to the palette's recent-usage ranking (30 recent, 200 pins, at most 50 emoji rows).

Enter pastes into the window the palette was opened from through the normal clipboard paste path;
Ctrl+Enter copies. Pin/Unpin keeps the item in the list. Licence: Unicode License V3; the derived table and
its source hashes are documented in `third_party/Unicode/README.md` with `LICENSE.txt` alongside it.
The hashes are local provenance only; there is no download step.

## Mixed search order

Explicit `find:`, `do:`/`actions:`, `timer …`, `remind …` and exact window-name rows lead their results.
The web-search fallback (**Search the web for …**) is always last: it never outranks a matching AI,
selection-action or AI-command row, so Enter runs the matching row instead of opening a search tab.

## Snippets and text expansion

Snippets are managed in Settings (Snippets section) with name, keyword and text. Searchable in the palette
by name or keyword; Enter pastes, Ctrl+Enter copies. Limits: 200 snippets, 80-character name, 32-character
keyword (letters, digits, `-`, `_`), 8,000-character text; keywords are unique case-insensitively.

Placeholders `{date}`, `{time}` and `{clipboard}` are expanded in a single pass when the Paste/Copy action
runs, so replacement text is never scanned again. `{clipboard}` is read only for snippets that contain it.
The expanded result is limited to 32,000 characters; over that the paste fails instead of truncating.

Text expansion is **off by default**. When on, typing a keyword followed by **Space** replaces it in the
focused app. It requires the US English keyboard layout and an accessible, editable text field with a
native caret; the keyword plus trailing Space is verified through UIA TextPattern, and a collapsed caret
with no selection is required. It is skipped in password fields, elevated or unknown windows, unsupported
layouts/controls, when accessibility state is unknown, and while game mode is on. Extra input, modifiers, a
focus change, a stale key or a batch older than 250 ms cancels the replacement. The low-level keyboard hook
only buffers keys; decoding, UIA and injection run on a background worker, and the feature fails closed.
Automatic replacement is skipped if the expanded text exceeds 16,000 characters.

## Timers and reminders

Type `timer <length> [label]`, e.g. `timer 10m`, `timer 1h 30m tea` or `timer 25 min break`; a timer is
between 1 second and 24 hours. Type `remind <when> <text>`, with a clock time (`17:00`, `5pm`), `tomorrow
9:00` or a delay (`in 20m`). The reminder must be in the future within 30 days and the text 1-200
characters. Input times accept the current culture's 12/24 h forms; rows and notifications show 24 h.

`timers` and `reminders` list active items with time left. Enter cancels a row, Ctrl+Enter restarts a timer,
and `Cancel all timers` appears when two or more timers are running. Up to 50 active items are saved in
`palette-timers.json` in the FlowDesk data folder. When an item is due, a Windows notification titled
**Timer done** or **Reminder** shows its label or text with a **Snooze 5 min** action. At startup a missed
reminder fires once with `(missed at 17:00)` and past timers are dropped.

## Clipboard history

Memory-only by default, 50 items. Pins survive **Clear**, but turning clipboard history off drops all
items, pinned included. Capture respects the Windows privacy markers
(`ExcludeClipboardContentFromMonitorProcessing`, `CanIncludeInClipboardHistory`, `CanUploadToCloudClipboard`);
a failed marker read or unknown state skips the item, and FlowDesk's own writes are excluded.

Limits: 100 KB text, 4 MiB image, 16 MiB total, up to 100 file paths (fully qualified, non-control
characters, path text within 100 KB). Images must be uncompressed 24- or 32-bit DIBs. Duplicates replace
the older copy and keep its pin. Pinned items are never evicted.

Persistence across restarts is optional and **off by default**. When on, history is stored with Windows
DPAPI **CurrentUser** encryption in the FlowDesk data folder; there is no plaintext file and the temporary
write is encrypted too. Turning the option off deletes the saved file and queued saves cannot restore
it after opt-out; a failed save keeps history in memory and reports it. Image and file rows offer a local
Preview (decoded bitmap or full path list); nothing is launched or uploaded.

## AI on clipboard or text

Selected-text actions, editable AI command templates, paste-back, code-copy and Save as snippet are
documented in [AI questions in the palette](PALETTE-AI.md). Selection reads happen only on explicit actions,
never while searching. Direct UI Automation selection reads are tried first, then guarded Ctrl+C (also with
Windows history/sync on). The preview warns when Windows history may keep the copied text. Unsupported
clipboard formats still cause a safe refusal before copying; paste-back writes all three privacy markers.

Rows: **Summarise clipboard**, **Rewrite clipboard**, **Explain clipboard**, **Translate clipboard to…**,
plus the same actions on a text clipboard-history row. Nothing is read or sent when the row is highlighted.

First Enter opens a preview of what will be sent: the first three lines (up to 320 characters) and the
prompt size; a configured model name is shown. Nothing is sent yet. A second, fresh, plain Enter sends;
Esc cancels; Ctrl/Alt/Shift+Enter does not count, and a late or stale preview response is ignored. Without
an AI key the preview says so and offers no send.

For Translate, type the language in the palette query, e.g. `translate clipboard to German`, or edit the
language field in the preview (also available for a history item). Input over 24,000 characters or an invalid
language is rejected before sending.

## AI safe actions (fixed allow-list)

Entry points:

- Commands row: `ai safe actions <request>` (e.g. `ai safe actions lower brightness to 40`).
- AI mode: select **Plan safe actions** for the typed request, or begin with `do:` or `actions:` (e.g. `do: mute`). Questions starting with plain "Do ..." or "Actions ..." get normal answers.

The request is planned, never run while planning. The preview lists each action with plain names and
values; disallowed rows say **Not allowed** and are skipped. A plan runs only once, on a fresh plain Enter;
Esc cancels, and a late plan response is discarded. Each action is revalidated against a fresh catalogue
before it runs. Page names come from the curated ms-settings catalogue; app, workspace and layout names
must match exactly and be unique.

Safe actions send the names of your apps, workspaces, settings, monitors and running apps to the provider so it can plan.
Running apps use process display names only: no window titles or executable paths are sent. Several windows of one
app use its most recent visible window, as stated in the preview; two apps with the same name are refused.

| Allowed action | Value / range |
|---|---|
| `brightness` | `up`, `down`, or 0-100 (laptop panel via WMI only; external monitors unsupported) |
| `volume` | `up`, `down`, or 0-100 (default playback device) |
| `mute`, `do_not_disturb`, `game_mode` | `on` or `off` |
| `theme` | `light` or `dark` |
| `open_app`, `open_settings`, `open_workspace`, `switch_workspace`, `apply_layout` | exact catalogue name |
| `start_focus` | 1-240 minutes, mode `normal`; optional `blocked_apps` (1-10 unique app catalogue names, this session only) |
| `stop_focus`, `show_desktop` | no value |
| `snap_window` | exact running `app`; `position`: left, right, top, bottom, top_left, top_right, bottom_left, bottom_right, maximize, center |
| `move_window_to_monitor` | exact running `app`; `monitor`: next or a unique friendly monitor name |
| `focus_window` | exact running `app` |
| `minimize_other_windows` | optional running `app` to keep; FlowDesk is always kept |
| `save_workspace` | new name only, no overwrite; tool argument `name` (strict JSON actions use `workspace_name`) |
| `set_timer` | exactly one integer: `minutes` 1-1440 or `seconds` 1-86400; optional `label`, up to 200 characters |
| `set_reminder` | future local `at` in `yyyy-MM-ddTHH:mm`, at most 30 days away; required `text`, up to 200 characters |

Timer/reminder plans show their length or local day/time and text before you confirm. Planning includes the current
local date/time and UTC offset. Reminder times are checked again immediately before execution: a time that passed
while reviewing is skipped, never moved to tomorrow. Ambiguous or nonexistent daylight-saving times are refused.
A full timer list or a time that passes at execution reports a plain failure; later steps continue. These actions
use the same timer service, persistence and notifications as the normal palette timer commands.

Window actions never request elevation. A window that cannot be controlled reports **Failed: needs administrator**;
later steps still run. Save workspace uses the same capture, fit-to-monitor and live-window binding path as Save open
windows; unsupported captures are skipped. Browser tabs still need links supplied on the workspace page.
With `blocked_apps`, Focus uses that temporary app list instead of the saved profile's app rules for this session.
The saved profile is unchanged; saved blocked sites and break preferences still apply. An app without a safe executable
or packaged-app identity cannot be blocked from AI. Without `blocked_apps`, the saved profile is used as before.

At most 8 actions. The provider may answer with strict JSON or a complete Anthropic/OpenAI tool-call
envelope; partial deltas, unknown fields, duplicate keys and unknown actions are refused. There is no
shell, script, process, power, registry, file, network, import or arbitrary-settings path. External monitor
brightness is not implemented and reports as unsupported; use Windows Settings.

## Not verified / open points

AI file finding is described in [PALETTE-AI.md](PALETTE-AI.md#find-files-with-ai). It sends only the typed request and
today's date (plus fixed filter instructions), then executes a validated filter locally. Unknown keys, duplicate keys,
invalid dates, paths and search operators in filename terms are refused. No file names, paths or results go to AI.

- No runtime, UI or privacy-marker verification has been done for this document. One headless test bounds warm
  local tool/colour/emoji queries under 50 ms, and the `{clipboard}` read bound is unit-tested.
- Text expansion currently supports only the conservative US-English/accessibility subset above; do not
  describe it as working in every app or keyboard layout before the desktop checklist passes.
- Real-provider behaviour and key handling need a user-supplied key (see checklist).

## Desktop checklist for Opus

Run with the real keyboard and display; use only disposable windows for focus/paste tests.

1. Light, Dark and High Contrast themes; Windows display scaling at 200%; Narrator reads every new row,
   button and preview status.
2. Native clipboard with mixed payloads: text, DIB image, CF_HDROP files; set the three privacy markers on
   some items and confirm those are not captured; confirm FlowDesk copy/paste writes are not recaptured.
3. Enable encrypted persistence, capture items, then turn it off while a save is pending/restart: the
   saved file must be gone, no plaintext copy should remain, and history should stay memory-only.
4. Text expansion on: US standard layout in Notepad, a WinUI text field, a browser text field; then a
   password field, an elevated window, an unknown/unsupported control, a selection, a caret move mid-word,
   and game mode. Only the safe text-field cases should expand.
5. With a fake provider: a strict-JSON safe plan must show the rows and run nothing until a plain fresh
   Enter; Esc and a late response must not run anything.
6. Volume and laptop-panel brightness (up/down/set); confirm an external monitor reports unsupported
   brightness. Try unsupported/unknown actions and check they are skipped as "Not allowed".
7. Real-provider key smoke: summarise, rewrite, explain and translate; confirm the first Enter sends
   nothing and the second sends once. Requires the user's own key and consent.
