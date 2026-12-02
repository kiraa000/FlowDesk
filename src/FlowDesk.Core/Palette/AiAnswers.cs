using System.Runtime.CompilerServices;

namespace FlowDesk.Core.Palette;

public enum AiProviderKind { Anthropic, OpenAICompatible, OpenRouter, DeepSeek, OpenCodeGo }
public sealed record AiOptions
{
    // Bind the legacy Model only after Provider has been read, regardless of JSON property order.
    [System.Text.Json.Serialization.JsonConstructor]
    public AiOptions(AiProviderKind provider = AiProviderKind.Anthropic, string? baseUrl = "https://api.openai.com/v1",
        string? model = null, bool showFallback = true, string? anthropicModel = null,
        string? openAICompatibleModel = null, string? openRouterModel = null, string? deepSeekModel = null,
        string? openCodeGoModel = null, bool sharePcInfo = true, bool searchWeb = true, bool saveConversations = true)
    {
        Provider = provider; BaseUrl = baseUrl ?? "https://api.openai.com/v1"; ShowFallback = showFallback;
        SharePcInfo = sharePcInfo; SearchWeb = searchWeb;
        SaveConversations = saveConversations;
        if (model is not null) Model = model;
        if (anthropicModel is not null) AnthropicModel = anthropicModel;
        if (openAICompatibleModel is not null) OpenAICompatibleModel = openAICompatibleModel;
        if (openRouterModel is not null) OpenRouterModel = openRouterModel;
        if (deepSeekModel is not null) DeepSeekModel = deepSeekModel;
        if (openCodeGoModel is not null) OpenCodeGoModel = openCodeGoModel;
    }
    public AiProviderKind Provider { get; init; }
    public string BaseUrl { get; init; } = "https://api.openai.com/v1";
    public string AnthropicModel { get; init; } = "claude-opus-5-5";
    public string OpenAICompatibleModel { get; init; } = "gpt-4.1-mini";
    public string OpenRouterModel { get; init; } = "openai/gpt-4.1-mini";
    public string DeepSeekModel { get; init; } = "deepseek-flash";
    /// <summary>OpenCode Go's inference gateway uses the OpenAI chat-completions shape.</summary>
    public string OpenCodeGoModel { get; init; } = "deepseek-v4.1-flash";
    public string Model
    {
        get => Provider switch
        {
            AiProviderKind.OpenAICompatible => OpenAICompatibleModel,
            AiProviderKind.OpenRouter => OpenRouterModel,
            AiProviderKind.DeepSeek => DeepSeekModel,
            AiProviderKind.OpenCodeGo => OpenCodeGoModel,
            _ => AnthropicModel
        };
        init
        {
            switch (Provider)
            {
                case AiProviderKind.OpenAICompatible: OpenAICompatibleModel = value; break;
                case AiProviderKind.OpenRouter: OpenRouterModel = value; break;
                case AiProviderKind.DeepSeek: DeepSeekModel = value; break;
                case AiProviderKind.OpenCodeGo: OpenCodeGoModel = value; break;
                default: AnthropicModel = value; break;
            }
        }
    }
    public bool ShowFallback { get; init; } = true;
    public bool SharePcInfo { get; init; } = true;
    /// <summary>Let the provider search the web for an ordinary answer (see AiRules.SearchesWeb for which providers can).</summary>
    public bool SearchWeb { get; init; } = true;
    public bool SaveConversations { get; init; } = true;
}
public interface IAiCredentialStore
{
    string? Read(AiProviderKind provider);
    void Save(AiProviderKind provider, string key);
    void Remove(AiProviderKind provider);
}
public sealed record AiAvailability(AiOptions Options, bool HasKey)
{
    public bool Configured => AiRules.Validate(Options) is null && (HasKey || AiRules.AllowsEmptyKey(Options));
}
public static class AiRules
{
    public const string SystemPrompt = "Give concise, helpful answers for a desktop launcher. Prefer plain text; use simple Markdown only when useful.";
    /// <summary>Shown while a provider web search is running and no answer text has arrived.</summary>
    public const string WebSearchStatus = "Searching the web…";
    public const string AnsweringStatus = "Answering…";
    public static bool AllowsEmptyKey(AiOptions options) => options.Provider == AiProviderKind.OpenAICompatible &&
        Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) && uri.IsLoopback && uri.Scheme is "http" or "https";
    public static string? Validate(AiOptions options)
    {
        if (!Enum.IsDefined(options.Provider)) return "Choose an AI provider.";
        if (string.IsNullOrWhiteSpace(options.Model) || options.Model.Length > 200 || options.Model.Any(char.IsControl)) return "Enter a model name.";
        if (options.Provider == AiProviderKind.OpenAICompatible &&
            (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https") ||
             (uri.Scheme == "http" && !uri.IsLoopback) || uri.UserInfo.Length > 0 || uri.Query.Length > 0 || uri.Fragment.Length > 0))
            return "Use an HTTPS base URL, or HTTP for localhost. Do not put a key in the URL.";
        return null;
    }
    public static string BaseUrl(AiOptions options) => options.Provider switch
    {
        AiProviderKind.Anthropic => "https://api.anthropic.com",
        AiProviderKind.OpenRouter => "https://openrouter.ai/api/v1",
        AiProviderKind.DeepSeek => "https://api.deepseek.com",
        AiProviderKind.OpenCodeGo => "https://opencode.ai/inference/go/openai/v1",
        _ => options.BaseUrl
    };
    public static string ChatUrl(AiProviderKind provider) => provider switch
    {
        AiProviderKind.Anthropic => "https://claude.ai/new",
        AiProviderKind.OpenRouter => "https://openrouter.ai/chat",
        AiProviderKind.DeepSeek => "https://chat.deepseek.com/",
        AiProviderKind.OpenCodeGo => "https://opencode.ai/",
        _ => "https://chatgpt.com/"
    };
    public static string? StopNote(string reason)
    {
        string normalized = reason.Replace("_", "").Replace("-", "").ToLowerInvariant();
        if (normalized.Contains("maxtokens")) return "\n\nThe answer reached its length limit.";
        if (normalized.Contains("refusal")) return "\n\nThe provider declined to answer this question.";
        if (normalized.Contains("pauseturn")) return "\n\nThe web search took too many steps. Ask again to continue.";
        return null;
    }
    /// <summary>Providers whose settings show the Search the web switch.</summary>
    public static bool OffersWebSearch(AiProviderKind provider) => provider is AiProviderKind.DeepSeek or
        AiProviderKind.Anthropic or AiProviderKind.OpenAICompatible;
    /// <summary>
    /// True when this provider, endpoint and model can run a web search: DeepSeek (its server tools), Anthropic
    /// (web search server tool) and OpenAI's own API (Responses API web_search tool). Other OpenAI-compatible
    /// servers never get a search request. OpenCode Go is left out: its chat, Responses and Messages endpoints all
    /// accept the search tools for DeepSeek models but drop them, so the model answers without searching
    /// (live-checked 2026-12-01).
    /// </summary>
    public static bool SearchesWeb(AiOptions options) => options.Provider switch
    {
        AiProviderKind.DeepSeek or AiProviderKind.Anthropic => true,
        AiProviderKind.OpenAICompatible => IsOpenAIApi(options.BaseUrl),
        _ => false
    };
    public static bool IsOpenAIApi(string? baseUrl) =>
        Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) && uri.Scheme == Uri.UriSchemeHttps &&
        uri.Host.Equals("api.openai.com", StringComparison.OrdinalIgnoreCase);
    /// <summary>Models that take the dynamic-filtering web search tool; older Claude models take the basic one.</summary>
    public static bool AnthropicDynamicSearch(string? model)
    {
        string id = (model ?? "").Trim().ToLowerInvariant();
        string[] prefixes = ["claude-fable-", "claude-mythos-", "claude-opus-5", "claude-opus-4-8", "claude-opus-4-7",
            "claude-opus-4-6", "claude-sonnet-5", "claude-sonnet-4-6"];
        return prefixes.Any(id.StartsWith);
    }
    public static string ChatUrl(AiOptions options)
    {
        if (options.Provider != AiProviderKind.OpenAICompatible) return ChatUrl(options.Provider);
        if (!Uri.TryCreate(options.BaseUrl, UriKind.Absolute, out var uri)) return "https://chatgpt.com/";
        return uri.Host.ToLowerInvariant() switch
        {
            "openrouter.ai" or "api.openrouter.ai" => "https://openrouter.ai/chat",
            "api.deepseek.com" or "deepseek.com" => "https://chat.deepseek.com/",
            "api.openai.com" => "https://chatgpt.com/",
            _ => uri.GetLeftPart(UriPartial.Authority)
        };
    }
}
/// <summary>Decides which key an action uses. A typed key wins over the saved one; only an empty key on a local
/// endpoint is usable without either. ToString never prints the key.</summary>
public sealed class AiKeyChoice(string key, bool fromTypedKey, string? message)
{
    public string Key { get; } = key;
    public bool FromTypedKey { get; } = fromTypedKey;
    public string? Message { get; } = message;
    public bool IsUsable => Message is null;
    public override string ToString() => $"AiKeyChoice {{ FromTypedKey = {FromTypedKey}, IsUsable = {IsUsable} }}";
}
public static class AiKeyRules
{
    public const string MissingKeyMessage = "Enter an API key, then try again.";
    public const string InvalidKeyMessage = "Enter a valid API key (at most 1280 characters).";
    public const int MaxKeyLength = 1280;
    public const string OpenCodeSessionHeader = "x-opencode-session";
    public static string? TypedKey(string? typed)
    {
        string value = typed?.Trim() ?? "";
        return value.Length == 0 ? null : value;
    }
    public static string? KeyError(string key) =>
        string.IsNullOrWhiteSpace(key) || key.Length > MaxKeyLength || key.Any(char.IsControl) ? InvalidKeyMessage : null;
    public static AiKeyChoice Choose(string? typed, string? saved, AiOptions options)
    {
        if (TypedKey(typed) is { } entered)
            return KeyError(entered) is { } invalid ? new("", true, invalid) : new(entered, true, null);
        if (!string.IsNullOrWhiteSpace(saved)) return new(saved, false, null);
        return AiRules.AllowsEmptyKey(options) ? new("", false, null) : new("", false, MissingKeyMessage);
    }
    // OpenCode Go requires this header; no other host may receive it.
    public static bool UsesOpenCodeSession(string? baseUrl) => Uri.TryCreate(baseUrl, UriKind.Absolute, out var uri) &&
        (uri.Host.Equals("opencode.ai", StringComparison.OrdinalIgnoreCase) ||
         uri.Host.EndsWith(".opencode.ai", StringComparison.OrdinalIgnoreCase));
}
public sealed class AiAnswerException(string message) : Exception(message);
/// <summary>One streamed answer piece. Status is an optional live status line; null means "no change"
/// and an empty status clears an open search status. Text stays the only content that reaches the answer.</summary>
public sealed record AiChunk(string Text, string? Status = null);
public interface IAiAnswerProvider
{
    IAsyncEnumerable<AiChunk> StreamAsync(string question, CancellationToken token);
    IAsyncEnumerable<AiChunk> StreamAsync(string question, IReadOnlyList<AiTurn> history, CancellationToken token)
        => StreamAsync(question, token);
}

public sealed record AiTurn(string Question, string Answer, string Status = "", string AttachmentNote = "", string? DisplayQuestion = null)
{
    public string ShownQuestion => string.IsNullOrEmpty(DisplayQuestion) ? Question : DisplayQuestion;
    public string ContextQuestion => AttachmentNote.Length == 0 ? Question : Question + "\n" + AttachmentNote;
}

public sealed class AiCommandSource(Func<AiAvailability> available, Func<string, Task> ask) : IModeCommandSource
{
    public const double FallbackScore = -20000;
    public const double SafeActionScore = 100000;
    public string Name => "AI answers";
    public PaletteMode Mode => PaletteMode.Ai;
    public IEnumerable<CommandMatch> Query(string query) => Query(query, PaletteMode.Commands);
    public IEnumerable<CommandMatch> Query(string query, PaletteMode mode)
    {
        if (mode is not (PaletteMode.Commands or PaletteMode.Ai)) yield break;
        bool safeAction = AiSafeActions.SafeActionRequest(query) is not null;
        var configuration = available();
        if (!configuration.Configured || (mode == PaletteMode.Commands && !safeAction && !configuration.Options.ShowFallback) || string.IsNullOrWhiteSpace(query)) yield break;
        string question = query.Trim();
        yield return new(new("ai:ask", "Ask AI: " + question, configuration.Options.Model + " · Sent only on Enter", CommandKind.Ai, "\uE945",
            () => ask(question), KeepsPaletteOpen: true, RecordUsage: false, ActionHint: "Ask AI"), safeAction ? SafeActionScore : mode == PaletteMode.Ai ? 1 : FallbackScore, []);
    }
}

/// <summary>One explicit submission at a time. Cancellation is immediate for the UI; an uncooperative
/// old provider can never change a newer answer. No exception object from a transport reaches the UI.</summary>
public sealed class AiAnswerSession(TimeSpan? timeout = null)
{
    private CancellationTokenSource? request;
    private long generation;
    private readonly List<AiTurn> turns = [];
    public IReadOnlyList<AiTurn> Turns => turns;
    public event Action? Changed;
    public string Question { get; private set; } = "";
    public string DisplayQuestion { get; private set; } = "";
    public string ShownQuestion => DisplayQuestion.Length == 0 ? Question : DisplayQuestion;
    public string Answer { get; private set; } = "";
    public string Status { get; private set; } = "";
    public bool Visible { get; private set; }
    public bool Streaming { get; private set; }
    public string AttachmentNote { get; private set; } = "";
    public async Task AskAsync(IAiAnswerProvider provider, string question, TimeSpan? limit = null, string attachmentNote = "", string displayQuestion = "")
    {
        Cancel();
        if (Visible && Question.Length > 0) turns.Add(new(Question, Answer, Status, AttachmentNote, DisplayQuestion));
        var history = turns.Where(t => t.Status.Length == 0 && t.Answer.Length > 0).ToArray();
        long expected = ++generation;
        TimeSpan budget = limit ?? timeout ?? TimeSpan.FromSeconds(60);
        using var cancellation = new CancellationTokenSource(budget);
        request = cancellation; Question = question; DisplayQuestion = displayQuestion.Length == 0 ? question : displayQuestion;
        AttachmentNote = attachmentNote; Answer = ""; Status = AiRules.AnsweringStatus; Visible = true; Streaming = true; Changed?.Invoke();
        try
        {
            await foreach (var chunk in provider.StreamAsync(question, history, cancellation.Token))
            {
                if (generation != expected) return;
                cancellation.Token.ThrowIfCancellationRequested();
                if (chunk.Status is { } status)
                {
                    // A search status is only meaningful before any answer text exists.
                    if (status.Length > 0 && Answer.Length == 0) { Status = status; Changed?.Invoke(); }
                    else if (status.Length == 0 && Status == AiRules.WebSearchStatus) { Status = AiRules.AnsweringStatus; Changed?.Invoke(); }
                }
                if (chunk.Text.Length == 0) continue;
                if (Status == AiRules.WebSearchStatus) Status = AiRules.AnsweringStatus;
                Answer += chunk.Text;
                if (Answer.Length > 64000) { Answer = Answer[..64000] + "\n\nAnswer truncated."; break; }
                Changed?.Invoke();
            }
            if (generation == expected) Status = Answer.Length == 0 ? "The provider returned no answer." : "";
        }
        catch (OperationCanceledException) { if (generation == expected) Status = $"The request timed out after {Math.Max(1, (int)budget.TotalSeconds)} seconds. Try again."; }
        catch (AiAnswerException ex) { if (generation == expected) Status = ex.Message; }
        catch (Exception) { if (generation == expected) Status = "The answer could not be loaded. Check AI settings and try again."; }
        finally
        {
            cancellation.Cancel();
            if (generation == expected) { request = null; Streaming = false; Changed?.Invoke(); }
        }
    }
    public void Cancel()
    {
        if (!Streaming) return;
        ++generation; request?.Cancel(); request = null; Streaming = false; Status = "Cancelled"; Changed?.Invoke();
    }
    public AiTurn[] Snapshot() => turns.Append(new(Question, Answer, Status, AttachmentNote, DisplayQuestion)).Where(t => t.Question.Length > 0 && t.Answer.Length > 0 && t.Status.Length == 0).ToArray();
    public void Restore(IReadOnlyList<AiTurn> saved)
    {
        Close();
        var successful = saved.Where(t => t.Status.Length == 0 && t.Answer.Length > 0).ToArray();
        if (successful.Length == 0) return;
        turns.AddRange(successful.SkipLast(1));
        var last = successful[^1]; Question = last.Question; DisplayQuestion = last.DisplayQuestion ?? "";
        Answer = last.Answer; AttachmentNote = last.AttachmentNote;
        Visible = true; Changed?.Invoke();
    }
    public void Close() { Cancel(); ++generation; turns.Clear(); Question = ""; DisplayQuestion = ""; Answer = ""; AttachmentNote = ""; Status = ""; Visible = false; Changed?.Invoke(); }
}

/// <summary>Incremental SSE framing, bounded against malformed endpoints; accepts arbitrary read boundaries.</summary>
public sealed class AiSseParser
{
    private readonly System.Text.StringBuilder line = new(), data = new();
    public IReadOnlyList<string> Feed(string text)
    {
        var events = new List<string>();
        foreach (char c in text)
        {
            if (c == '\n') Process(events);
            else { line.Append(c); if (line.Length > 65536) throw new AiAnswerException("The provider returned an invalid stream."); }
        }
        return events;
    }
    public IReadOnlyList<string> Complete()
    {
        var events = new List<string>(); if (line.Length > 0) Process(events); Flush(events); return events;
    }
    private void Process(List<string> events)
    {
        string text = line.ToString().TrimEnd('\r'); line.Clear();
        if (text.Length == 0) Flush(events);
        else if (text.StartsWith("data:", StringComparison.Ordinal))
        {
            string value = text[5..]; if (value.StartsWith(' ')) value = value[1..];
            if (data.Length > 0) data.Append('\n'); data.Append(value);
            if (data.Length > 65536) throw new AiAnswerException("The provider returned an invalid stream.");
        }
    }
    private void Flush(List<string> events) { if (data.Length > 0) { events.Add(data.ToString()); data.Clear(); } }
    public static async IAsyncEnumerable<string> ReadAsync(Stream stream, [EnumeratorCancellation] CancellationToken token)
    {
        using var reader = new StreamReader(stream, System.Text.Encoding.UTF8, true, 2048, leaveOpen: true);
        var parser = new AiSseParser(); char[] buffer = new char[2048]; int count;
        while ((count = await reader.ReadAsync(buffer.AsMemory(), token).ConfigureAwait(false)) > 0)
            foreach (string item in parser.Feed(new string(buffer, 0, count))) yield return item;
        foreach (string item in parser.Complete()) yield return item;
    }
}
