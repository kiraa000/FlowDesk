using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiAttachmentTransportTests
{
    [Theory]
    [InlineData(AiProviderKind.Anthropic, "claude-sonnet-4-6", "image", false)]
    [InlineData(AiProviderKind.OpenAICompatible, "gpt-4.1-mini", "image_url", false)]
    [InlineData(AiProviderKind.OpenRouter, "openai/gpt-4.1-mini", "image_url", false)]
    [InlineData(AiProviderKind.OpenCodeGo, "gpt-5", "image_url", false)]
    [InlineData(AiProviderKind.OpenAICompatible, "gpt-4.1-mini", "input_file", true)]
    [InlineData(AiProviderKind.Anthropic, "claude-sonnet-4-6", "document", true)]
    public async Task ActualTransportSendsProviderSpecificShapeOnlyOnEnumeration(AiProviderKind kind, string model, string expectedType, bool pdf)
    {
        var handler = new Handler(); using var http = new HttpClient(handler);
        var source = new Source();
        var provider = new PaletteAiProvider(new(provider: kind, model: model, searchWeb: false), new Keys(), http,
            attachments: [new("private/folder/" + (pdf ? "report.pdf" : "chart.png"), 3, source)]);
        var stream = provider.StreamAsync("Explain", [new("Earlier", "Answer")], default);
        Assert.Equal(0, source.Reads); Assert.Null(handler.Body);
        await foreach (var _ in stream) { }
        Assert.Equal(1, source.Reads); Assert.NotNull(handler.Body); Assert.DoesNotContain("private", handler.Body);
        var root = JsonNode.Parse(handler.Body)!;
        bool responses = kind == AiProviderKind.OpenAICompatible && pdf;
        var messages = root[responses ? "input" : "messages"]!.AsArray();
        Assert.Equal(expectedType, messages[^1]!["content"]![1]!["type"]!.GetValue<string>());
        if (responses) { Assert.EndsWith("/responses", handler.Url); Assert.Null(root["tools"]); Assert.False(root["store"]!.GetValue<bool>()); }
        else Assert.EndsWith(kind == AiProviderKind.Anthropic ? "/v1/messages" : "/chat/completions", handler.Url);
        Assert.DoesNotContain("base64", messages[responses || kind == AiProviderKind.Anthropic ? 0 : 1]!.ToJsonString());
    }
    [Theory]
    [InlineData(AiProviderKind.DeepSeek)]
    [InlineData(AiProviderKind.OpenCodeGo)]
    public async Task UnsupportedProviderNeverReadsOrSends(AiProviderKind kind)
    {
        var handler = new Handler(); using var http = new HttpClient(handler); var source = new Source();
        var provider = new PaletteAiProvider(new(provider: kind), new Keys(), http, attachments: [new("chart.png", 3, source)]);
        await Assert.ThrowsAsync<AiAnswerException>(async () => { await foreach (var _ in provider.StreamAsync("Explain", default)) { } });
        Assert.Equal(0, source.Reads); Assert.Null(handler.Body);
    }
    private sealed class Handler : HttpMessageHandler
    {
        public string? Body, Url;
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Body = await request.Content!.ReadAsStringAsync(token); Url = request.RequestUri!.AbsoluteUri;
            Assert.Equal(Encoding.UTF8.GetByteCount(Body), request.Content.Headers.ContentLength);
            return new(HttpStatusCode.OK) { Content = new StringContent("", Encoding.UTF8, "text/event-stream") };
        }
    }
    private sealed class Source : IAiAttachmentSource
    {
        public int Reads;
        public Task<byte[]> ReadAsync(int maximumBytes, CancellationToken token) { Reads++; return Task.FromResult<byte[]>([1, 2, 3]); }
        public Task<byte[]> ResizeImageAsync(byte[] bytes, CancellationToken token) => Task.FromResult(bytes);
    }
    private sealed class Keys : IAiCredentialStore
    {
        public string? Read(AiProviderKind provider) => "test-key";
        public void Save(AiProviderKind provider, string key) { }
        public void Remove(AiProviderKind provider) { }
    }
}
