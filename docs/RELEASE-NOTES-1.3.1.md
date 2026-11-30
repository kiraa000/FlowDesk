# FlowDesk 1.3.1

A fix release for 1.3.0, from an independent review of the new code. Updating is recommended.

**Install or upgrade:** run `FlowDesk-1.3.1-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.3.1/GETTING-STARTED.md) for SmartScreen guidance.

## Security

- Icons never come from network or device paths. An imported pin could name an icon on a remote share, and simply
  showing that pin made Windows contact the host.

## Fixed

- **AI questions that start with "Do ..." get a normal answer again.** Safe actions now start with `do:`,
  `actions` or `safe actions` (for example `do: mute`).
- **Shortcuts and text expansion recover** when Windows removes only the keyboard or only the mouse hook.
- **Pinned snippets work.** Tool, colour and emoji results can no longer be pinned or given an alias (emoji keep
  their own Pin), and the unusable pins 1.3.0 could save are removed.
- One failed text expansion no longer turns the feature off until restart; you see a short notice instead.
- FlowDesk starts even when its lock file cannot be created.
- Starting FlowDesk while it is still closing opens it once the old copy has exited.
- A snippet whose `{clipboard}` text is too long says so, instead of "the app or file may be missing".
- Settings export and import include your snippets. Text expansion stays off on the new PC until you turn it on.
- `sha256 hash hello` and the other "*algorithm* hash" forms hash "hello", not "hash hello".
- **Copy file** is kept out of Windows clipboard history, like every other FlowDesk copy.
- An AI plan that the provider wraps in a code block is accepted.

## Known limits

- Microsoft Store (packaged) apps are not fully supported yet (issue #16).
- Exact open browser tabs are not restored (issue #18); website items reopen their links.
- A keyboard or mouse hook that Windows removes while you only use the other device can take up to about two and
  a half minutes to come back.
