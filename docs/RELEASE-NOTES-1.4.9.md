# FlowDesk 1.4.9

The command palette does much more, especially with AI.

**Install or upgrade:** run `FlowDesk-1.4.9-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.9/GETTING-STARTED.md) for SmartScreen guidance.

## New

- **AI on selected text.** Select text in any app, open the palette (Win+Alt+Space) and choose **Rewrite
  selection**, **Fix spelling and grammar**, **Make shorter**, **Make more formal**, **Translate selection to…**,
  **Explain selection** or **Summarise selection**.
  - You see the text first. Nothing is sent until you press Enter a second time.
  - **Replace selection** puts the result back where the text was. Your clipboard is restored afterwards.
  - FlowDesk reads the selection directly where the app allows it. Otherwise it uses Ctrl+C and tells you, because
    Windows clipboard history (Win+V) may keep that copy.
- **Your own AI commands.** Settings > palette AI > **AI commands**: save prompts such as "Fix spelling" or
  "Reply to this message" with `{selection}`, `{clipboard}` or `{query}`. Choose whether the result is shown,
  replaces the selection or is copied. Find them by name or keyword in the palette. Four editable examples are
  included.
- **Answer actions.** On an AI answer: **Paste into** the app you came from, **Copy code** (one entry per code
  block), and **Save as snippet**.
- **More AI actions.** Start with `do:` (for example `do: put Notepad left`) or choose **Plan safe actions**:
  - snap an app window, move it to another monitor, bring it to the front, or minimize other windows;
  - save your open windows as a new workspace (an existing name is never replaced);
  - start Focus with blocked apps for that session only;
  - set a timer or a reminder.

  The plan is shown first and runs once, only after you press Enter. Windows that need administrator rights are
  skipped. To plan, the AI receives the names of your running apps and monitors, never window titles or paths.
- **Timers and reminders.** `timer 10m tea`, `timer 1h 30m`, `remind 17:00 call mom`, `remind tomorrow 9:00 send
  report`. A Windows notification comes at the time, with **Snooze 5 min**. Type `timers` or `reminders` to see,
  restart or cancel them. They survive a restart; a reminder missed while FlowDesk was closed shows once.
- **Find files with AI.** Type `find: pdf files from last week`. Only your words and today's date go to the AI. The
  search runs on your PC with Windows Search or Everything, and a line above the results shows what was searched.
- **Attachments.** Attach text and code files, images, and PDFs (Anthropic and OpenAI) to an AI question:
  **Attach file**, Ctrl+O, drag and drop, Ctrl+V for an image, or **Ask AI about this file** on a file result.
  Providers that cannot read a type say so before anything is sent. Only file names are sent, never paths.
- **Recent chats.** AI conversations are now saved on this PC, encrypted for your Windows account. In AI mode,
  **Recent chats** lists them; open one to read it or continue it. Turn **Save AI conversations** off or use
  **Clear all** in AI settings. Conversations are never part of a settings export.

## Fixed before release
- **Replace selection** and **Paste into app** fall back to Copy when the app did not take the text, and never
  overwrite something you copied in the meantime.
- Reminders keep the right time across daylight-saving changes. A timer or reminder whose notification cannot be
  shown is kept as missed instead of lost.
- Long selected-text questions are saved to Recent chats, and one damaged record no longer clears the whole history.
- Importing settings no longer turns **Save AI conversations** back on.
- AI actions never control administrator windows, even when FlowDesk runs as administrator.
