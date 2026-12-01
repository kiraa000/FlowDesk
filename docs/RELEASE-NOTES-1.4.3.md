# FlowDesk 1.4.3

AI answers can search the web with DeepSeek, and a Windows-key tap reliably opens the command palette again.

**Install or upgrade:** run `FlowDesk-1.4.3-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.3/GETTING-STARTED.md) for SmartScreen guidance.

## New

- **Web search in AI answers (DeepSeek).** DeepSeek can search the web to answer. The palette shows
  **Searching the web…** while it searches, and the answer ends with a **Sources** list of links. DeepSeek does not
  charge for the search itself; the answer uses normal tokens. Turn it off with **Search the web** in AI settings.
  Safe actions (`do:`) and text actions never search.

## Fixed

- **Windows-key tap opened Start.** Sometimes a tap opened Start instead of the command palette, and kept doing so
  until you locked the PC or restarted FlowDesk. Keys that other programs send while they type text no longer block
  the tap. Win taps from key remappers (for example PowerToys) still open the palette.
- **Light line at the top of the window.** In dark mode, a thin light line showed along the top edge of the FlowDesk
  window. The window frame now follows the app theme.
- **Run check-up** (Calm Windows) now shows that it ran: the progress bar stays visible briefly and the page says
  **Checked just now**. Before, a click often looked like it did nothing.

## Known limits

- Web search is available for DeepSeek only. Other providers answer without searching.
- Exact open browser tabs are not restored; website items reopen their links.
- Windows running as administrator may not be moved.
