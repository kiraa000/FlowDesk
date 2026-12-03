# FlowDesk 1.4.14

`find:` now reads PDFs too.

**Install or upgrade:** run `FlowDesk-1.4.14-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.14/GETTING-STARTED.md) for SmartScreen guidance.

## New

- **`find:` reads PDFs.** Type `find: the assignment where I mentioned Morocco` and FlowDesk also looks inside PDFs
  in Documents, Desktop, Downloads and OneDrive, together with Word, OpenDocument, PowerPoint, Excel, .txt, .md, .csv
  and .rtf files.
  - Files are read only while you search. Nothing is written to disk, and cloud-only files are skipped.
  - Only your words and today's date go to your AI provider. File names, paths and file text stay on your PC.
  - Scanned PDFs without a text layer are not matched.
  - PDF text uses PdfPig (Apache License 2.0); its licence ships in `ThirdPartyLicenses`.
