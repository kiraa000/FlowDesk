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
Only `http` and `https` links can open. HTML is displayed as text, not run.

Follow-ups include the latest successful questions and replies as context (at most 10 prior turns and 12,000
characters including the current question). Whole oldest turns are dropped first. Cancelled, empty or failed
answers are not sent as successful context. A current question is never cut to make room for history.
Closing the palette or choosing New question clears the thread. Conversations are not saved to disk.
Clipboard previews keep their existing copy/preview keys and are not added to AI conversation history.
