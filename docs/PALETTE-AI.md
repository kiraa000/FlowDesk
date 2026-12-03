# AI questions in the palette

Type `ai ` and your question, then press **Enter**. After the answer, the same input accepts a follow-up.
Only Enter sends a request; typing a draft sends nothing. While an answer streams, you can draft the next question,
but wait until the answer ends before sending it.

- **Enter** in the input: send the question or follow-up.
- **Esc** while answering: cancel this answer. Esc again returns to search.
- **Ctrl+N** or **New question**: clear the conversation and start a separate question.
- **Ctrl+K**: answer actions, including Copy answer, Copy question, Ask again and Open in browser chat.
- **Tab**: move between the input, links and buttons. Enter on a link opens it in your default browser.

The answer view shows questions and replies in order. It scrolls to new text only while you are near the bottom,
so you can scroll up to read earlier turns. Answers support headings, lists, quotes, code, simple tables and web links.
Only `http` and `https` links can open. HTML is displayed as text, not run. A selection action or AI command shows
its action name plus a short quote of the input instead of the internal prompt; the full prompt is still what is sent.

Follow-ups include the latest successful questions and replies as context (at most 10 prior turns and 12,000
characters including the current question). Whole oldest turns are dropped first. Cancelled, empty or failed
answers are not sent as successful context. A current question is never cut to make room for history.
Closing the palette or choosing New question clears the active view. Finished answers are saved locally by default;
you can reopen the conversation from Recent chats.
Clipboard previews keep their existing copy/preview keys and are not added to AI conversation history.

## Attachments

In AI mode, choose **Attach file** or press **Ctrl+O**, drag files onto the palette, or paste an image into the input.
File results and clipboard-history image/file rows offer **Ask AI about this file** in their action menu.
Up to five attachments appear above the input with their name and size; a clipboard image shows its real size or just
its name when the size is unavailable. Tab to an attachment and press **Delete**,
or click its remove button, to remove it. File contents are not read or sent until you submit your question with Enter.

- UTF-8 or UTF-16 text/code: 200 KB per file, 400 KB total, inlined with only the file name. UTF-16 is detected
  from its byte-order mark or an unambiguous ASCII/Latin byte pattern; ambiguous UTF-16 needs a byte-order mark.
- PNG, JPEG, GIF or WebP: 5 MB per file. Images are converted locally to PNG and downscaled to 2048 pixels on the
  long side (the first frame for animated images). Exceptionally large decoded images are refused.
- PDF: 10 MB per file, sent as a native document to Anthropic Claude or supported GPT models on api.openai.com.
- Images require a known vision-capable Claude or GPT model. OpenRouter/OpenCode Go use chat image blocks for these
  known models. DeepSeek, unknown models and unknown compatible endpoints are text-only; unsupported attachments
  are refused before sending. Choose another provider in Settings to use images or PDFs.

Only the current submission includes attachment content. Follow-ups include a short attachment-name note instead;
reattach a file if you want the model to read it again. Files are not copied into conversation history. Answers may
quote file content, however, and those answers are saved as part of the conversation when saving is enabled.

## Saved conversations

AI mode shows **Recent chats** when the input is empty. Type **ai history** or **chats** to list them; add text to
filter by its visible title, question, answer or attachment name. Titles use the action name and a short input quote
for selection actions and AI commands, so the internal prompt is not shown as the chat title. Enter reopens a chat
without sending anything. A follow-up continues
with the normal context budget and your currently configured provider. **Ctrl+N** / **New question** starts a new chat.
Use a row's action menu to **Delete** or **Copy conversation** as Markdown.

Up to 100 conversations are kept in `ai-conversations.dpapi` in the
FlowDesk data folder (normally `%LOCALAPPDATA%\FlowDesk`; Settings can open that folder). Windows DPAPI CurrentUser
encryption protects the file and temporary writes. Saved data contains questions, answers, provider/model, time and
attachment names only, never attachment bytes or source paths. If a user types a path into a question or a model
quotes one in an answer, that text is naturally part of the saved conversation. A corrupt or undecryptable file
starts empty and is retained as an encrypted `.bad` copy for recovery.

Settings → palette AI → **Save AI conversations** is on by default. Turning it off stops saving without deleting
existing chats. **Clear all** asks for confirmation and deletes the saved history, including its damaged copy.
Only the saving preference travels in settings exports; conversation history never does.

## Reviewed desktop actions

Choose **Plan safe actions**, or use `do:` for requests such as “put Notepad left and Edge right”,
“move Notepad to the next monitor”, or “save open windows as workspace Study”. Review the plain-language plan,
then press a fresh Enter to apply it once. Escape cancels. Up to eight steps are rechecked before execution.
Saving creates a new workspace and refuses an existing name. Windows that require administrator access are skipped
with a failure message; later steps continue. Running process display names and friendly monitor names are sent for
planning along with the existing app/workspace/settings catalogues, but never window titles or executable paths.

Focus plans may optionally name up to ten blocked apps from the app catalogue for this session only. The normal
Focus watcher supports a separate settings snapshot, so the saved app rules, length and strictness are not changed.

Safe action plans also support timers and reminders: for example, `do: set a 10 minute timer for tea` or
`do: remind me tomorrow at 17:00 to call mom`. Review the length, local date/time and label, then press Enter once
more to create it. Timers range from 1 second to 24 hours; reminders must be in the future and within 30 days.
Passed reminder times are skipped on revalidation; they are not rescheduled silently. Planning receives your current
local date/time and UTC offset. All existing eight-action, preview, cancellation and fresh-Enter rules still apply.

## Find files with AI

Type `find: pdf files about physics from last week`, or choose **Find files** in AI mode. A normal palette search
that mentions files, documents or similar also offers **Find files with AI**. Typing and highlighting send nothing.
Enter opens a preview of your words and today's date; a second fresh Enter sends the request. Escape cancels.

The provider translates those words to a strict filter. No file names, paths, results, app catalogue, conversation
or PC information are added to the request—even when Share PC info is on. The resulting filter is searched locally
with Everything or Windows Search, not an AI web search. Enable the Files source and have one backend available.

The line above the normal file results shows what was searched. Enter opens a file; Ctrl+Enter reveals it in Explorer;
Ctrl+Y previews it. Editing the search leaves the AI results and returns to ordinary search; nothing is resent.
Words about what a file says or is about become content terms, e.g. `find: the essay where I mentioned Morocco`.
A file matches when its name or its indexed text contains every content term (at most five). Text search uses the
Windows Search index when it is available, even when Everything is running, so it finds Office files, PDFs and text
files in indexed folders. Without Windows Search, FlowDesk reads the files itself, only while this search runs:
.txt, .md, .csv, .rtf, .pdf, .docx, .odt, .pptx and .xlsx files in Documents, Desktop, Downloads and OneDrive (or the
folders you named). It writes no index or cache, skips hidden, system and cloud-only files (nothing is downloaded),
code projects (folders with .git) and build or package folders, and stops after 20 seconds or 5,000 files read. PDFs
are read from their text layer (first 300 pages); scanned PDFs without text are not matched. The line above the results
says how many files were read. PDF text uses PdfPig (Apache License 2.0). For file types it cannot read, such as
images, content terms only match file names and the line above the results says so. Invalid or ambiguous filters are refused, not run as raw search syntax. Dates use an inclusive start and exclusive end.
The default scope is your user profile; optional Documents, Downloads, Desktop, Pictures, Music or Videos scopes use
Windows known folders, including redirected locations. Results are limited to 80 files.

## Selected text

Choose Rewrite selection, Fix spelling and grammar, Make shorter, Make more formal, Translate selection to…,
Explain selection or Summarise selection. Only choosing an action reads the selection in the previous app.
Review the preview, then press a fresh Enter to send. Rewrite results offer Replace selection, Copy and
Ask a follow-up; Explain and Summarise stay in the answer view. Replacement checks that the same text is
still selected. A missing/elevated target, changed selection or rejected paste always ends in a visible Copy
notice instead of silently closing.

Selection capture first tries UI Automation on the previous app's focused control, off the UI thread with
a 700 ms wait limit. It reads only a non-collapsed selected text range, never the control's whole value.
A successful direct read does not touch the clipboard or activate the previous app. Set
`FLOWDESK_SELECTION_DIAGNOSTICS_LOG` to a file path to log stage names and elapsed milliseconds only (never
selected text) while diagnosing a capture.

If direct reading is unavailable, empty or times out, FlowDesk temporarily focuses the previous app and
uses guarded Ctrl+C. This also works with Windows clipboard history or sync on. The preview then says:
“Read with Ctrl+C. Windows clipboard history may keep this text.” An external app's copy cannot carry
FlowDesk's privacy markers. FlowDesk suppresses its own history during the transaction and restores
backed-up clipboard formats, including bitmap/DIB images, HTML, RTF and files. Unsupported formats are
refused before copying. With no selection, Enter offers a clipboard preview instead. Nothing is sent automatically.
After any capture that moved the foreground, the palette must get it back; if it cannot, the preview is
cancelled with a notice so the next Enter can never reach the previous app.

## Your AI commands

Settings → palette AI → AI commands has Add, Edit, Delete and Move up/down. Each command has a name,
multi-line prompt, optional keyword, an input (Selected text, Clipboard or Typed text only), and a result
(Show answer, Replace selection or Copy). Search its name or keyword in the palette. In Commands mode, text
after the full name or keyword fills `{query}`; `{selection}` and `{clipboard}` require the matching input
type. In AI mode free text stays an ordinary question: **Ask AI** is first, and a command leads only when
the query is exactly its name or keyword (a `{query}` tail is offered just below Ask AI).
Expansion is single-pass. Every command previews before a second fresh Enter sends anything.

Four editable examples appear once: Fix spelling, Make shorter, Reply to this message and Explain this code.
Deleting them is permanent unless you import them again. Commands can be pinned and travel in settings
exports; Add import keeps local commands on id/name/keyword clashes, while Replace uses the imported list.
Limits: 100 commands, 80-character name, 32-character keyword, 8,000-character prompt, 24,000-character
input and 32,000-character expanded prompt. Copy results copy only after a successful complete answer.

## Answer actions

Completed AI answers and text-action results have buttons and Ctrl+K actions for **Paste into <app>**,
where `<app>` is the same friendly name the window list uses (for example "Paste into Microsoft Edge"),
**Copy code** and **Save as snippet**. Paste returns to the app that was in front when the palette opened,
uses a temporary excluded clipboard write, restores the previous formats, and closes the palette. A gone
or elevated app, or a rejected paste, ends in a visible Copy notice. Copy deliberately changes the clipboard.
Both Replace selection and Paste into the previous app write `ExcludeClipboardContentFromMonitorProcessing`=1,
`CanIncludeInClipboardHistory`=0 and `CanUploadToCloudClipboard`=0 before exposing the answer text.

One fenced code block gives Copy code; several give a separate numbered entry with each language tag.
Save as snippet opens the normal snippet editor with the answer text and a name based on the question.
Choose a keyword, edit as needed and press Save; nothing is saved silently. The existing 8,000-character
snippet limit still applies. Streaming answers have no new result actions until they finish.
