using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Anthropic;
using Anthropic.Models.Messages;

namespace FlowDesk.Core.Palette;

public static class AiRequestBuilder
{
    /// <summary>Closed desktop planner schemas in either provider's complete-tool-call format.
    /// The text planner includes these schemas too; it does not enable executable provider tools.</summary>
    public static string DesktopActionToolSchemas(bool anthropic)
    {
        var tools = new JsonArray();
        foreach (string name in new[] { "snap_window", "move_window_to_monitor", "focus_window", "minimize_other_windows", "save_workspace" })
        {
            var properties = new JsonObject();
            var required = new JsonArray();
            void Text(string key, bool needed = true)
            {
                properties[key] = new JsonObject { ["type"] = "string" };
                if (needed) required.Add(key);
            }
            if (name == "save_workspace") Text("name");
            else Text("app", name != "minimize_other_windows");
            if (name == "snap_window")
            {
                Text("position");
                properties["position"]!["enum"] = new JsonArray(AiDesktopActions.Positions.Select(p => (JsonNode?)JsonValue.Create(p)).ToArray());
            }
            if (name == "move_window_to_monitor") Text("monitor");
            var schema = new JsonObject { ["type"] = "object", ["properties"] = properties,
                ["required"] = required, ["additionalProperties"] = false };
            tools.Add(anthropic ? new JsonObject { ["name"] = name, ["input_schema"] = schema } :
                new JsonObject { ["type"] = "function", ["function"] = new JsonObject { ["name"] = name, ["parameters"] = schema } });
        }
        var focus = JsonNode.Parse("""
            {"name":"start_focus","parameters":{"type":"object","properties":{"value":{"type":"integer","minimum":1,"maximum":240},"mode":{"type":"string","enum":["normal"]},"blocked_apps":{"type":"array","items":{"type":"string"},"minItems":1,"maxItems":10,"uniqueItems":true}},"required":["value","mode"],"additionalProperties":false}}
            """)!.AsObject();
        if (anthropic)
        {
            var schema = focus["parameters"]!.DeepClone(); focus.Remove("parameters"); focus["input_schema"] = schema;
            tools.Add(focus);
        }
        else tools.Add(new JsonObject { ["type"] = "function", ["function"] = focus });
        foreach (var tool in AiTimerActions.ToolSchemas(anthropic)) tools.Add(tool!.DeepClone());
        return tools.ToJsonString();
    }
    // Credentials never enter request parameters/bodies, settings, error strings or their ToString().
    public static IReadOnlyList<AiTurn> History(string question, IReadOnlyList<AiTurn>? history)
    {
        var kept = new List<AiTurn>();
        int length = question.Length;
        foreach (var turn in (history ?? []).Reverse().Take(10))
        {
            if (turn.Status.Length > 0 || turn.Answer.Length == 0) continue;
            if ((long)length + turn.ContextQuestion.Length + turn.Answer.Length > 12000) break;
            kept.Add(turn with { Question = turn.ContextQuestion, AttachmentNote = "" }); length += turn.ContextQuestion.Length + turn.Answer.Length;
        }
        kept.Reverse(); return kept;
    }
    /// <summary>Web search answers allow up to five searches; Claude decides how many it needs.</summary>
    internal const int MaxSearches = 5;
    public static MessageCreateParams Anthropic(AiOptions options, string question, IReadOnlyList<AiTurn>? history = null,
        bool webSearch = false, DateTimeOffset? today = null, string agent = "")
    {
        var messages = History(question, history).SelectMany(t => new MessageParam[]
            { new UserMessageParam { Content = t.Question }, new AssistantMessageParam { Content = t.Answer } })
            .Append(new UserMessageParam { Content = question }).ToArray();
        if (!webSearch)
            return new()
            {
                Model = options.Model, MaxTokens = 2048, System = AiAgentInstructions.Compose(agent, AiRules.SystemPrompt),
                OutputConfig = new OutputConfig { Effort = Effort.Low }, Messages = messages
            };
        // Searching answers get more room: result pages and citations are part of the output budget.
        ToolUnion tool = AiRules.AnthropicDynamicSearch(options.Model)
            ? new ToolUnion(new WebSearchTool20260209 { MaxUses = MaxSearches })
            : new ToolUnion(new WebSearchTool20250305 { MaxUses = MaxSearches });
        return new()
        {
            Model = options.Model, MaxTokens = 4096, System = AiAgentInstructions.Compose(agent, DatedSystemPrompt(today)),
            OutputConfig = new OutputConfig { Effort = Effort.Low }, Messages = messages, Tools = [tool]
        };
    }
    /// <summary>
    /// Server-side web search for an ordinary answer, when the setting is on and the provider, endpoint and model
    /// support it (<see cref="AiRules.SearchesWeb"/>). Safe actions and text actions never search.
    /// </summary>
    public static bool UsesWebSearch(AiOptions options, bool ordinaryAnswer) =>
        ordinaryAnswer && options.SearchWeb && AiRules.SearchesWeb(options);
    /// <summary>True when the search goes through OpenAI's Responses API instead of Chat Completions.</summary>
    public static bool UsesResponsesApi(AiOptions options, bool webSearch) =>
        webSearch && options.Provider == AiProviderKind.OpenAICompatible && AiRules.IsOpenAIApi(options.BaseUrl);
    // Search answers are dated locally so the model does not fall back to its training cutoff.
    private static string DatedSystemPrompt(DateTimeOffset? today) =>
        AiRules.SystemPrompt + " Today is " + (today ?? DateTimeOffset.Now).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".";
    /// <summary>OpenAI Responses API request with the hosted web_search tool (streamed, never stored).</summary>
    public static string OpenAIResponses(AiOptions options, string question, IReadOnlyList<AiTurn>? history = null,
        DateTimeOffset? today = null, string agent = "") => JsonSerializer.Serialize(new
    {
        model = options.Model, stream = true, store = false, max_output_tokens = 4096,
        instructions = AiAgentInstructions.Compose(agent, DatedSystemPrompt(today)),
        input = History(question, history).SelectMany(t => new[] { new { role = "user", content = t.Question }, new { role = "assistant", content = t.Answer } })
            .Append(new { role = "user", content = question }),
        tools = new[] { new { type = "web_search" } }
    });
    public static string OpenAI(AiOptions options, string question, IReadOnlyList<AiTurn>? history = null,
        bool webSearch = false, DateTimeOffset? today = null, string agent = "")
    {
        string system = AiAgentInstructions.Compose(agent, webSearch ? DatedSystemPrompt(today) : AiRules.SystemPrompt);
        string json = JsonSerializer.Serialize(new
        {
            model = options.Model, stream = true, max_tokens = 2048,
            messages = new[] { new { role = "system", content = system } }
                .Concat(History(question, history).SelectMany(t => new[] { new { role = "user", content = t.Question }, new { role = "assistant", content = t.Answer } }))
                .Append(new { role = "user", content = question })
        });
        if (!webSearch) return json;
        // Built from the plain JSON so every other request stays byte-identical.
        var payload = JsonNode.Parse(json)!.AsObject();
        payload["tools"] = new JsonArray(
            new JsonObject { ["type"] = "deepseek_web_search" },
            new JsonObject { ["type"] = "deepseek_read_url" });
        return payload.ToJsonString();
    }
    public static IReadOnlyList<AiChunk> ParseOpenAI(string data, Action<string>? shape = null)
    {
        try
        {
            using var json = JsonDocument.Parse(data); var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
            shape?.Invoke(Shape(root));
            if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null) throw ProviderError(error);
            bool hasChoices = root.TryGetProperty("choices", out var choices);
            if (hasChoices && choices.ValueKind != JsonValueKind.Array) throw new JsonException();
            var result = new List<AiChunk>();
            if (!hasChoices || choices.GetArrayLength() == 0)
            {
                // A chunk may carry its server-tool event (and citations) at the root, without choices.
                if (ServerToolEvent(root) is { } rootType)
                {
                    if (rootType == "call_started") result.Add(new("", AiRules.WebSearchStatus));
                    else if (rootType == "call_completed") result.Add(new("", ""));
                }
                if (root.TryGetProperty("annotations", out var rootAnnotations) && Sources(rootAnnotations) is { } rootSources)
                    result.Add(new(rootSources));
                return result;
            }
            var choice = choices[0];
            if (choice.ValueKind != JsonValueKind.Object) throw new JsonException();
            if (choice.TryGetProperty("error", out var choiceError) && choiceError.ValueKind != JsonValueKind.Null) throw ProviderError(choiceError);
            // reasoning_content (DeepSeek) and reasoning/reasoning_details (OpenRouter) are
            // deliberately ignored. Only the public answer's delta.content can reach the UI.
            bool hasDelta = choice.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object;
            string? answerText = hasDelta && delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String
                ? content.GetString() ?? "" : null;
            bool hasContent = answerText is not null;
            if (hasContent) result.Add(new(answerText!));
            // Server-tool progress carries no answer text. Providers put it at the chunk root, on the
            // choice or inside delta, so accept all three. call_started shows a short status until the
            // first content; call_completed clears it back to answering.
            string? eventType = ServerToolEvent(root) ?? ServerToolEvent(choice) ?? (hasDelta ? ServerToolEvent(delta) : null);
            if (eventType is not null)
            {
                if (eventType == "call_started" && !hasContent) result.Add(new("", AiRules.WebSearchStatus));
                else if (eventType == "call_completed") result.Add(new("", ""));
            }
            if (choice.TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String)
            {
                if (reason.GetString() == "error") throw StatusError(400);
                if (reason.GetString() == "length") result.Add(new("\n\nThe answer reached its length limit."));
                if (reason.GetString() == "content_filter") result.Add(new("\n\nThe provider declined to answer this question."));
            }
            // Citations arrive on the final chunk (inside delta, or choice/root as a fallback) and always
            // close the answer, after any finish note.
            JsonElement annotations = default;
            bool hasAnnotations = hasDelta && delta.TryGetProperty("annotations", out annotations);
            if (!hasAnnotations) hasAnnotations = choice.TryGetProperty("annotations", out annotations);
            if (!hasAnnotations) hasAnnotations = root.TryGetProperty("annotations", out annotations);
            string? sources = hasAnnotations ? Sources(annotations) : null;
            // DeepSeek omits annotations when the answer cites nothing; the search results are then only
            // in server_tool_calls on the same final chunk.
            if (sources is null)
            {
                JsonElement toolCalls = default;
                bool hasToolCalls = hasDelta && delta.TryGetProperty("server_tool_calls", out toolCalls);
                if (!hasToolCalls) hasToolCalls = choice.TryGetProperty("server_tool_calls", out toolCalls);
                if (hasToolCalls) sources = ToolSources(toolCalls);
            }
            if (sources is not null) result.Add(new(sources));
            return result;
        }
        catch (JsonException) { throw new AiAnswerException("The provider returned an invalid stream."); }
    }
    /// <summary>
    /// One OpenAI Responses API stream event. Answer text, a short status while web_search_call runs, and
    /// url_citation annotations collected into <paramref name="sources"/> (shown once, after the answer).
    /// Reasoning and tool details never reach the UI; provider error text is never surfaced.
    /// </summary>
    public static IReadOnlyList<AiChunk> ParseOpenAIResponses(string data, List<(string? Url, string? Title)> sources)
    {
        try
        {
            using var json = JsonDocument.Parse(data); var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
            string type = root.TryGetProperty("type", out var typeValue) && typeValue.ValueKind == JsonValueKind.String
                ? typeValue.GetString() ?? "" : "";
            switch (type)
            {
                case "response.output_text.delta":
                    return root.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.String
                        ? [new(delta.GetString() ?? "")] : [];
                case "response.web_search_call.in_progress":
                case "response.web_search_call.searching":
                    return [new("", AiRules.WebSearchStatus)];
                case "response.web_search_call.completed":
                    return [new("", "")];
                case "response.output_text.annotation.added":
                    if (root.TryGetProperty("annotation", out var annotation)) AddCitation(annotation, sources);
                    return [];
                case "response.completed":
                    // Fallback: some streams carry citations only on the final response object.
                    if (sources.Count == 0 && root.TryGetProperty("response", out var done)) CollectCitations(done, sources);
                    return [];
                case "response.incomplete":
                {
                    string reason = root.TryGetProperty("response", out var response) &&
                        response.ValueKind == JsonValueKind.Object &&
                        response.TryGetProperty("incomplete_details", out var details) && details.ValueKind == JsonValueKind.Object &&
                        details.TryGetProperty("reason", out var reasonValue) && reasonValue.ValueKind == JsonValueKind.String
                            ? reasonValue.GetString() ?? "" : "";
                    if (sources.Count == 0 && root.TryGetProperty("response", out var partial)) CollectCitations(partial, sources);
                    return reason switch
                    {
                        "max_output_tokens" => [new("\n\nThe answer reached its length limit.")],
                        "content_filter" => [new("\n\nThe provider declined to answer this question.")],
                        _ => []
                    };
                }
                case "response.failed":
                    throw StatusError(root.TryGetProperty("response", out var failed) && failed.ValueKind == JsonValueKind.Object &&
                        failed.TryGetProperty("error", out var failure) && failure.ValueKind == JsonValueKind.Object &&
                        failure.TryGetProperty("code", out var failCode) && failCode.ValueKind == JsonValueKind.String &&
                        failCode.GetString() == "rate_limit_exceeded" ? 429 : 500);
                case "error":
                    throw StatusError(root.TryGetProperty("code", out var code) && code.ValueKind == JsonValueKind.String &&
                        code.GetString() is "rate_limit_exceeded" or "insufficient_quota" ? 429 : 400);
                default:
                    return [];
            }
        }
        catch (JsonException) { throw new AiAnswerException("The provider returned an invalid stream."); }
    }
    private static void AddCitation(JsonElement annotation, List<(string? Url, string? Title)> sources)
    {
        if (annotation.ValueKind != JsonValueKind.Object ||
            !annotation.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String ||
            type.GetString() != "url_citation" ||
            !annotation.TryGetProperty("url", out var url) || url.ValueKind != JsonValueKind.String) return;
        string? title = annotation.TryGetProperty("title", out var titleValue) && titleValue.ValueKind == JsonValueKind.String
            ? titleValue.GetString() : null;
        sources.Add((url.GetString(), title));
    }
    private static void CollectCitations(JsonElement response, List<(string? Url, string? Title)> sources)
    {
        if (response.ValueKind != JsonValueKind.Object ||
            !response.TryGetProperty("output", out var output) || output.ValueKind != JsonValueKind.Array) return;
        foreach (var item in output.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("content", out var content) || content.ValueKind != JsonValueKind.Array) continue;
            foreach (var part in content.EnumerateArray())
                if (part.ValueKind == JsonValueKind.Object &&
                    part.TryGetProperty("annotations", out var annotations) && annotations.ValueKind == JsonValueKind.Array)
                    foreach (var annotation in annotations.EnumerateArray()) AddCitation(annotation, sources);
        }
    }
    private static string? ServerToolEvent(JsonElement container)
    {
        if (container.ValueKind != JsonValueKind.Object ||
            !container.TryGetProperty("server_tool_event", out var toolEvent) || toolEvent.ValueKind != JsonValueKind.Object ||
            !toolEvent.TryGetProperty("type", out var type) || type.ValueKind != JsonValueKind.String) return null;
        return type.GetString();
    }
    /// <summary>Diagnostic shape of one SSE chunk: key names, event type/location, finish reason and the
    /// annotation count. Never content, reasoning, URLs, titles, questions or credentials.</summary>
    private static string Shape(JsonElement root)
    {
        try
        {
            var parts = new List<string> { "top=[" + ShapeKeys(root) + "]" };
            JsonElement choice = default; bool hasChoice = false;
            if (root.ValueKind == JsonValueKind.Object && root.TryGetProperty("choices", out var choices) &&
                choices.ValueKind == JsonValueKind.Array && choices.GetArrayLength() > 0)
            {
                choice = choices[0]; hasChoice = choice.ValueKind == JsonValueKind.Object;
                parts.Add("choice=[" + ShapeKeys(choice) + "]");
            }
            JsonElement delta = default;
            bool hasDelta = hasChoice && choice.TryGetProperty("delta", out delta) && delta.ValueKind == JsonValueKind.Object;
            if (hasDelta) parts.Add("delta=[" + ShapeKeys(delta) + "]");
            if (ServerToolEvent(root) is { } rootEvent) parts.Add($"event={rootEvent}@root");
            else if (hasChoice && ServerToolEvent(choice) is { } choiceEvent) parts.Add($"event={choiceEvent}@choice");
            else if (hasDelta && ServerToolEvent(delta) is { } deltaEvent) parts.Add($"event={deltaEvent}@delta");
            if (hasChoice && choice.TryGetProperty("finish_reason", out var finish) && finish.ValueKind == JsonValueKind.String)
                parts.Add("finish=" + finish.GetString());
            int? annotations = hasDelta ? AnnotationCount(delta) : null;
            if (annotations is null && hasChoice) annotations = AnnotationCount(choice);
            annotations ??= AnnotationCount(root);
            if (annotations is not null) parts.Add("annotations=" + annotations.Value);
            return string.Join(" ", parts);
        }
        catch (Exception) { return "shape=unavailable"; }
    }
    private static string ShapeKeys(JsonElement element)
    {
        if (element.ValueKind != JsonValueKind.Object) return element.ValueKind.ToString().ToLowerInvariant();
        var names = new List<string>();
        foreach (var property in element.EnumerateObject())
        {
            if (names.Count >= 32) { names.Add("..."); break; }
            string name = property.Name.Length > 48 ? property.Name[..48] : property.Name;
            names.Add(new string(name.Select(c => char.IsControl(c) ? '?' : c).ToArray()));
        }
        return string.Join(",", names);
    }
    private static int? AnnotationCount(JsonElement container) =>
        container.ValueKind == JsonValueKind.Object && container.TryGetProperty("annotations", out var annotations) &&
        annotations.ValueKind == JsonValueKind.Array ? annotations.GetArrayLength() : null;
    /// <summary>Safe web-search citations as one Markdown block after the answer. Malformed entries are
    /// ignored; only up to five http/https links survive. Titles are cleaned, never raw provider text control.</summary>
    private static string? Sources(JsonElement annotations)
    {
        if (annotations.ValueKind != JsonValueKind.Array) return null;
        var links = new List<JsonElement>();
        foreach (var item in annotations.EnumerateArray())
            if (item.ValueKind == JsonValueKind.Object && item.TryGetProperty("url_citation", out var citation)) links.Add(citation);
        return SourceBlock(links);
    }
    /// <summary>Fallback when no citations came: the search results (calls[].sources[]) and opened pages
    /// (calls[].page) of DeepSeek's server_tool_calls steps, with the same limits as citations.</summary>
    private static string? ToolSources(JsonElement steps)
    {
        if (steps.ValueKind != JsonValueKind.Array) return null;
        var links = new List<JsonElement>();
        foreach (var step in steps.EnumerateArray())
        {
            if (step.ValueKind != JsonValueKind.Object || !step.TryGetProperty("calls", out var calls) || calls.ValueKind != JsonValueKind.Array) continue;
            foreach (var call in calls.EnumerateArray())
            {
                if (call.ValueKind != JsonValueKind.Object) continue;
                if (call.TryGetProperty("sources", out var found) && found.ValueKind == JsonValueKind.Array)
                    foreach (var source in found.EnumerateArray()) links.Add(source);
                if (call.TryGetProperty("page", out var page)) links.Add(page);
            }
        }
        return SourceBlock(links);
    }
    private static string? SourceBlock(IEnumerable<JsonElement> links) => SourceBlock(links.Select(link =>
    {
        if (link.ValueKind != JsonValueKind.Object ||
            !link.TryGetProperty("url", out var urlValue) || urlValue.ValueKind != JsonValueKind.String) return (null, null);
        string? title = link.TryGetProperty("title", out var titleValue) && titleValue.ValueKind == JsonValueKind.String
            ? titleValue.GetString() : null;
        return ((string?)urlValue.GetString(), title);
    }));
    /// <summary>The same Sources block from plain (url, title) pairs (Anthropic citations, OpenAI annotations).</summary>
    internal static string? SourceBlock(IEnumerable<(string? Url, string? Title)> links)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal); var lines = new List<string>();
        foreach (var (url, title) in links)
        {
            if (lines.Count >= 5) break;
            if (string.IsNullOrEmpty(url) || !AiMarkdown.SafeLink(url) || !seen.Add(url)) continue;
            // ")" and spaces would end the Markdown link early, so they are escaped as in any URL.
            lines.Add("- [" + SourceTitle(title, url) + "](" + url.Replace(" ", "%20").Replace("(", "%28").Replace(")", "%29") + ")");
        }
        return lines.Count == 0 ? null : "\n\n**Sources**\n" + string.Join("\n", lines);
    }
    private static string SourceTitle(string? title, string url)
    {
        var clean = new StringBuilder();
        foreach (char c in (title ?? "").Trim())
            if (!char.IsControl(c) && c is not '[' and not ']') clean.Append(c);
        string text = clean.ToString().Trim();
        if (text.Length > 80) text = text[..80].TrimEnd();
        if (text.Length == 0 || string.Equals(text, url, StringComparison.Ordinal))
            text = Uri.TryCreate(url, UriKind.Absolute, out var uri) ? uri.Host : url;
        return text;
    }
    internal static AiAnswerException ProviderError(JsonElement error, int fallback = 400)
    {
        // Never surface message/metadata/raw: these may echo prompts, credentials or URLs.
        int status = error.ValueKind == JsonValueKind.Object && error.TryGetProperty("code", out var code) &&
            code.ValueKind == JsonValueKind.Number && code.TryGetInt32(out int value) ? value : fallback;
        return StatusError(status);
    }
    internal static AiAnswerException StatusError(int status) => new(status switch
    {
        401 or 403 => "The provider did not accept your API key. Save a valid key in AI settings.",
        402 => "Your provider credits are exhausted. Check your provider account and billing.",
        408 => "The provider timed out. Try again.",
        429 => "The provider is busy or your quota is reached. Wait a moment and try again.",
        >= 500 => "The provider is unavailable. Try again later.",
        _ => "The provider rejected the request. Check your model and AI settings."
    });
}

public sealed class PaletteAiProvider(AiOptions options, IAiCredentialStore credentials, HttpClient? http = null, string? apiKeyOverride = null, Func<string>? machineContext = null, bool webSearch = false, Func<DateTimeOffset>? clock = null, IReadOnlyList<AiAttachment>? attachments = null, AiAgentInstructionSnapshot? agentInstructions = null) : IAiAnswerProvider
{
    public AiOptions Options => options;
    public PaletteAiProvider WithAttachments(IReadOnlyList<AiAttachment> items) => new(options, credentials, http, apiKeyOverride, machineContext, webSearch, clock, items, agentInstructions);
    /// <summary>Agent instructions apply only to ordinary answers and chats, never to safe actions, text actions or file finding.</summary>
    private string Agent => webSearch ? agentInstructions?.Value ?? "" : "";
    private static readonly HttpClient SharedHttp = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
    // A web search can legitimately outlast the normal answer budget.
    private static readonly HttpClient SharedHttpSearch = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(120) };
    private const int AnswerSeconds = 60, SearchSeconds = 120;
    internal static TimeSpan RequestTimeout(bool webSearch) => TimeSpan.FromSeconds(webSearch ? SearchSeconds : AnswerSeconds);
    /// <summary>True only for an ordinary answer with the setting on and a provider that can search; never for safe or text actions.</summary>
    public bool UsesWebSearch => AiRequestBuilder.UsesWebSearch(options, webSearch);
    // One stable id per app run. Never derived from the key or any user data.
    private static readonly string OpenCodeSession = Guid.NewGuid().ToString("D");
    public IAsyncEnumerable<AiChunk> StreamAsync(string question, CancellationToken token) => StreamAsync(question, [], token);
    public async IAsyncEnumerable<AiChunk> StreamAsync(string question, IReadOnlyList<AiTurn> history, [EnumeratorCancellation] CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(RequestTimeout(UsesWebSearch)); token = timeout.Token;
        if (AiRules.Validate(options) is { } error) throw new AiAnswerException(error);
        var content = await AiAttachments.PrepareAsync(attachments ?? [], options, token).ConfigureAwait(false);
        if (options.SharePcInfo && machineContext is not null)
            question += await Task.Run(machineContext, token).ConfigureAwait(false);
        string key;
        if (apiKeyOverride is not null) key = apiKeyOverride;
        else
        {
            try { key = credentials.Read(options.Provider) ?? ""; }
            catch (Exception) { throw new AiAnswerException("Your saved key could not be read. Save it again in AI settings."); }
        }
        if (key.Length == 0 && !AiRules.AllowsEmptyKey(options)) throw new AiAnswerException("Save an API key in AI settings first.");
        // Optional diagnostics: one env lookup per request, nothing else when unset.
        string? diagnostics = AiStreamDiagnostics.TryOpen();
        if (diagnostics is not null) AiStreamDiagnostics.WriteRequest(diagnostics, options.Provider, UsesWebSearch);
        // Catch transport failures at MoveNext, so no SDK exception (which might contain headers)
        // can escape to a caller, logger or crash reporter. Never retain an inner exception.
        var source = options.Provider == AiProviderKind.Anthropic ? AnthropicStream(question, history, key, content, token)
            : AiRequestBuilder.UsesResponsesApi(options, UsesWebSearch) || content.Any(c => c.Kind == AiAttachmentKind.Pdf) ? ResponsesStream(question, history, key, content, token)
            : OpenAIStream(question, history, key, content, token, diagnostics);
        await using var iterator = source.GetAsyncEnumerator(token);
        while (true)
        {
            bool next;
            try { next = await iterator.MoveNextAsync().ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch (AiAnswerException) { throw; }
            catch (Exception ex) { throw SafeError(ex); }
            if (!next) break;
            yield return iterator.Current;
        }
    }
    private async IAsyncEnumerable<AiChunk> AnthropicStream(string question, IReadOnlyList<AiTurn> history, string key, IReadOnlyList<AiAttachmentContent> content, [EnumeratorCancellation] CancellationToken token)
    {
        using var sdkHttp = new HttpClient(new ForwardHttp(http ?? SharedHttp, content)) { Timeout = Timeout.InfiniteTimeSpan };
        bool search = UsesWebSearch;
        using var client = new AnthropicClient { ApiKey = key, MaxRetries = 0, BaseUrl = "https://api.anthropic.com", HttpClient = sdkHttp, Timeout = RequestTimeout(search), OpenTelemetry = false };
        DateTimeOffset? today = search ? clock?.Invoke() : null;
        // Cited pages first (in answer order), then the search results as a fallback when nothing was cited.
        var cited = new List<(string? Url, string? Title)>();
        var results = new List<(string? Url, string? Title)>();
        await foreach (var item in client.Messages.CreateStreaming(AiRequestBuilder.Anthropic(options, question, history, search, today, Agent), cancellationToken: token))
        {
            if (item.TryPickContentBlockStart(out var start))
            {
                // A server_tool_use block starts a search; its result block ends it. Neither carries answer text.
                if (start.ContentBlock.TryPickServerToolUse(out _)) yield return new("", AiRules.WebSearchStatus);
                else if (start.ContentBlock.TryPickWebSearchToolResult(out var result))
                {
                    if (result.Content.TryPickWebSearchResultBlocks(out var found))
                        foreach (var page in found) results.Add((page.Url, page.Title));
                    yield return new("", "");
                }
            }
            if (item.TryPickContentBlockDelta(out var delta))
            {
                if (delta.Delta.TryPickText(out var text)) yield return new(text.Text);
                else if (delta.Delta.TryPickCitations(out var citation) &&
                    citation.Citation.TryPickCitationsWebSearchResultLocation(out var location))
                    cited.Add((location.Url, location.Title));
            }
            if (item.TryPickDelta(out var messageDelta))
            {
                string stop = messageDelta.Delta.StopReason?.ToString() ?? "";
                if (AiRules.StopNote(stop) is { } note) yield return new(note);
            }
        }
        if (search && AiRequestBuilder.SourceBlock(cited.Count > 0 ? cited : results) is { } sources) yield return new(sources);
    }
    private async IAsyncEnumerable<AiChunk> ResponsesStream(string question, IReadOnlyList<AiTurn> history, string key, IReadOnlyList<AiAttachmentContent> content,
        [EnumeratorCancellation] CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, AiRules.BaseUrl(options).TrimEnd('/') + "/responses");
        var payload = JsonNode.Parse(AiRequestBuilder.OpenAIResponses(options, question, history, clock?.Invoke(), Agent))!.AsObject();
        if (!UsesWebSearch) payload.Remove("tools");
        request.Content = new StringContent(AiAttachments.AddToPayload(payload.ToJsonString(), content, false, true), Encoding.UTF8, "application/json");
        if (key.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        using var response = await (http ?? SharedHttpSearch).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || string.Equals(response.Content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            throw await ReadErrorAsync(response, token).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        var sources = new List<(string? Url, string? Title)>();
        await foreach (string data in AiSseParser.ReadAsync(stream, token).ConfigureAwait(false))
        {
            if (data.Trim() == "[DONE]") break;
            foreach (var chunk in AiRequestBuilder.ParseOpenAIResponses(data, sources)) yield return chunk;
        }
        if (AiRequestBuilder.SourceBlock(sources) is { } block) yield return new(block);
    }
    private async IAsyncEnumerable<AiChunk> OpenAIStream(string question, IReadOnlyList<AiTurn> history, string key, IReadOnlyList<AiAttachmentContent> content,
        [EnumeratorCancellation] CancellationToken token, string? diagnostics)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, AiRules.BaseUrl(options).TrimEnd('/') + "/chat/completions");
        DateTimeOffset? today = UsesWebSearch ? clock?.Invoke() : null;
        request.Content = new StringContent(AiAttachments.AddToPayload(AiRequestBuilder.OpenAI(options, question, history, UsesWebSearch, today, Agent), content, false, false), Encoding.UTF8, "application/json");
        if (key.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (AiKeyRules.UsesOpenCodeSession(AiRules.BaseUrl(options))) request.Headers.TryAddWithoutValidation(AiKeyRules.OpenCodeSessionHeader, OpenCodeSession);
        using var response = await (http ?? (UsesWebSearch ? SharedHttpSearch : SharedHttp)).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || string.Equals(response.Content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            throw await ReadErrorAsync(response, token).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await foreach (string data in AiSseParser.ReadAsync(stream, token).ConfigureAwait(false))
        {
            if (data.Trim() == "[DONE]") yield break;
            Action<string>? shape = diagnostics is null ? null : text => AiStreamDiagnostics.WriteChunk(diagnostics, text);
            foreach (var chunk in AiRequestBuilder.ParseOpenAI(data, shape)) yield return chunk;
        }
    }
    private static async Task<AiAnswerException> ReadErrorAsync(HttpResponseMessage response, CancellationToken token)
    {
        int status = response.IsSuccessStatusCode ? 400 : (int)response.StatusCode;
        // Bound even chunked error responses; never retain or log the provider's body.
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        using var reader = new StreamReader(stream, Encoding.UTF8, true, 2048, leaveOpen: true);
        char[] buffer = new char[8193]; int count = 0;
        while (count < buffer.Length)
        {
            int read = await reader.ReadAsync(buffer.AsMemory(count), token).ConfigureAwait(false);
            if (read == 0) break;
            count += read;
        }
        if (count < buffer.Length)
        {
            try
            {
                using var json = JsonDocument.Parse(new string(buffer, 0, count));
                if (json.RootElement.ValueKind == JsonValueKind.Object && json.RootElement.TryGetProperty("error", out var error))
                    return AiRequestBuilder.ProviderError(error, status);
            }
            catch (JsonException) { }
        }
        return AiRequestBuilder.StatusError(status);
    }
    private static AiAnswerException SafeError(Exception error)
    {
        if (error is Anthropic.Exceptions.AnthropicApiException api) return AiRequestBuilder.StatusError((int)api.StatusCode);
        return new(error is HttpRequestException ? "Could not reach the provider. Check your connection and base URL." : "The provider could not answer. Check the model and AI settings.");
    }
    // Disposing a per-request SDK client must not dispose the shared transport or a test's fake.
    private sealed class ForwardHttp(HttpClient client, IReadOnlyList<AiAttachmentContent> content) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            // The SDK-facing HttpClient has already marked this message as sent. A second
            // HttpClient cannot send that same instance; preserve its headers/body in a new message.
            using var forwarded = new HttpRequestMessage(request.Method, request.RequestUri) { Version = request.Version, VersionPolicy = request.VersionPolicy };
            foreach (var header in request.Headers) forwarded.Headers.TryAddWithoutValidation(header.Key, header.Value);
            if (request.Content is not null)
            {
                string json = await request.Content.ReadAsStringAsync(token).ConfigureAwait(false);
                forwarded.Content = new StringContent(AiAttachments.AddToPayload(json, content, true, false), Encoding.UTF8, "application/json");
                foreach (var header in request.Content.Headers)
                    if (!header.Key.Equals("Content-Length", StringComparison.OrdinalIgnoreCase) && !header.Key.Equals("Content-Type", StringComparison.OrdinalIgnoreCase))
                        forwarded.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            return await client.SendAsync(forwarded, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        }
    }
}
