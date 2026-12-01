using System.Net;
using System.Text;
using System.Text.Json;
using FlowDesk.Core.Palette;
using FlowDesk.Core.Storage;

namespace FlowDesk.Core.Tests;

public sealed class PaletteAiProvidersTests
{
    [Theory]
    [InlineData(AiProviderKind.Anthropic, 0)]
    [InlineData(AiProviderKind.OpenAICompatible, 1)]
    [InlineData(AiProviderKind.OpenRouter, 2)]
    [InlineData(AiProviderKind.DeepSeek, 3)]
    [InlineData(AiProviderKind.OpenCodeGo, 4)]
    public void ProviderEnumOrderStaysStableForSavedSettings(AiProviderKind provider, int value) => Assert.Equal(value, (int)provider);

    [Fact]
    public void DefaultsCoverEveryProviderWithoutSharingOneModel()
    {
        var options = new AiOptions();
        Assert.Equal(AiProviderKind.Anthropic, options.Provider);
        Assert.Equal("claude-opus-5-5", options.AnthropicModel); Assert.Equal(options.AnthropicModel, options.Model);
        Assert.Equal("gpt-4.1-mini", options.OpenAICompatibleModel);
        Assert.Equal("deepseek-flash", options.DeepSeekModel);
        Assert.Equal("deepseek-v4.1-flash", options.OpenCodeGoModel);
        Assert.False(string.IsNullOrWhiteSpace(options.OpenRouterModel));
        Assert.Equal(5, new[] { options.AnthropicModel, options.OpenAICompatibleModel, options.OpenRouterModel, options.DeepSeekModel, options.OpenCodeGoModel }.Distinct().Count());
    }

    [Theory]
    [InlineData("{\"Provider\":\"Anthropic\",\"BaseUrl\":\"https://old.example/v1\",\"Model\":\"old-anthropic\",\"ShowFallback\":false}")]
    [InlineData("{\"ShowFallback\":false,\"Model\":\"old-anthropic\",\"BaseUrl\":\"https://old.example/v1\",\"Provider\":\"Anthropic\"}")]
    [InlineData("{\"ShowFallback\":false,\"Model\":\"old-anthropic\",\"Provider\":\"Anthropic\"}")]
    public void LegacyAnthropicModelMigratesToAnthropicOnlyInEitherPropertyOrder(string json)
    {
        var options = JsonSerializer.Deserialize<AiOptions>(json, JsonStore.Options)!;
        var defaults = new AiOptions();
        Assert.Equal(AiProviderKind.Anthropic, options.Provider);
        Assert.Equal("old-anthropic", options.AnthropicModel); Assert.Equal("old-anthropic", options.Model);
        Assert.Equal(defaults.OpenAICompatibleModel, options.OpenAICompatibleModel);
        Assert.Equal(defaults.OpenRouterModel, options.OpenRouterModel); Assert.Equal(defaults.DeepSeekModel, options.DeepSeekModel);
        Assert.Equal(defaults.OpenCodeGoModel, options.OpenCodeGoModel);
        Assert.False(options.ShowFallback);
    }

    [Theory]
    [InlineData("{\"Provider\":\"OpenAICompatible\",\"BaseUrl\":\"https://old.example/v1\",\"Model\":\"old-openai\"}")]
    [InlineData("{\"Model\":\"old-openai\",\"BaseUrl\":\"https://old.example/v1\",\"Provider\":\"OpenAICompatible\"}")]
    public void LegacyCompatibleModelMigratesToCompatibleOnlyInEitherPropertyOrder(string json)
    {
        var options = JsonSerializer.Deserialize<AiOptions>(json, JsonStore.Options)!;
        var defaults = new AiOptions();
        Assert.Equal(AiProviderKind.OpenAICompatible, options.Provider);
        Assert.Equal("old-openai", options.OpenAICompatibleModel); Assert.Equal("old-openai", options.Model);
        Assert.Equal(defaults.AnthropicModel, options.AnthropicModel);
        Assert.Equal(defaults.OpenRouterModel, options.OpenRouterModel); Assert.Equal(defaults.DeepSeekModel, options.DeepSeekModel);
    }

    [Theory]
    [InlineData("{\"Provider\":\"DeepSeek\",\"Model\":\"legacy-model\",\"DeepSeekModel\":\"explicit-model\"}")]
    [InlineData("{\"DeepSeekModel\":\"explicit-model\",\"Model\":\"legacy-model\",\"Provider\":\"DeepSeek\"}")]
    [InlineData("{\"Model\":\"legacy-model\",\"Provider\":\"DeepSeek\",\"DeepSeekModel\":\"explicit-model\"}")]
    [InlineData("{\"Provider\":\"Anthropic\",\"Model\":\"legacy-model\",\"AnthropicModel\":\"explicit-model\"}")]
    [InlineData("{\"AnthropicModel\":\"explicit-model\",\"Model\":\"legacy-model\",\"Provider\":\"Anthropic\"}")]
    public void ExplicitProviderModelWinsOverLegacyModelInAnyJsonOrder(string json)
    {
        var options = JsonSerializer.Deserialize<AiOptions>(json, JsonStore.Options)!;
        Assert.Equal("explicit-model", options.Model);
        Assert.Equal("explicit-model", options.Provider == AiProviderKind.Anthropic ? options.AnthropicModel : options.DeepSeekModel);
    }

    [Fact]
    public void RoundTripPreservesEveryProviderModelAndEndpoint()
    {
        var options = Set(Set(Set(Set(Set(new AiOptions { BaseUrl = "https://custom.example/v1", ShowFallback = false },
            AiProviderKind.Anthropic, "anthropic-model"), AiProviderKind.OpenAICompatible, "compatible-model"),
            AiProviderKind.OpenRouter, "openrouter-model"), AiProviderKind.DeepSeek, "deepseek-model"),
            AiProviderKind.OpenCodeGo, "opencode-go-model");
        string json = JsonSerializer.Serialize(options, JsonStore.Options);
        Assert.Contains("\"AnthropicModel\"", json); Assert.Contains("\"OpenAICompatibleModel\"", json);
        Assert.Contains("\"OpenRouterModel\"", json); Assert.Contains("\"DeepSeekModel\"", json);
        Assert.Contains("\"OpenCodeGoModel\"", json);
        var copy = JsonSerializer.Deserialize<AiOptions>(json, JsonStore.Options)!;
        Assert.Equal(options, copy);
        Assert.Equal(json, JsonSerializer.Serialize(copy, JsonStore.Options));
        Assert.Equal("anthropic-model", copy.AnthropicModel); Assert.Equal("compatible-model", copy.OpenAICompatibleModel);
        Assert.Equal("openrouter-model", copy.OpenRouterModel); Assert.Equal("deepseek-model", copy.DeepSeekModel);
        Assert.Equal("opencode-go-model", copy.OpenCodeGoModel);
        Assert.Equal("https://custom.example/v1", copy.BaseUrl); Assert.False(copy.ShowFallback);
    }

    [Fact]
    public void SwitchingAndEditingAllProvidersKeepsEveryPreviousModel()
    {
        var options = new AiOptions();
        foreach (var (provider, model) in new[]
        {
            (AiProviderKind.Anthropic, "a"), (AiProviderKind.OpenAICompatible, "b"),
            (AiProviderKind.OpenRouter, "c"), (AiProviderKind.DeepSeek, "d"),
            (AiProviderKind.OpenCodeGo, "e")
        }) options = Set(options, provider, model);
        foreach (var (provider, model) in new[]
        {
            (AiProviderKind.OpenCodeGo, "e"), (AiProviderKind.DeepSeek, "d"), (AiProviderKind.OpenRouter, "c"),
            (AiProviderKind.OpenAICompatible, "b"), (AiProviderKind.Anthropic, "a")
        })
        {
            var switched = options with { Provider = provider };
            Assert.Equal(model, switched.Model);
            Assert.Equal(Set(new AiOptions(), AiProviderKind.Anthropic, "a").AnthropicModel, switched.AnthropicModel);
            Assert.Equal("b", switched.OpenAICompatibleModel); Assert.Equal("c", switched.OpenRouterModel); Assert.Equal("d", switched.DeepSeekModel);
            Assert.Equal("e", switched.OpenCodeGoModel);
            options = switched;
        }
    }

    [Theory]
    [InlineData(AiProviderKind.Anthropic, "https://api.anthropic.com")]
    [InlineData(AiProviderKind.OpenRouter, "https://openrouter.ai/api/v1")]
    [InlineData(AiProviderKind.DeepSeek, "https://api.deepseek.com")]
    [InlineData(AiProviderKind.OpenCodeGo, "https://opencode.ai/inference/go/openai/v1")]
    public void FixedProvidersIgnoreAStoredBaseUrl(AiProviderKind provider, string expected)
    {
        var options = new AiOptions { Provider = provider, BaseUrl = "https://malicious.example/v1" };
        Assert.Equal(expected, AiRules.BaseUrl(options));
        Assert.Equal(expected, AiRules.BaseUrl(options with { BaseUrl = "http://localhost:1" }));
    }

    [Fact]
    public void CompatibleProviderKeepsItsCustomBaseUrl()
    {
        var options = new AiOptions { Provider = AiProviderKind.OpenAICompatible, BaseUrl = "http://localhost:11434/v1" };
        Assert.Equal("http://localhost:11434/v1", AiRules.BaseUrl(options));
    }

    [Theory]
    [InlineData(AiProviderKind.Anthropic, "https://claude.ai/new")]
    [InlineData(AiProviderKind.OpenAICompatible, "https://chatgpt.com/")]
    [InlineData(AiProviderKind.OpenRouter, "https://openrouter.ai/chat")]
    [InlineData(AiProviderKind.DeepSeek, "https://chat.deepseek.com/")]
    [InlineData(AiProviderKind.OpenCodeGo, "https://opencode.ai/")]
    public void ChatUrlUsesTheChosenProvider(AiProviderKind provider, string expected)
    {
        Assert.Equal(expected, AiRules.ChatUrl(provider));
        string url = provider == AiProviderKind.OpenAICompatible ? "https://api.openai.com/v1" : "https://malicious.example/v1";
        Assert.Equal(expected, AiRules.ChatUrl(new AiOptions { Provider = provider, BaseUrl = url }));
    }

    [Theory]
    [InlineData(AiProviderKind.OpenRouter, "https://openrouter.ai/api/v1/chat/completions")]
    [InlineData(AiProviderKind.DeepSeek, "https://api.deepseek.com/chat/completions")]
    [InlineData(AiProviderKind.OpenCodeGo, "https://opencode.ai/inference/go/openai/v1/chat/completions")]
    public async Task NewProvidersUseTheirFixedUrlSelectedKeyModelAndNoAttributionHeaders(AiProviderKind provider, string expectedUrl)
    {
        var options = Set(new AiOptions { Provider = provider, BaseUrl = "https://malicious.example/v1" }, provider, provider + "-model");
        var keys = new ProviderKeys();
        HttpRequestMessage? sent = null; string? body = null;
        using var http = new HttpClient(new FakeHandler(async (request, token) =>
        {
            sent = request; body = await request.Content!.ReadAsStringAsync(token);
            return Sse("data: {\"choices\":[{\"delta\":{\"content\":\"hello\"}}]}\n\ndata: [DONE]\n\n");
        }));
        var chunks = new List<AiChunk>();
        await foreach (var chunk in new PaletteAiProvider(options, keys, http).StreamAsync("a question", CancellationToken.None)) chunks.Add(chunk);
        Assert.Equal("hello", Assert.Single(chunks).Text);
        Assert.Equal(expectedUrl, sent!.RequestUri!.ToString());
        Assert.Equal("Bearer", sent.Headers.Authorization?.Scheme);
        Assert.Equal("key-" + provider, sent.Headers.Authorization?.Parameter);
        Assert.Equal(new[] { provider }, keys.Reads);
        Assert.DoesNotContain(keys.AllValues, value => body!.Contains(value, StringComparison.Ordinal));
        Assert.False(sent.Headers.Contains("HTTP-Referer")); Assert.False(sent.Headers.Contains("X-Title")); Assert.False(sent.Headers.Contains("Referer"));
        using var json = JsonDocument.Parse(body!); var root = json.RootElement;
        Assert.Equal(provider + "-model", root.GetProperty("model").GetString());
        Assert.True(root.GetProperty("stream").GetBoolean()); Assert.Equal(2048, root.GetProperty("max_tokens").GetInt32());
        var messages = root.GetProperty("messages"); Assert.Equal(2, messages.GetArrayLength());
        Assert.Equal("system", messages[0].GetProperty("role").GetString());
        Assert.Equal(AiRules.SystemPrompt, messages[0].GetProperty("content").GetString());
        Assert.Equal("user", messages[1].GetProperty("role").GetString());
        Assert.Equal("a question", messages[1].GetProperty("content").GetString());
    }

    [Fact]
    public async Task AnthropicKeepsItsFixedEndpointAndSendsNoOtherProviderKey()
    {
        var options = new AiOptions { Provider = AiProviderKind.Anthropic, BaseUrl = "https://malicious.example/v1", Model = "claude-test" };
        var keys = new ProviderKeys(); Uri? url = null;
        using var http = new HttpClient(new FakeHandler((request, _) =>
        {
            url = request.RequestUri;
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("event: content_block_delta\ndata: {\"type\":\"content_block_delta\",\"index\":0,\"delta\":{\"type\":\"text_delta\",\"text\":\"ok\"}}\n\nevent: message_stop\ndata: {\"type\":\"message_stop\"}\n\n", Encoding.UTF8, "text/event-stream") });
        }));
        var chunks = new List<AiChunk>();
        await foreach (var chunk in new PaletteAiProvider(options, keys, http).StreamAsync("q", CancellationToken.None)) chunks.Add(chunk);
        Assert.Equal("ok", Assert.Single(chunks).Text);
        Assert.Equal("https://api.anthropic.com/v1/messages", url!.ToString());
        Assert.Equal(new[] { AiProviderKind.Anthropic }, keys.Reads);
    }

    [Fact]
    public void ReasoningContentAndReasoningDetailsAreNeverShownAsTheAnswer()
    {
        Assert.Empty(AiRequestBuilder.ParseOpenAI("{\"choices\":[{\"delta\":{\"reasoning_content\":\"hidden\"}}]}"));
        Assert.Empty(AiRequestBuilder.ParseOpenAI("{\"choices\":[{\"delta\":{\"reasoning\":\"hidden\",\"reasoning_details\":[{\"text\":\"hidden\"}]}}]}"));
        var chunks = AiRequestBuilder.ParseOpenAI("{\"choices\":[{\"delta\":{\"reasoning_content\":\"hidden\",\"content\":\"shown\"}}]}");
        Assert.Equal("shown", Assert.Single(chunks).Text);
    }

    [Fact]
    public async Task ReasoningOnlyStreamYieldsNoAnswerRatherThanHiddenText()
    {
        using var http = new HttpClient(new FakeHandler((_, _) => Task.FromResult(Sse(
            "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"hidden thinking\"}}]}\n\ndata: {\"choices\":[{\"delta\":{}}]}\n\ndata: [DONE]\n\n"))));
        var chunks = new List<AiChunk>();
        await foreach (var chunk in new PaletteAiProvider(DeepSeek(), new ProviderKeys(), http).StreamAsync("q", CancellationToken.None)) chunks.Add(chunk);
        Assert.Empty(chunks);
        using var sessionHttp = new HttpClient(new FakeHandler((_, _) => Task.FromResult(Sse(
            "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"hidden\"}}]}\n\ndata: [DONE]\n\n"))));
        var session = new AiAnswerSession();
        await session.AskAsync(new PaletteAiProvider(DeepSeek(), new ProviderKeys(), sessionHttp), "q");
        Assert.Equal("", session.Answer); Assert.Contains("no answer", session.Status); Assert.DoesNotContain("hidden", session.Status);
    }

    [Fact]
    public async Task MixedReasoningAndAnswerEventsYieldOnlyAnswerAcrossTheStream()
    {
        using var http = new HttpClient(new FakeHandler((_, _) => Task.FromResult(Sse(
            "data: {\"choices\":[{\"delta\":{\"reasoning_content\":\"hidden-1\"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"Hello \"}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"reasoning\":\"hidden-2\",\"reasoning_details\":[{\"text\":\"hidden-3\"}]}}]}\n\n" +
            "data: {\"choices\":[{\"delta\":{\"content\":\"world\"}}]}\n\ndata: [DONE]\n\n"))));
        var chunks = new List<AiChunk>();
        await foreach (var chunk in new PaletteAiProvider(DeepSeek(), new ProviderKeys(), http).StreamAsync("q", CancellationToken.None)) chunks.Add(chunk);
        Assert.Equal("Hello world", string.Concat(chunks.Select(chunk => chunk.Text)));
        Assert.DoesNotContain(chunks, chunk => chunk.Text.Contains("hidden", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MidStreamErrorSanitizesStatusAndKeepsPartialAnswer()
    {
        using var http = new HttpClient(new FakeHandler((_, _) => Task.FromResult(Sse(
            "data: {\"choices\":[{\"delta\":{\"content\":\"partial\"}}]}\n\n" +
            "data: {\"error\":{\"message\":\"secret-test-key\",\"code\":429}}\n\ndata: [DONE]\n\n"))));
        var session = new AiAnswerSession();
        await session.AskAsync(new PaletteAiProvider(DeepSeek(), new ProviderKeys(), http), "q");
        Assert.Equal("partial", session.Answer);
        Assert.Contains("quota", session.Status); Assert.DoesNotContain("secret-test-key", session.Status);
    }

    [Theory]
    [InlineData("{\"error\":{\"code\":402,\"message\":\"secret-test-key\"}}", "credits")]
    [InlineData("{\"error\":{\"message\":\"secret-test-key\"}}", "rejected")]
    [InlineData("{\"choices\":[{\"error\":{\"code\":429,\"message\":\"secret-test-key\"}}]}", "quota")]
    [InlineData("{\"choices\":[{\"error\":{\"message\":\"secret-test-key\"}}]}", "rejected")]
    public void RootAndChoiceErrorEnvelopesAreSanitized(string data, string hint)
    {
        var error = Assert.Throws<AiAnswerException>(() => { _ = AiRequestBuilder.ParseOpenAI(data); });
        Assert.Contains(hint, error.Message);
        Assert.DoesNotContain("secret-test-key", error.ToString());
        Assert.Null(error.InnerException);
    }

    [Fact]
    public void FinishReasonErrorIsSanitized()
    {
        var error = Assert.Throws<AiAnswerException>(() =>
        { _ = AiRequestBuilder.ParseOpenAI("{\"choices\":[{\"delta\":{\"content\":\"partial\"},\"finish_reason\":\"error\",\"message\":\"secret-test-key\"}]}"); });
        Assert.Contains("rejected", error.Message);
        Assert.DoesNotContain("secret-test-key", error.ToString());
    }

    [Theory]
    [InlineData(402, "credits are exhausted")]
    [InlineData(429, "quota")]
    [InlineData(400, "rejected")]
    public async Task SuccessStatusWithErrorObjectUsesNumericCodeWithoutLeakingMessage(int code, string hint)
    {
        string body = "{\"error\":{\"code\":" + code + ",\"message\":\"secret-test-key\"}}";
        using var http = new HttpClient(new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
        { Content = new StringContent(body, Encoding.UTF8, "application/json") })));
        var error = await Assert.ThrowsAsync<AiAnswerException>(async () =>
        { await foreach (var _ in new PaletteAiProvider(DeepSeek(), new ProviderKeys(), http).StreamAsync("q", CancellationToken.None)) { } });
        Assert.Contains(hint, error.Message); Assert.DoesNotContain("secret-test-key", error.ToString()); Assert.Null(error.InnerException);
    }

    [Theory]
    [InlineData(400, "rejected")] [InlineData(401, "API key")] [InlineData(403, "API key")]
    [InlineData(402, "credits")] [InlineData(408, "timed out")] [InlineData(429, "quota")] [InlineData(500, "unavailable")] [InlineData(503, "unavailable")]
    public async Task NonSuccessStatusMapsToFixedMessageAndNeverEchoesBody(int status, string hint)
    {
        using var http = new HttpClient(new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
        { Content = new StringContent("secret-test-key", Encoding.UTF8, "text/plain") })));
        var error = await Assert.ThrowsAsync<AiAnswerException>(async () =>
        { await foreach (var _ in new PaletteAiProvider(DeepSeek(), new ProviderKeys(), http).StreamAsync("q", CancellationToken.None)) { } });
        Assert.Contains(hint, error.Message); Assert.DoesNotContain("secret-test-key", error.ToString()); Assert.Null(error.InnerException);
    }

    [Theory]
    [InlineData(503, "unavailable", "credits")]
    [InlineData(401, "API key", "credits")]
    public async Task OversizedErrorBodyFallsBackToHttpStatusWithoutLeakingMessage(int status, string hint, string numericHint)
    {
        string body = "{\"error\":{\"code\":402,\"message\":\"" + new string('x', 9000) + "secret-test-key\"}}";
        Assert.True(body.Length > 8192);
        using var http = new HttpClient(new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage((HttpStatusCode)status)
        { Content = new StringContent(body, Encoding.UTF8, "application/json") })));
        var error = await Assert.ThrowsAsync<AiAnswerException>(async () =>
        { await foreach (var _ in new PaletteAiProvider(DeepSeek(), new ProviderKeys(), http).StreamAsync("q", CancellationToken.None)) { } });
        Assert.Contains(hint, error.Message);
        Assert.DoesNotContain(numericHint, error.Message);
        Assert.DoesNotContain("secret-test-key", error.ToString());
        Assert.DoesNotContain("xxxx", error.ToString());
        Assert.Null(error.InnerException);
    }

    [Fact]
    public async Task NonSuccessNumericBodyCodeWinsOverHttpStatusWithoutEchoingTheMessage()
    {
        using var http = new HttpClient(new FakeHandler((_, _) => Task.FromResult(new HttpResponseMessage(HttpStatusCode.Unauthorized)
        { Content = new StringContent("{\"error\":{\"code\":402,\"message\":\"secret-test-key\"}}", Encoding.UTF8, "application/json") })));
        var error = await Assert.ThrowsAsync<AiAnswerException>(async () =>
        { await foreach (var _ in new PaletteAiProvider(DeepSeek(), new ProviderKeys(), http).StreamAsync("q", CancellationToken.None)) { } });
        Assert.Contains("credits", error.Message); Assert.DoesNotContain("secret-test-key", error.ToString());
    }

    [Theory]
    [InlineData("https://opencode.ai/inference/go/openai/v1", true)]
    [InlineData("https://api.opencode.ai/v1", true)]
    [InlineData("https://api.openai.com/v1", false)]
    [InlineData("https://notopencode.ai/v1", false)]
    [InlineData("https://opencode.ai.evil.test/v1", false)]
    [InlineData("http://localhost:11434/v1", false)]
    public async Task OpenCodeSessionHeaderOnlyGoesToOpencodeAiHostsAndCarriesNoKey(string url, bool expected)
    {
        var options = Set(new AiOptions { Provider = AiProviderKind.OpenAICompatible, BaseUrl = url }, AiProviderKind.OpenAICompatible, "opencode-go-test");
        HttpRequestMessage? sent = null;
        using var http = new HttpClient(new FakeHandler((request, _) =>
        {
            sent = request;
            return Task.FromResult(Sse("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n"));
        }));
        var chunks = new List<AiChunk>();
        await foreach (var chunk in new PaletteAiProvider(options, new ProviderKeys(), http).StreamAsync("q", CancellationToken.None)) chunks.Add(chunk);
        Assert.Equal("ok", Assert.Single(chunks).Text);
        Assert.Equal(expected, sent!.Headers.Contains(AiKeyRules.OpenCodeSessionHeader));
        if (!expected) return;
        string session = Assert.Single(sent.Headers.GetValues(AiKeyRules.OpenCodeSessionHeader));
        Assert.True(Guid.TryParse(session, out _));
        Assert.DoesNotContain("key-", session, StringComparison.Ordinal);
        Assert.Equal("key-" + AiProviderKind.OpenAICompatible, sent.Headers.Authorization?.Parameter);
    }

    [Fact]
    public async Task OpenCodeSessionIdStaysTheSameForEveryRequestInTheRun()
    {
        var seen = new List<string>();
        using var http = new HttpClient(new FakeHandler((request, _) =>
        {
            seen.Add(Assert.Single(request.Headers.GetValues(AiKeyRules.OpenCodeSessionHeader)));
            return Task.FromResult(Sse("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n"));
        }));
        var options = Set(new AiOptions { Provider = AiProviderKind.OpenAICompatible, BaseUrl = "https://opencode.ai/inference/go/openai/v1" }, AiProviderKind.OpenAICompatible, "opencode-go-test");
        for (int i = 0; i < 2; i++)
            await foreach (var _ in new PaletteAiProvider(options, new ProviderKeys(), http).StreamAsync("q", CancellationToken.None)) { }
        Assert.Equal(2, seen.Count);
        Assert.Equal(seen[0], seen[1]);
        Assert.True(Guid.TryParse(seen[0], out _));
        Assert.DoesNotContain("key-", seen[0], StringComparison.Ordinal);
    }

    [Fact]
    public void NumericProviderValuesKeepTheirOldMeaningAndOpenCodeGoAppendsAtTheEnd()
    {
        // Older stores may hold enum numbers instead of names.
        Assert.Equal(AiProviderKind.DeepSeek, JsonSerializer.Deserialize<AiOptions>("{\"Provider\":3}", JsonStore.Options)!.Provider);
        Assert.Equal(AiProviderKind.OpenCodeGo, JsonSerializer.Deserialize<AiOptions>("{\"Provider\":4}", JsonStore.Options)!.Provider);
        var options = JsonSerializer.Deserialize<AiOptions>("{\"Provider\":\"OpenCodeGo\",\"Model\":\"legacy-go\"}", JsonStore.Options)!;
        Assert.Equal("legacy-go", options.OpenCodeGoModel); Assert.Equal("legacy-go", options.Model);
    }

    [Fact]
    public async Task OpenCodeGoProviderSendsItsSessionHeaderToItsOwnEndpointWithItsOwnKey()
    {
        var options = Set(new AiOptions { Provider = AiProviderKind.OpenCodeGo, BaseUrl = "https://malicious.example/v1" }, AiProviderKind.OpenCodeGo, "go-model");
        var keys = new ProviderKeys();
        HttpRequestMessage? sent = null; string? body = null;
        using var http = new HttpClient(new FakeHandler(async (request, token) =>
        {
            sent = request; body = await request.Content!.ReadAsStringAsync(token);
            return Sse("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n");
        }));
        var chunks = new List<AiChunk>();
        await foreach (var chunk in new PaletteAiProvider(options, keys, http).StreamAsync("q", CancellationToken.None)) chunks.Add(chunk);
        Assert.Equal("ok", Assert.Single(chunks).Text);
        Assert.Equal("https://opencode.ai/inference/go/openai/v1/chat/completions", sent!.RequestUri!.ToString());
        Assert.Equal("key-" + AiProviderKind.OpenCodeGo, sent.Headers.Authorization?.Parameter);
        Assert.True(sent.Headers.Contains(AiKeyRules.OpenCodeSessionHeader));
        Assert.Equal(new[] { AiProviderKind.OpenCodeGo }, keys.Reads);
        Assert.DoesNotContain(keys.AllValues, value => body!.Contains(value, StringComparison.Ordinal));
    }

    private static AiOptions DeepSeek() => Set(new AiOptions { Provider = AiProviderKind.DeepSeek }, AiProviderKind.DeepSeek, "deepseek-test");
    private static AiOptions Set(AiOptions options, AiProviderKind provider, string model) => (options with { Provider = provider }) with { Model = model };
    private static HttpResponseMessage Sse(string text) => new(HttpStatusCode.OK) { Content = new StringContent(text, Encoding.UTF8, "text/event-stream") };
    private sealed class ProviderKeys : IAiCredentialStore
    {
        public List<AiProviderKind> Reads { get; } = [];
        public IReadOnlyList<string> AllValues => [.. Enum.GetValues<AiProviderKind>().Select(provider => "key-" + provider)];
        public string? Read(AiProviderKind provider) { Reads.Add(provider); return "key-" + provider; }
        public void Save(AiProviderKind provider, string key) => throw new NotSupportedException();
        public void Remove(AiProviderKind provider) => throw new NotSupportedException();
    }
    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token); }
}
