using System.Net;
using System.Text;
using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

/// <summary>Web search for Anthropic and OpenAI's own API (1.4.5); OpenCode Go drops the search tools, so it never searches.</summary>
public sealed class AiWebSearchProviderTests
{
    [Theory]
    [InlineData(AiProviderKind.DeepSeek, null, null, true)]
    [InlineData(AiProviderKind.Anthropic, null, null, true)]
    [InlineData(AiProviderKind.OpenCodeGo, "deepseek-v4.1-flash", null, false)]
    [InlineData(AiProviderKind.OpenCodeGo, "DeepSeek-V4.1-Pro", null, false)]
    [InlineData(AiProviderKind.OpenCodeGo, "glm-5", null, false)]
    [InlineData(AiProviderKind.OpenAICompatible, null, "https://api.openai.com/v1", true)]
    [InlineData(AiProviderKind.OpenAICompatible, null, "https://API.OpenAI.com/v1/", true)]
    [InlineData(AiProviderKind.OpenAICompatible, null, "http://api.openai.com/v1", false)]
    [InlineData(AiProviderKind.OpenAICompatible, null, "https://api.openai.com.evil.example/v1", false)]
    [InlineData(AiProviderKind.OpenAICompatible, null, "http://localhost:1234/v1", false)]
    [InlineData(AiProviderKind.OpenRouter, null, null, false)]
    public void OnlyProvidersWithAHostedSearchSearch(AiProviderKind provider, string? openCodeModel, string? baseUrl, bool expected)
    {
        var options = new AiOptions(provider: provider, baseUrl: baseUrl ?? "https://api.openai.com/v1",
            openCodeGoModel: openCodeModel);
        Assert.Equal(expected, AiRules.SearchesWeb(options));
        Assert.Equal(expected, AiRequestBuilder.UsesWebSearch(options, ordinaryAnswer: true));
        Assert.False(AiRequestBuilder.UsesWebSearch(options, ordinaryAnswer: false));
        Assert.False(AiRequestBuilder.UsesWebSearch(options with { SearchWeb = false }, ordinaryAnswer: true));
    }

    [Fact]
    public void TheSettingIsOfferedForEveryProviderThatCanSearch()
    {
        Assert.True(AiRules.OffersWebSearch(AiProviderKind.DeepSeek));
        Assert.False(AiRules.OffersWebSearch(AiProviderKind.OpenCodeGo));
        Assert.True(AiRules.OffersWebSearch(AiProviderKind.Anthropic));
        Assert.True(AiRules.OffersWebSearch(AiProviderKind.OpenAICompatible));
        Assert.False(AiRules.OffersWebSearch(AiProviderKind.OpenRouter));
    }

    [Theory]
    [InlineData("claude-opus-5-5", true)]
    [InlineData("claude-sonnet-5-5", true)]
    [InlineData("claude-fable-5-2", true)]
    [InlineData("claude-opus-4-6", true)]
    [InlineData("claude-sonnet-4-6", true)]
    [InlineData("claude-haiku-4-5", false)]
    [InlineData("claude-opus-4-5", false)]
    [InlineData("", false)]
    public void NewerClaudeModelsGetTheDynamicSearchTool(string model, bool dynamic) =>
        Assert.Equal(dynamic, AiRules.AnthropicDynamicSearch(model));

    // ---- OpenAI Responses API ----

    [Fact]
    public async Task OpenAISearchUsesTheResponsesApiWithTheWebSearchToolAndADatedPrompt()
    {
        var today = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(-5));
        var options = new AiOptions(provider: AiProviderKind.OpenAICompatible, baseUrl: "https://api.openai.com/v1",
            openAICompatibleModel: "gpt-5.5");
        var requests = new List<(string Url, string Body)>();
        using var http = Fake(async (request, token) =>
        {
            requests.Add((request.RequestUri!.ToString(), await request.Content!.ReadAsStringAsync(token)));
            return Sse("data: {\"type\":\"response.output_text.delta\",\"delta\":\"ok\"}\n\n" +
                "data: {\"type\":\"response.completed\",\"response\":{\"output\":[]}}\n\n");
        });
        var chunks = await Collect(new PaletteAiProvider(options, new Keys(), http, webSearch: true, clock: () => today),
            "q", [new("prior", "reply")]);
        var (url, body) = Assert.Single(requests);
        Assert.Equal("https://api.openai.com/v1/responses", url);
        using var json = JsonDocument.Parse(body); var root = json.RootElement;
        Assert.Equal("gpt-5.5", root.GetProperty("model").GetString());
        Assert.True(root.GetProperty("stream").GetBoolean());
        Assert.False(root.GetProperty("store").GetBoolean());
        Assert.EndsWith(" Today is 2026-12-01.", root.GetProperty("instructions").GetString());
        var tool = Assert.Single(root.GetProperty("tools").EnumerateArray());
        Assert.Equal("web_search", tool.GetProperty("type").GetString());
        var input = root.GetProperty("input");
        Assert.Equal(3, input.GetArrayLength());
        Assert.Equal("prior", input[0].GetProperty("content").GetString());
        Assert.Equal("assistant", input[1].GetProperty("role").GetString());
        Assert.Equal("q", input[2].GetProperty("content").GetString());
        Assert.Equal("ok", string.Concat(chunks.Select(c => c.Text)));
    }

    [Fact]
    public async Task OpenAIWithoutSearchKeepsTheUnchangedChatCompletionsRequest()
    {
        var options = new AiOptions(provider: AiProviderKind.OpenAICompatible, baseUrl: "https://api.openai.com/v1") { SearchWeb = false };
        var requests = new List<(string Url, string Body)>();
        using var http = Fake(async (request, token) =>
        {
            requests.Add((request.RequestUri!.ToString(), await request.Content!.ReadAsStringAsync(token)));
            return Sse("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n");
        });
        await Collect(new PaletteAiProvider(options, new Keys(), http, webSearch: true), "q", []);
        var (url, body) = Assert.Single(requests);
        Assert.Equal("https://api.openai.com/v1/chat/completions", url);
        Assert.Equal(AiRequestBuilder.OpenAI(options, "q", []), body);
    }

    [Fact]
    public async Task ResponsesStreamShowsTheSearchStatusAndEndsWithCitedSources()
    {
        var options = new AiOptions(provider: AiProviderKind.OpenAICompatible, baseUrl: "https://api.openai.com/v1");
        string sse =
            "event: response.web_search_call.in_progress\ndata: {\"type\":\"response.web_search_call.in_progress\",\"item_id\":\"ws_1\"}\n\n" +
            "data: {\"type\":\"response.web_search_call.searching\",\"item_id\":\"ws_1\"}\n\n" +
            "data: {\"type\":\"response.web_search_call.completed\",\"item_id\":\"ws_1\"}\n\n" +
            "data: {\"type\":\"response.reasoning_summary_text.delta\",\"delta\":\"HIDDEN_REASONING\"}\n\n" +
            "data: {\"type\":\"response.output_text.delta\",\"delta\":\"Sunny \"}\n\n" +
            "data: {\"type\":\"response.output_text.annotation.added\",\"annotation\":{\"type\":\"url_citation\",\"url\":\"https://weather.example/today\",\"title\":\"Weather today\"}}\n\n" +
            "data: {\"type\":\"response.output_text.annotation.added\",\"annotation\":{\"type\":\"url_citation\",\"url\":\"javascript:alert(1)\",\"title\":\"bad\"}}\n\n" +
            "data: {\"type\":\"response.output_text.delta\",\"delta\":\"today.\"}\n\n" +
            "data: {\"type\":\"response.completed\",\"response\":{\"output\":[]}}\n\n";
        using var http = Fake((_, _) => Task.FromResult(Sse(sse)));
        var chunks = await Collect(new PaletteAiProvider(options, new Keys(), http, webSearch: true), "q", []);
        Assert.Equal(AiRules.WebSearchStatus, chunks[0].Status);
        Assert.Equal(AiRules.WebSearchStatus, chunks[1].Status);
        Assert.Equal("", chunks[2].Status);
        string text = string.Concat(chunks.Select(c => c.Text));
        Assert.StartsWith("Sunny today.", text);
        Assert.DoesNotContain("HIDDEN_REASONING", text);
        Assert.EndsWith("\n\n**Sources**\n- [Weather today](https://weather.example/today)", text);
        Assert.DoesNotContain("javascript", text);
    }

    [Fact]
    public void ResponsesCitationsOnlyOnTheFinalResponseStillBecomeSources()
    {
        var sources = new List<(string? Url, string? Title)>();
        string done = "{\"type\":\"response.completed\",\"response\":{\"output\":[{\"type\":\"web_search_call\"}," +
            "{\"type\":\"message\",\"content\":[{\"type\":\"output_text\",\"text\":\"x\",\"annotations\":[" +
            "{\"type\":\"url_citation\",\"url\":\"https://a.example/\",\"title\":\"A\"}]}]}]}}";
        Assert.Empty(AiRequestBuilder.ParseOpenAIResponses(done, sources));
        Assert.Equal(("https://a.example/", "A"), Assert.Single(sources));
    }

    [Theory]
    [InlineData("max_output_tokens", "\n\nThe answer reached its length limit.")]
    [InlineData("content_filter", "\n\nThe provider declined to answer this question.")]
    public void IncompleteResponsesExplainWhy(string reason, string note)
    {
        string data = "{\"type\":\"response.incomplete\",\"response\":{\"incomplete_details\":{\"reason\":\"" + reason + "\"}}}";
        Assert.Equal(note, Assert.Single(AiRequestBuilder.ParseOpenAIResponses(data, [])).Text);
    }

    [Theory]
    [InlineData("{\"type\":\"error\",\"code\":\"rate_limit_exceeded\",\"message\":\"SECRET\"}", "busy")]
    [InlineData("{\"type\":\"error\",\"code\":\"invalid_model\",\"message\":\"SECRET\"}", "rejected")]
    [InlineData("{\"type\":\"response.failed\",\"response\":{\"error\":{\"code\":\"server_error\",\"message\":\"SECRET\"}}}", "unavailable")]
    [InlineData("not json", "invalid stream")]
    public void ResponsesErrorsNeverSurfaceProviderText(string data, string expected)
    {
        var error = Assert.Throws<AiAnswerException>(() => AiRequestBuilder.ParseOpenAIResponses(data, []));
        Assert.Contains(expected, error.Message);
        Assert.DoesNotContain("SECRET", error.Message);
    }

    // ---- Anthropic web search server tool ----

    [Theory]
    [InlineData("claude-opus-5-5", "web_search_20260209")]
    [InlineData("claude-haiku-4-5", "web_search_20250305")]
    public async Task AnthropicSearchDeclaresTheWebSearchToolWithFiveSearchesAndADatedPrompt(string model, string toolType)
    {
        var today = new DateTimeOffset(2026, 12, 1, 9, 0, 0, TimeSpan.FromHours(-5));
        var options = new AiOptions(provider: AiProviderKind.Anthropic, anthropicModel: model);
        var bodies = new List<string>();
        using var http = Fake(async (request, token) =>
        {
            bodies.Add(await request.Content!.ReadAsStringAsync(token));
            return Sse(AnthropicStream(TextBlock(0, "ok")));
        });
        await Collect(new PaletteAiProvider(options, new Keys(), http, webSearch: true, clock: () => today), "q", []);
        using var json = JsonDocument.Parse(Assert.Single(bodies)); var root = json.RootElement;
        var tool = Assert.Single(root.GetProperty("tools").EnumerateArray());
        Assert.Equal(toolType, tool.GetProperty("type").GetString());
        Assert.Equal("web_search", tool.GetProperty("name").GetString());
        Assert.Equal(5, tool.GetProperty("max_uses").GetInt32());
        Assert.EndsWith(" Today is 2026-12-01.", root.GetProperty("system").GetString());
        Assert.False(root.TryGetProperty("tool_choice", out _));
    }

    [Fact]
    public async Task AnthropicWithoutSearchDeclaresNoTools()
    {
        var options = new AiOptions(provider: AiProviderKind.Anthropic, anthropicModel: "claude-opus-5-5") { SearchWeb = false };
        var bodies = new List<string>();
        using var http = Fake(async (request, token) =>
        {
            bodies.Add(await request.Content!.ReadAsStringAsync(token));
            return Sse(AnthropicStream(TextBlock(0, "ok")));
        });
        var chunks = await Collect(new PaletteAiProvider(options, new Keys(), http, webSearch: true), "q", []);
        using var json = JsonDocument.Parse(Assert.Single(bodies));
        Assert.False(json.RootElement.TryGetProperty("tools", out _));
        Assert.DoesNotContain("Today is", json.RootElement.GetProperty("system").GetString());
        Assert.Equal("ok", string.Concat(chunks.Select(c => c.Text)));
    }

    [Fact]
    public async Task AnthropicSearchShowsTheStatusAndEndsWithTheCitedPages()
    {
        var options = new AiOptions(provider: AiProviderKind.Anthropic, anthropicModel: "claude-opus-5-5");
        string stream = AnthropicStream(
            Event("content_block_start", "{\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"server_tool_use\",\"id\":\"srvtoolu_1\",\"name\":\"web_search\",\"input\":{}}}") +
            Event("content_block_stop", "{\"type\":\"content_block_stop\",\"index\":0}") +
            Event("content_block_start", "{\"type\":\"content_block_start\",\"index\":1,\"content_block\":{\"type\":\"web_search_tool_result\",\"tool_use_id\":\"srvtoolu_1\",\"content\":[" +
                "{\"type\":\"web_search_result\",\"url\":\"https://found.example/one\",\"title\":\"Found one\",\"encrypted_content\":\"e\",\"page_age\":null}]}}") +
            Event("content_block_stop", "{\"type\":\"content_block_stop\",\"index\":1}") +
            Event("content_block_start", "{\"type\":\"content_block_start\",\"index\":2,\"content_block\":{\"type\":\"text\",\"text\":\"\",\"citations\":null}}") +
            Event("content_block_delta", "{\"type\":\"content_block_delta\",\"index\":2,\"delta\":{\"type\":\"citations_delta\",\"citation\":{\"type\":\"web_search_result_location\"," +
                "\"url\":\"https://cited.example/two\",\"title\":\"Cited two\",\"encrypted_index\":\"i\",\"cited_text\":\"c\"}}}") +
            Event("content_block_delta", "{\"type\":\"content_block_delta\",\"index\":2,\"delta\":{\"type\":\"text_delta\",\"text\":\"Answer.\"}}") +
            Event("content_block_stop", "{\"type\":\"content_block_stop\",\"index\":2}"));
        using var http = Fake((_, _) => Task.FromResult(Sse(stream)));
        var chunks = await Collect(new PaletteAiProvider(options, new Keys(), http, webSearch: true), "q", []);
        Assert.Equal(AiRules.WebSearchStatus, chunks[0].Status);
        Assert.Equal("", chunks[1].Status);
        string text = string.Concat(chunks.Select(c => c.Text));
        Assert.StartsWith("Answer.", text);
        Assert.EndsWith("\n\n**Sources**\n- [Cited two](https://cited.example/two)", text);
        Assert.DoesNotContain("found.example", text);
    }

    [Fact]
    public async Task AnthropicSearchWithoutCitationsFallsBackToTheSearchResults()
    {
        var options = new AiOptions(provider: AiProviderKind.Anthropic, anthropicModel: "claude-opus-5-5");
        string stream = AnthropicStream(
            Event("content_block_start", "{\"type\":\"content_block_start\",\"index\":0,\"content_block\":{\"type\":\"web_search_tool_result\",\"tool_use_id\":\"srvtoolu_1\",\"content\":[" +
                "{\"type\":\"web_search_result\",\"url\":\"https://found.example/one\",\"title\":\"Found one\",\"encrypted_content\":\"e\",\"page_age\":null}]}}") +
            Event("content_block_stop", "{\"type\":\"content_block_stop\",\"index\":0}") +
            TextBlock(1, "Answer."));
        using var http = Fake((_, _) => Task.FromResult(Sse(stream)));
        var chunks = await Collect(new PaletteAiProvider(options, new Keys(), http, webSearch: true), "q", []);
        Assert.EndsWith("\n\n**Sources**\n- [Found one](https://found.example/one)", string.Concat(chunks.Select(c => c.Text)));
    }

    [Fact]
    public void PauseTurnExplainsThatTheSearchStopped() =>
        Assert.Equal("\n\nThe web search took too many steps. Ask again to continue.", AiRules.StopNote("pause_turn"));

    // ---- helpers ----

    private static string Event(string name, string data) => "event: " + name + "\ndata: " + data + "\n\n";
    private static string TextBlock(int index, string text) =>
        Event("content_block_start", "{\"type\":\"content_block_start\",\"index\":" + index + ",\"content_block\":{\"type\":\"text\",\"text\":\"\"}}") +
        Event("content_block_delta", "{\"type\":\"content_block_delta\",\"index\":" + index + ",\"delta\":{\"type\":\"text_delta\",\"text\":\"" + text + "\"}}") +
        Event("content_block_stop", "{\"type\":\"content_block_stop\",\"index\":" + index + "}");
    private static string AnthropicStream(string blocks) =>
        Event("message_start", "{\"type\":\"message_start\",\"message\":{\"id\":\"msg_1\",\"type\":\"message\",\"role\":\"assistant\"," +
            "\"model\":\"claude-opus-5-5\",\"content\":[],\"stop_reason\":null,\"stop_sequence\":null,\"usage\":{\"input_tokens\":1,\"output_tokens\":1}}}") +
        blocks +
        Event("message_delta", "{\"type\":\"message_delta\",\"delta\":{\"stop_reason\":\"end_turn\",\"stop_sequence\":null},\"usage\":{\"output_tokens\":5}}") +
        Event("message_stop", "{\"type\":\"message_stop\"}");
    private static async Task<List<AiChunk>> Collect(PaletteAiProvider provider, string question, IReadOnlyList<AiTurn> history)
    {
        var chunks = new List<AiChunk>();
        await foreach (var chunk in provider.StreamAsync(question, history, CancellationToken.None)) chunks.Add(chunk);
        return chunks;
    }
    private static HttpClient Fake(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) => new(new FakeHandler(send));
    private static HttpResponseMessage Sse(string text) =>
        new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "text/event-stream") };
    private sealed class Keys : IAiCredentialStore
    {
        public string? Read(AiProviderKind provider) => "test-only";
        public void Save(AiProviderKind provider, string key) => throw new NotSupportedException();
        public void Remove(AiProviderKind provider) => throw new NotSupportedException();
    }
    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token); }
}
