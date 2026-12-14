# FlowDesk 2.0.0

One big update. It replaces versions 1.4.8 to 1.4.14 and adds more fixes.

**Install or upgrade:** run `FlowDesk-2.0.0-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v2.0.0/GETTING-STARTED.md) for SmartScreen guidance.

## New

### AI in the palette
- **AI on selected text.** Select text in any app, open the palette (Win+Alt+Space) and rewrite, fix, shorten,
  translate, explain or summarise it. You see the text first, and nothing is sent until you press Enter a second time.
  **Replace selection** puts the result back, and your clipboard is restored.
- **Your own AI commands.** Save prompts with `{selection}`, `{clipboard}` or `{query}`, and find them by name.
- **More AI actions.** Start with `do:` to snap or move app windows, save your open windows as a workspace, start Focus,
  or set timers and reminders. The plan is shown first and runs only after you press Enter.
- **Answer actions and attachments.** Paste an answer into the app you came from, copy its code or save it as a
  snippet. Attach text files, images and, where the provider supports it, PDFs.
- **Recent chats.** AI conversations are saved on this PC, encrypted. You can turn this off or clear them.

### Search
- **Find files by what they say.** `find: the essay where I mentioned Morocco` looks inside Word, OpenDocument,
  PowerPoint, Excel, text and PDF files in Documents, Desktop, Downloads and OneDrive. Files are read only while you
  search, and file names and text stay on your PC. Scanned PDFs without a text layer are not matched.
- **Typo-tolerant search.** `dispaly` finds Display. This works for apps, settings, commands and files.
- **Search remembers your pick.** The result you choose comes first the next time. **Clear memory** is in
  Settings > Command palette options.

### Timers and reminders
- `timer 10m tea` or `remind 17:00 call mom`. A Windows notification comes at the time, with **Snooze 5 min**.

## Fixed

- **Reopen my last tabs** is back. Choose it for each browser in a workspace.
- **Arrange open windows** no longer fails when another dialog is open, and it follows your FlowDesk theme.
- Asking the AI for a solid background colour now works when a picture is showing. **Undo** brings the picture back.
- Workspaces with zones no longer report a failed placement on the first desktop when desktop switching is unavailable.
- Keyboard focus returns to the workspace you opened.
- Files in the Recycle Bin no longer show up in file search, AI file finding or recent files.
- **End process** is no longer offered for File Explorer, because that would also close the taskbar and desktop.
- Image and PDF attachments work with newer Claude and GPT models.

## Removed

- The **FlowPlus** preview page. It was a demo, nothing was for sale, and no feature depended on it.
