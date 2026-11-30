using System.Net;
using System.Net.Http.Headers;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.Json;
using Anthropic;
using Anthropic.Models.Messages;

namespace FlowDesk.Core.Palette;

public static class AiRequestBuilder
{
    // Credentials never enter request parameters/bodies, settings, error strings or their ToString().
    public static IReadOnlyList<AiTurn> History(string question, IReadOnlyList<AiTurn>? history)
    {
        var kept = new List<AiTurn>();
        int length = question.Length;
        foreach (var turn in (history ?? []).Reverse().Take(10))
        {
            if (turn.Status.Length > 0 || turn.Answer.Length == 0) continue;
            if ((long)length + turn.Question.Length + turn.Answer.Length > 12000) break;
            kept.Add(turn); length += turn.Question.Length + turn.Answer.Length;
        }
        kept.Reverse(); return kept;
    }
    public static MessageCreateParams Anthropic(AiOptions options, string question, IReadOnlyList<AiTurn>? history = null) => new()
    {
        Model = options.Model, MaxTokens = 2048, System = AiRules.SystemPrompt,
        OutputConfig = new OutputConfig { Effort = Effort.Low },
        Messages = History(question, history).SelectMany(t => new MessageParam[]
        { new UserMessageParam { Content = t.Question }, new AssistantMessageParam { Content = t.Answer } })
            .Append(new UserMessageParam { Content = question }).ToArray()
    };
    public static string OpenAI(AiOptions options, string question, IReadOnlyList<AiTurn>? history = null) => JsonSerializer.Serialize(new
    {
        model = options.Model, stream = true, max_tokens = 2048,
        messages = new[] { new { role = "system", content = AiRules.SystemPrompt } }
            .Concat(History(question, history).SelectMany(t => new[] { new { role = "user", content = t.Question }, new { role = "assistant", content = t.Answer } }))
            .Append(new { role = "user", content = question })
    });
    public static IReadOnlyList<AiChunk> ParseOpenAI(string data)
    {
        try
        {
            using var json = JsonDocument.Parse(data); var root = json.RootElement;
            if (root.ValueKind != JsonValueKind.Object) throw new JsonException();
            if (root.TryGetProperty("error", out var error) && error.ValueKind != JsonValueKind.Null) throw ProviderError(error);
            if (!root.TryGetProperty("choices", out var choices)) return [];
            if (choices.ValueKind != JsonValueKind.Array) throw new JsonException();
            if (choices.GetArrayLength() == 0) return [];
            var choice = choices[0]; var result = new List<AiChunk>();
            if (choice.ValueKind != JsonValueKind.Object) throw new JsonException();
            if (choice.TryGetProperty("error", out var choiceError) && choiceError.ValueKind != JsonValueKind.Null) throw ProviderError(choiceError);
            // reasoning_content (DeepSeek) and reasoning/reasoning_details (OpenRouter) are
            // deliberately ignored. Only the public answer's delta.content can reach the UI.
            if (choice.TryGetProperty("delta", out var delta) && delta.ValueKind == JsonValueKind.Object && delta.TryGetProperty("content", out var content) && content.ValueKind == JsonValueKind.String)
                result.Add(new(content.GetString() ?? ""));
            if (choice.TryGetProperty("finish_reason", out var reason) && reason.ValueKind == JsonValueKind.String)
            {
                if (reason.GetString() == "error") throw StatusError(400);
                if (reason.GetString() == "length") result.Add(new("\n\nThe answer reached its length limit."));
                if (reason.GetString() == "content_filter") result.Add(new("\n\nThe provider declined to answer this question."));
            }
            return result;
        }
        catch (JsonException) { throw new AiAnswerException("The provider returned an invalid stream."); }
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

public sealed class PaletteAiProvider(AiOptions options, IAiCredentialStore credentials, HttpClient? http = null, string? apiKeyOverride = null, Func<string>? machineContext = null) : IAiAnswerProvider
{
    private static readonly HttpClient SharedHttp = new(new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
    // One stable id per app run. Never derived from the key or any user data.
    private static readonly string OpenCodeSession = Guid.NewGuid().ToString("D");
    public IAsyncEnumerable<AiChunk> StreamAsync(string question, CancellationToken token) => StreamAsync(question, [], token);
    public async IAsyncEnumerable<AiChunk> StreamAsync(string question, IReadOnlyList<AiTurn> history, [EnumeratorCancellation] CancellationToken token)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(60)); token = timeout.Token;
        if (AiRules.Validate(options) is { } error) throw new AiAnswerException(error);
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
        // Catch transport failures at MoveNext, so no SDK exception (which might contain headers)
        // can escape to a caller, logger or crash reporter. Never retain an inner exception.
        var source = options.Provider == AiProviderKind.Anthropic ? AnthropicStream(question, history, key, token) : OpenAIStream(question, history, key, token);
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
    private async IAsyncEnumerable<AiChunk> AnthropicStream(string question, IReadOnlyList<AiTurn> history, string key, [EnumeratorCancellation] CancellationToken token)
    {
        using var sdkHttp = new HttpClient(new ForwardHttp(http ?? SharedHttp)) { Timeout = Timeout.InfiniteTimeSpan };
        using var client = new AnthropicClient { ApiKey = key, MaxRetries = 0, BaseUrl = "https://api.anthropic.com", HttpClient = sdkHttp, Timeout = TimeSpan.FromSeconds(60), OpenTelemetry = false };
        await foreach (var item in client.Messages.CreateStreaming(AiRequestBuilder.Anthropic(options, question, history), cancellationToken: token))
        {
            if (item.TryPickContentBlockDelta(out var delta) && delta.Delta.TryPickText(out var text)) yield return new(text.Text);
            if (item.TryPickDelta(out var messageDelta))
            {
                string stop = messageDelta.Delta.StopReason?.ToString() ?? "";
                if (AiRules.StopNote(stop) is { } note) yield return new(note);
            }
        }
    }
    private async IAsyncEnumerable<AiChunk> OpenAIStream(string question, IReadOnlyList<AiTurn> history, string key, [EnumeratorCancellation] CancellationToken token)
    {
        using var request = new HttpRequestMessage(HttpMethod.Post, AiRules.BaseUrl(options).TrimEnd('/') + "/chat/completions");
        request.Content = new StringContent(AiRequestBuilder.OpenAI(options, question, history), Encoding.UTF8, "application/json");
        if (key.Length > 0) request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", key);
        if (AiKeyRules.UsesOpenCodeSession(AiRules.BaseUrl(options))) request.Headers.TryAddWithoutValidation(AiKeyRules.OpenCodeSessionHeader, OpenCodeSession);
        using var response = await (http ?? SharedHttp).SendAsync(request, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        if (!response.IsSuccessStatusCode || string.Equals(response.Content.Headers.ContentType?.MediaType, "application/json", StringComparison.OrdinalIgnoreCase))
            throw await ReadErrorAsync(response, token).ConfigureAwait(false);
        await using var stream = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
        await foreach (string data in AiSseParser.ReadAsync(stream, token).ConfigureAwait(false))
        {
            if (data.Trim() == "[DONE]") yield break;
            foreach (var chunk in AiRequestBuilder.ParseOpenAI(data)) yield return chunk;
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
    private sealed class ForwardHttp(HttpClient client) : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            // The SDK-facing HttpClient has already marked this message as sent. A second
            // HttpClient cannot send that same instance; preserve its headers/body in a new message.
            using var forwarded = new HttpRequestMessage(request.Method, request.RequestUri) { Version = request.Version, VersionPolicy = request.VersionPolicy };
            foreach (var header in request.Headers) forwarded.Headers.TryAddWithoutValidation(header.Key, header.Value);
            if (request.Content is not null)
            {
                forwarded.Content = new ByteArrayContent(await request.Content.ReadAsByteArrayAsync(token).ConfigureAwait(false));
                foreach (var header in request.Content.Headers) forwarded.Content.Headers.TryAddWithoutValidation(header.Key, header.Value);
            }
            return await client.SendAsync(forwarded, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false);
        }
    }
}
