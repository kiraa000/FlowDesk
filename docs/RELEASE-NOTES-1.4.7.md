# FlowDesk 1.4.7

AI settings changes from the palette work again.

**Install or upgrade:** run `FlowDesk-1.4.7-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.7/GETTING-STARTED.md) for SmartScreen guidance.

## Fixed

- **AI settings changes apply again.** Asking the palette for a setting change (for example "change to light mode")
  showed a plan, but pressing Enter only said **Stopped** and asked you to undo first. A pointer size or style change
  could fail even though Windows had applied it, and its saved Undo could never finish, so every later change was
  refused. Pointer changes now apply, and **Undo AI settings changes** clears.
- **More than one AI settings change.** After one change applied, the next one (light mode, then dark mode) was
  refused until you used Undo. A new change now joins the saved Undo, and **Undo AI settings changes** still returns
  to your settings from before the first AI change. A setting you change back to how it was leaves nothing to undo.

## Upgrading from 1.4.6

If 1.4.6 kept refusing AI settings changes, nothing else is needed: the next change you ask for applies. If you want
the old settings back, search **Undo AI settings changes** in the palette.
