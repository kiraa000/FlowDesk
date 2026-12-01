# FlowDesk 1.4.5

AI web search now works with Anthropic and OpenAI too, not only DeepSeek.

**Install or upgrade:** run `FlowDesk-1.4.5-win-x64-setup.exe`, or click **Install now** when FlowDesk offers the
update. Your workspaces, settings and snippets are kept. Builds are unsigned; see
[GETTING-STARTED](https://github.com/kiraa000/FlowDesk/blob/v1.4.5/GETTING-STARTED.md) for SmartScreen guidance.

## New

- **AI web search with Anthropic and OpenAI.** Turn on **Search the web** in AI settings. Claude models (Anthropic)
  and OpenAI's own API (api.openai.com) can look things up before they answer. The palette shows
  **Searching the web…** while they search, and the answer ends with a **Sources** list. DeepSeek search works as
  before.

## Known limits

- OpenCode Go does not offer web search: it accepts the search request but answers without searching, so FlowDesk
  hides the switch for it.
- OpenRouter and other OpenAI-compatible servers (for example a local model) do not search.
- A search answer can take longer and, with Anthropic and OpenAI, costs extra per search on your provider account.
