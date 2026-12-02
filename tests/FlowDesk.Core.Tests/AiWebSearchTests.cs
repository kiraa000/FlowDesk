using System.Net;
using System.Text;
using System.Text.Json;
using FlowDesk.Core.Palette;
using FlowDesk.Core.Storage;

namespace FlowDesk.Core.Tests;

public sealed class AiWebSearchTests
{
    [Theory]
    [InlineData(AiProviderKind.DeepSeek, true, true, true)]
    [InlineData(AiProviderKind.DeepSeek, false, true, false)]
    [InlineData(AiProviderKind.DeepSeek, true, false, false)]
    [InlineData(AiProviderKind.OpenAICompatible, true, true, false)]
    [InlineData(AiProviderKind.OpenRouter, true, true, false)]
    [InlineData(AiProviderKind.OpenCodeGo, true, true, false)]
    [InlineData(AiProviderKind.OpenCodeGo, false, true, false)]
    public async Task DeepSeekToolsAreDeclaredOnlyForAnOrdinaryDeepSeekModelAnswerWithTheSettingOn(
        AiProviderKind provider, bool searchWeb, bool ordinaryAnswer, bool expected)
    {
        var options = new AiOptions { Provider = provider, SearchWeb = searchWeb, BaseUrl = "https://local.example/v1" };
        var bodies = new List<string>();
        using var http = new HttpClient(new FakeHandler(async (request, token) =>
        {
            bodies.Add(await request.Content!.ReadAsStringAsync(token));
            return Sse("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n");
        }));
        await foreach (var _ in new PaletteAiProvider(options, new Keys(), http, webSearch: ordinaryAnswer)
            .StreamAsync("q", [new("prior", "reply")], CancellationToken.None)) { }
        Assert.Equal(expected, AiRequestBuilder.UsesWebSearch(options, ordinaryAnswer));
        string body = Assert.Single(bodies);
        using var json = JsonDocument.Parse(body); var root = json.RootElement;
        Assert.Equal(expected, root.TryGetProperty("tools", out var tools));
        if (expected)
        {
            Assert.Equal(2, tools.GetArrayLength());
            Assert.Equal("deepseek_web_search", tools[0].GetProperty("type").GetString());
            Assert.Equal("deepseek_read_url", tools[1].GetProperty("type").GetString());
            Assert.Single(tools[0].EnumerateObject());
            Assert.Single(tools[1].EnumerateObject());
        }
        Assert.False(root.TryGetProperty("tool_choice", out _));
        Assert.False(root.TryGetProperty("thinking", out _));
        // The chat-completions request without tools must stay byte-identical (Anthropic uses its SDK).
        if (!expected && provider != AiProviderKind.Anthropic)
            Assert.Equal(AiRequestBuilder.OpenAI(options, "q", [new("prior", "reply")]), body);
    }

    [Theory]
    [InlineData(AiProviderKind.DeepSeek, true, true)]
    [InlineData(AiProviderKind.DeepSeek, false, false)]
    [InlineData(AiProviderKind.Anthropic, true, false)]
    [InlineData(AiProviderKind.OpenAICompatible, true, false)]
    [InlineData(AiProviderKind.OpenRouter, true, false)]
    [InlineData(AiProviderKind.OpenCodeGo, true, false)]
    public void PlainAnswerRequestIsUnchangedWhenToolsAreNotUsed(AiProviderKind provider, bool searchWeb, bool webSearch)
    {
        var options = new AiOptions { Provider = provider, SearchWeb = searchWeb };
        string plain = AiRequestBuilder.OpenAI(options, "q");
        string withFlag = AiRequestBuilder.OpenAI(options, "q", null, webSearch);
        if (webSearch) Assert.NotEqual(plain, withFlag);
        else Assert.Equal(plain, withFlag);
        Assert.DoesNotContain("deepseek_web_search", plain);
        Assert.DoesNotContain("tool_choice", plain);
        Assert.DoesNotContain("thinking", plain);
    }

    [Fact]
    public void ServerToolEventsCarryNoTextAndDriveTheSearchStatus()
    {
        var started = AiRequestBuilder.ParseOpenAI("{\"choices\":[{\"server_tool_event\":{\"type\":\"call_started\"}}]}");
        var chunk = Assert.Single(started);
        Assert.Equal("", chunk.Text);
        Assert.Equal(AiRules.WebSearchStatus, chunk.Status);

        Assert.Empty(AiRequestBuilder.ParseOpenAI("{\"choices\":[{\"server_tool_event\":{\"type\":\"step_reasoning_done\"}}]}"));
        Assert.Empty(AiRequestBuilder.ParseOpenAI("{\"choices\":[{\"server_tool_event\":{\"type\":\"unknown\"}}]}"));

        var completed = Assert.Single(AiRequestBuilder.ParseOpenAI("{\"choices\":[{\"server_tool_event\":{\"type\":\"call_completed\"}}]}"));
        Assert.Equal("", completed.Text);
        Assert.Equal("", completed.Status);
    }

    [Fact]
    public void CitationsBecomeOneSourcesBlockAfterTheAnswer()
    {
        string data = """
            {"choices":[{"delta":{"content":"answer","annotations":[
              {"type":"url_citation","url_citation":{"url":"https://a.example/page","title":"  [A] title  ","start_index":0,"end_index":1}},
              {"type":"url_citation","url_citation":{"url":"https://a.example/page","title":"duplicate","start_index":0,"end_index":1}},
              {"type":"url_citation","url_citation":{"url":"ftp://bad.example/x","title":"bad"}},
              {"type":"url_citation","url_citation":{"url":"https://b.example/?q=1)","title":"https://b.example/?q=1)"}},
              {"type":"url_citation","url_citation":{"url":"https://c.example/","title":"line\u0001break"}},
              {"type":"url_citation","url_citation":{"url":"https://d.example/","title":"4"}},
              {"type":"url_citation","url_citation":{"url":"https://e.example/","title":"5"}},
              {"type":"url_citation","url_citation":{"url":"https://f.example/","title":"6"}}
            ]},"finish_reason":"stop"}]}
            """;
        var chunks = AiRequestBuilder.ParseOpenAI(data);
        Assert.Equal("answer", chunks[0].Text);
        string sources = chunks[^1].Text;
        Assert.StartsWith("\n\n**Sources**\n- [A title](https://a.example/page)", sources);
        Assert.DoesNotContain("duplicate", sources);
        Assert.DoesNotContain("ftp://", sources);
        Assert.Contains("- [b.example](https://b.example/?q=1%29)", sources);
        Assert.Contains("- [linebreak](https://c.example/)", sources);
        Assert.Equal(5, sources.Split("\n- ").Length - 1);
        Assert.Contains("e.example", sources); Assert.DoesNotContain("f.example", sources);
        // The palette Markdown turns the block into a bold heading and linked list items.
        var blocks = AiMarkdown.Parse(sources);
        Assert.Contains(blocks, b => b.Kind == AiBlockKind.ListItem && b.Spans.Any(s => s.Link == "https://a.example/page"));
        Assert.Contains(blocks, b => b.Kind == AiBlockKind.ListItem && b.Spans.Any(s => s.Link == "https://b.example/?q=1%29"));
    }

    [Fact]
    public void WithoutCitationsTheSearchResultsOfServerToolCallsBecomeTheSources()
    {
        // DeepSeek omits annotations when the answer cites nothing (live 1.4.3 check); the final delta
        // still carries server_tool_calls with each search's sources and any opened page.
        string data = """
            {"choices":[{"delta":{"content":"","reasoning_content":"","server_tool_calls":[
              {"index":1,"calls":[
                {"index":0,"type":"deepseek_web_search","kind":"search","status":"completed","sources":[
                  {"type":"url","url":"https://a.example/news","title":"A news","snippet":"s"},
                  {"type":"url","url":"javascript:alert(1)","title":"bad"},
                  {"type":"url","url":"https://a.example/news","title":"dup"}]},
                {"index":1,"type":"deepseek_read_url","kind":"read","status":"completed","page":{"url":"https://b.example/doc","title":"B doc"}},
                {"index":2,"type":"deepseek_web_search","status":"failed","error":{"code":"x"}}]}
            ]},"finish_reason":"stop"}]}
            """;
        var chunks = AiRequestBuilder.ParseOpenAI(data);
        string sources = chunks[^1].Text;
        Assert.Equal("\n\n**Sources**\n- [A news](https://a.example/news)\n- [B doc](https://b.example/doc)", sources);

        // Citations win when both are present.
        string both = """
            {"choices":[{"delta":{"content":"x","annotations":[{"type":"url_citation","url_citation":{"url":"https://c.example/","title":"C"}}],
              "server_tool_calls":[{"calls":[{"sources":[{"url":"https://a.example/news","title":"A"}]}]}]},"finish_reason":"stop"}]}
            """;
        Assert.Equal("\n\n**Sources**\n- [C](https://c.example/)", AiRequestBuilder.ParseOpenAI(both)[^1].Text);
        // Malformed steps are ignored without failing the answer.
        Assert.Single(AiRequestBuilder.ParseOpenAI("""{"choices":[{"delta":{"content":"y","server_tool_calls":[1,{"calls":"z"},{"calls":[null,{"page":"p"}]}]}}]}"""));
    }

    [Fact]
    public void TitlesFallBackToTheHostAndLongTitlesAreCapped()
    {
        string longTitle = new('x', 100);
        string data = "{\"choices\":[{\"delta\":{\"annotations\":[" +
            "{\"url_citation\":{\"url\":\"https://host.example/path\",\"title\":\"https://host.example/path\"}}," +
            "{\"url_citation\":{\"url\":\"https://no-title.example/\"}}," +
            "{\"url_citation\":{\"url\":\"https://long.example/\",\"title\":\"" + longTitle + "\"}}," +
            "{\"url_citation\":{\"url\":\"https://empty.example/\",\"title\":\"   \"}}]}}]}";
        string sources = Assert.Single(AiRequestBuilder.ParseOpenAI(data)).Text;
        Assert.Contains("- [host.example](https://host.example/path)", sources);
        Assert.Contains("- [no-title.example](https://no-title.example/)", sources);
        Assert.Contains("- [" + new string('x', 80) + "](https://long.example/)", sources);
        Assert.Contains("- [empty.example](https://empty.example/)", sources);
    }

    [Theory]
    [InlineData("{\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}")]
    [InlineData("{\"choices\":[{\"delta\":{\"content\":\"ok\",\"annotations\":null}}]}")]
    [InlineData("{\"choices\":[{\"delta\":{\"annotations\":\"not-an-array\"}}]}")]
    [InlineData("{\"choices\":[{\"delta\":{\"annotations\":[1,\"x\",null,{\"url_citation\":{\"url\":\"not a url\"}}]}}]}")]
    [InlineData("{\"choices\":[{\"delta\":{\"annotations\":[{\"type\":\"url_citation\"}]}}]}")]
    [InlineData("{\"choices\":[{\"delta\":{},\"annotations\":[]}]}")]
    public void MalformedOrEmptyAnnotationsProduceNoSourcesBlockAndNoError(string data)
    {
        var chunks = AiRequestBuilder.ParseOpenAI(data);
        Assert.DoesNotContain(chunks, chunk => chunk.Text.Contains("**Sources**", StringComparison.Ordinal));
    }

    [Fact]
    public void SearchTimeoutIs120SecondsOnlyWhenToolsAreDeclared()
    {
        Assert.Equal(TimeSpan.FromSeconds(120), PaletteAiProvider.RequestTimeout(true));
        Assert.Equal(TimeSpan.FromSeconds(60), PaletteAiProvider.RequestTimeout(false));
        foreach (var provider in Enum.GetValues<AiProviderKind>())
        foreach (bool searchWeb in new[] { true, false })
        foreach (bool ordinary in new[] { true, false })
        {
            var options = new AiOptions { Provider = provider, SearchWeb = searchWeb };
            bool tools = AiRequestBuilder.UsesWebSearch(options, ordinary);
            Assert.Equal(tools, PaletteAiProvider.RequestTimeout(tools) == TimeSpan.FromSeconds(120));
        }
    }

    [Theory]
    [InlineData("{\"server_tool_event\":{\"type\":\"call_started\"}}")]
    [InlineData("{\"choices\":[{\"server_tool_event\":{\"type\":\"call_started\"}}]}")]
    [InlineData("{\"choices\":[{\"delta\":{\"server_tool_event\":{\"type\":\"call_started\"}}}]}")]
    public void CallStartedAtTheChunkRootChoiceOrDeltaShowsTheSearchStatus(string data)
    {
        var chunk = Assert.Single(AiRequestBuilder.ParseOpenAI(data));
        Assert.Equal("", chunk.Text);
        Assert.Equal(AiRules.WebSearchStatus, chunk.Status);
    }

    [Theory]
    [InlineData("{\"server_tool_event\":{\"type\":\"call_completed\"}}")]
    [InlineData("{\"choices\":[{\"server_tool_event\":{\"type\":\"call_completed\"}}]}")]
    [InlineData("{\"choices\":[{\"delta\":{\"server_tool_event\":{\"type\":\"call_completed\"}}}]}")]
    public void CallCompletedAtTheChunkRootChoiceOrDeltaClearsTheSearchStatus(string data)
    {
        var chunk = Assert.Single(AiRequestBuilder.ParseOpenAI(data));
        Assert.Equal("", chunk.Text);
        Assert.Equal("", chunk.Status);
    }

    [Fact]
    public async Task WebSearchRequestAddsTheLocalDateToTheSystemPromptOnly()
    {
        var today = new DateTimeOffset(2026, 11, 30, 23, 30, 0, TimeSpan.FromHours(-5));
        var options = new AiOptions { Provider = AiProviderKind.DeepSeek };
        string search = AiRequestBuilder.OpenAI(options, "q", null, webSearch: true, today: today);
        Assert.EndsWith(" Today is 2026-11-30.", SystemContent(search));
        Assert.DoesNotContain("Today is", AiRequestBuilder.OpenAI(options, "q", null, webSearch: false, today: today));

        var bodies = new List<string>();
        using var http = new HttpClient(new FakeHandler(async (request, token) =>
        {
            bodies.Add(await request.Content!.ReadAsStringAsync(token));
            return Sse("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n");
        }));
        await foreach (var _ in new PaletteAiProvider(options, new Keys(), http, webSearch: true, clock: () => today)
            .StreamAsync("q", CancellationToken.None)) { }
        Assert.EndsWith(" Today is 2026-11-30.", SystemContent(Assert.Single(bodies)));
        bodies.Clear();
        await foreach (var _ in new PaletteAiProvider(options, new Keys(), http, webSearch: false, clock: () => today)
            .StreamAsync("q", CancellationToken.None)) { }
        Assert.DoesNotContain("Today is", SystemContent(Assert.Single(bodies)));
    }

    [Fact]
    public async Task DiagnosticsLogOnlyTheChunkShapeAndNeverTextUrlsOrQuestions()
    {
        Directory.CreateDirectory(TestPaths.Root);
        string path = Path.Combine(TestPaths.Root, "flowdesk-ai-diag-" + Guid.NewGuid().ToString("N") + ".log");
        Environment.SetEnvironmentVariable(AiStreamDiagnostics.Variable, path);
        try
        {
            string sse = "data: {\"server_tool_event\":{\"type\":\"call_started\"}}\n\n" +
                "data: {\"choices\":[{\"delta\":{\"server_tool_event\":{\"type\":\"call_completed\"}}}]}\n\n" +
                "data: {\"choices\":[{\"delta\":{\"content\":\"SECRET_ANSWER\",\"annotations\":[{\"type\":\"url_citation\"," +
                "\"url_citation\":{\"url\":\"https://secret.example/path\",\"title\":\"SECRET_TITLE\"}}]},\"finish_reason\":\"stop\"}]}\n\n" +
                "data: [DONE]\n\n";
            using var http = new HttpClient(new FakeHandler((_, _) => Task.FromResult(Sse(sse))));
            var options = new AiOptions { Provider = AiProviderKind.DeepSeek };
            await foreach (var _ in new PaletteAiProvider(options, new Keys(), http, webSearch: true)
                .StreamAsync("SECRET_QUESTION", CancellationToken.None)) { }
            string log = await ReadSharedLogAsync(path);
            Assert.Contains("ai request provider=DeepSeek tools=yes", log);
            Assert.Contains("top=[server_tool_event]", log);
            Assert.Contains("event=call_started@root", log);
            Assert.Contains("event=call_completed@delta", log);
            Assert.Contains("delta=[content,annotations]", log);
            Assert.Contains("annotations=1", log);
            Assert.Contains("finish=stop", log);
            Assert.DoesNotContain("SECRET_ANSWER", log);
            Assert.DoesNotContain("SECRET_TITLE", log);
            Assert.DoesNotContain("SECRET_QUESTION", log);
            Assert.DoesNotContain("secret.example", log);
            await foreach (var _ in new PaletteAiProvider(options, new Keys(), http, webSearch: false)
                .StreamAsync("q", CancellationToken.None)) { }
            Assert.Contains("tools=no", await ReadSharedLogAsync(path));
        }
        finally
        {
            Environment.SetEnvironmentVariable(AiStreamDiagnostics.Variable, null);
            try { File.Delete(path); } catch (Exception) { }
        }
    }

    private static async Task<string> ReadSharedLogAsync(string path)
    {
        // Other provider tests can capture this process-wide diagnostic setting and append while we read.
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        using var reader = new StreamReader(stream);
        return await reader.ReadToEndAsync();
    }

    [Fact]
    public void SearchWebDefaultsOnAndOldSettingsLoadTrue()
    {
        Assert.True(new AiOptions().SearchWeb);
        Assert.True(JsonSerializer.Deserialize<AiOptions>("{}", JsonStore.Options)!.SearchWeb);
        var off = new AiOptions { SearchWeb = false };
        string json = JsonSerializer.Serialize(off, JsonStore.Options);
        Assert.False(JsonSerializer.Deserialize<AiOptions>(json, JsonStore.Options)!.SearchWeb);
        Assert.True(JsonSerializer.Deserialize<AiOptions>(JsonSerializer.Serialize(new AiOptions(), JsonStore.Options), JsonStore.Options)!.SearchWeb);
    }

    private static string SystemContent(string body)
    {
        using var json = JsonDocument.Parse(body);
        return json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
    }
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
