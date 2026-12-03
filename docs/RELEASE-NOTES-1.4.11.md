# FlowDesk 1.4.11

Smarter palette search: it remembers what you pick and forgives typos.

**Install or upgrade:** run `FlowDesk-1.4.11-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.11/GETTING-STARTED.md) for SmartScreen guidance.

## New

- **Search remembers your pick.** The result you choose for a search comes first the next time you type the same
  text. A shorter or slightly mistyped version of that text (`displa`, `dispaly`) uses the same pick. Your aliases
  still come first.
- **Typo-tolerant search.** Apps, settings and commands are found even with a wrong, missing, extra or swapped
  letter: `dispaly` finds Display, `microsfot edge` finds Microsoft Edge. One mistake is allowed from 4 letters, two
  from 8. Exact matches always rank higher.
- **Typo-tolerant file search.** When fewer than 5 files match exactly, file search (Everything or Windows Search)
  also shows names one typo away, below the exact hits. Recent files accept small typos too.

## Fixed

- Everything file search skips the Recycle Bin itself, so deleted files no longer take places in the result list.
