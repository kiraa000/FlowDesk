# FlowDesk 1.4.10

A small fix release.

**Install or upgrade:** run `FlowDesk-1.4.10-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.10/GETTING-STARTED.md) for SmartScreen guidance.

## Fixed

- Files in the Recycle Bin no longer show up in palette file search, AI file finding or recent files.
- **End process** is no longer offered for File Explorer windows, and FlowDesk refuses to end Windows Explorer,
  because that would also close the taskbar and desktop.
- **End process** no longer refuses a normal app by mistake around daylight-saving changes.
- Image and PDF attachments now work with newer Claude models (Opus 5, Fable, Haiku 5) and GPT-5.x models.
- A missed timer without a name now says "Timer finished" in its notification.
