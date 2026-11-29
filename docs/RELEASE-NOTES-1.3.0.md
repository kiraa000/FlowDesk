# FlowDesk 1.3.0

This release turns the command palette into a full workspace tool: window actions, clipboard history, snippets,
colour and emoji tools, offline developer tools, more AI providers and confirmable AI safe actions.

**Install or upgrade:** run `FlowDesk-1.3.0-win-x64-setup.exe`. The installer upgrades 1.2.x in place and keeps
your workspaces, settings and snippets. Builds are unsigned; see [GETTING-STARTED](../GETTING-STARTED.md) for
setup and SmartScreen guidance.

## New

- **Palette v3.** Search apps, windows, files, bookmarks, settings and workspaces, or type a prefix for windows,
  files, bookmarks, web, calculator, AI, colour, emoji, snippets and developer tools. Results are grouped, and
  pins and aliases keep favourite rows on top.
- **Window actions.** Pick a window and switch to it, snap it to a half or quarter, move it to another monitor or
  desktop, copy its title, or end its process after a short confirmation.
- **Clipboard history (Win+Alt+V).** Opt-in, memory-only text history with pins, image and file previews, and
  guarded paste-back. Optional persistence is encrypted with Windows DPAPI for the current user and off by default.
- **Snippets and text expansion.** Save named snippets and search them in the palette; Enter pastes and Ctrl+Enter
  copies. Optional keyword expansion replaces a keyword plus Space in the focused app (off by default).
- **Colour, emoji and developer tools.** Convert hex/RGB/HSL colours, search Unicode emoji and symbols, and run
  offline Base64, URL, hash, JSON, case and timestamp tools. Nothing is fetched at run time.
- **AI providers.** Choose Anthropic, OpenAI-compatible, OpenRouter or DeepSeek, each with its own model, endpoint
  and key stored in Windows Credential Manager. AI text actions preview what will be sent and send only on a
  second, deliberate Enter.
- **AI safe actions.** Ask for an outcome in plain language; FlowDesk plans only from a fixed allow-list, shows
  every step, and runs it only after a fresh plain Enter. The plan request sends the names of your apps,
  workspaces and settings to the provider so it can plan.
- **Shell output pane.** Explicit Run commands can show bounded output in the palette, with copy and cancel.

## Improved

- App icons are resolved once and cached, so the palette and lists show real app icons without starting apps.
- Workspace capture, restore and switching are safer: owned windows stay with their workspace, saved positions
  replace a stale session snapshot at the next open, and a desktop created for a restore is removed when unused.
- Advanced tool cards show detection and retry failures on every card; import previews describe network custom
  commands truthfully.
- Palette confirmations, streaming AI answers, pins, aliases and settings transfer are bounded and easier to cancel.

## Fixed

- **Same-title windows no longer swap between workspaces** (issue #17). Ties are broken by the saved monitor and
  placement, and a window belongs to one workspace. Contributed by JianHua-Deng (#20).
- **One FlowDesk per data folder**, even when it is started from another folder (issue #1). A second launch hands
  over to the running copy and exits. Contributed by JianHua-Deng (#21).
- A bare Enter on the empty palette list no longer sleeps, hibernates, signs out, restarts or shuts down without a
  confirmation; typing a query behaves as before.
- A custom command argument like `"prefix {query}"` is no longer quoted a second time inside the quotes.
- A failed AI `open_settings` action is reported as failed instead of counting as succeeded.
- Focus, Calm undo, hotkey hooks, emoji grouping, HSL output, thread-list blocks, default-browser launches and the
  end-process prompt got smaller correctness fixes found in live testing.

## Known limits

- Microsoft Store (packaged) apps are not fully supported yet (issue #16).
- Browser tabs cannot be read, so exact open tabs are not restored (issue #18); website items reopen their links.
- Windows of apps running as administrator can't be moved unless FlowDesk also runs as administrator.
