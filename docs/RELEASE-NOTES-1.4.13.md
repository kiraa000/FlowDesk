# FlowDesk 1.4.13

`find:` now finds files by what they say, not only by their name.

**Install or upgrade:** run `FlowDesk-1.4.13-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.13/GETTING-STARTED.md) for SmartScreen guidance.

## New

- **Find files by what they say.** Type `find: the essay where I mentioned Morocco` in the palette and press Enter
  twice. FlowDesk looks for files whose name or text mentions Morocco.
  - Only your words and today's date go to your AI provider. File names, paths and file text never leave your PC.
  - With Windows Search on, FlowDesk uses its index, so Office files, PDFs and text files are found quickly.
  - With Windows Search off, FlowDesk reads Word, OpenDocument, PowerPoint, Excel and text files in Documents,
    Desktop, Downloads and OneDrive, only while you search. It writes no index or cache, skips hidden, system and
    cloud-only files (nothing is downloaded), code projects and build folders, and stops after 20 seconds.
    PDFs need Windows Search.
  - The line above the results says how the search ran, for example how many files were read.
