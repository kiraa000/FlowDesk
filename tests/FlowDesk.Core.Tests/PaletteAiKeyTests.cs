using System.Net;
using System.Text;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteAiKeyTests
{
    private static AiOptions Remote() => new() { Provider = AiProviderKind.OpenAICompatible, BaseUrl = "https://api.openai.com/v1", Model = "test-model" };
    private static AiOptions Local() => Remote() with { BaseUrl = "http://localhost:11434/v1" };

    [Theory]
    [InlineData("typed-key", "saved-key", "typed-key")]
    [InlineData("  typed-key  ", "saved-key", "typed-key")]
    [InlineData(null, "saved-key", "saved-key")]
    [InlineData("   \t  ", "saved-key", "saved-key")]
    public void TypedKeyWinsOverSavedKeyAndWhitespaceOnlyIsEmpty(string? typed, string? saved, string expected)
    {
        var choice = AiKeyRules.Choose(typed, saved, Remote());
        Assert.True(choice.IsUsable);
        Assert.Equal(expected, choice.Key);
        Assert.Equal(typed is not null && typed.Trim().Length > 0, choice.FromTypedKey);
        Assert.DoesNotContain(expected, choice.ToString(), StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    public void EmptyBoxAndNoSavedKeyAsksForAKeyInsteadOfAGenericError(string? typed)
    {
        var choice = AiKeyRules.Choose(typed, null, Remote());
        Assert.False(choice.IsUsable);
        Assert.Equal(AiKeyRules.MissingKeyMessage, choice.Message);
        Assert.Equal("", choice.Key);
        Assert.False(choice.FromTypedKey);
    }

    [Fact]
    public void EmptyKeyStaysUsableForALocalEndpoint()
    {
        var choice = AiKeyRules.Choose("", null, Local());
        Assert.True(choice.IsUsable);
        Assert.Equal("", choice.Key);
    }

    [Theory]
    [InlineData("typed\nkey")]
    [InlineData("typed key with more than 1280 characters ")]
    public void MalformedTypedKeyIsRejectedInsteadOfFallingBackToTheSavedKey(string typed)
    {
        if (typed.Length < 100) typed += new string('x', AiKeyRules.MaxKeyLength);
        var choice = AiKeyRules.Choose(typed, "saved-key", Remote());
        Assert.False(choice.IsUsable);
        Assert.Equal(AiKeyRules.InvalidKeyMessage, choice.Message);
        Assert.Equal("", choice.Key);
        Assert.True(choice.FromTypedKey);
    }

    [Fact]
    public async Task TypedKeyIsSentWithoutReadingTheSavedKey()
    {
        var keys = new ExplodingKeys();
        string? sentKey = null;
        using var http = new HttpClient(new FakeHandler(async (request, token) =>
        {
            sentKey = request.Headers.Authorization?.Parameter;
            await Task.CompletedTask;
            return new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream") };
        }));
        var chunks = new List<AiChunk>();
        await foreach (var chunk in new PaletteAiProvider(Remote(), keys, http, "typed-key").StreamAsync("q", CancellationToken.None)) chunks.Add(chunk);
        Assert.Equal("ok", Assert.Single(chunks).Text);
        Assert.Equal("typed-key", sentKey);
        Assert.Equal(0, keys.Reads);
    }

    [Theory]
    [InlineData("https://opencode.ai/inference/go/openai/v1", true)]
    [InlineData("https://api.opencode.ai/v1", true)]
    [InlineData("https://OPENCODE.AI/v1", true)]
    [InlineData("https://opencode.ai.example/v1", false)]
    [InlineData("https://notopencode.ai/v1", false)]
    [InlineData("https://api.openai.com/v1", false)]
    [InlineData("not a url", false)]
    public void OnlyOpencodeAiHostsUseTheOpenCodeSession(string url, bool expected) =>
        Assert.Equal(expected, AiKeyRules.UsesOpenCodeSession(url));

    private sealed class ExplodingKeys : IAiCredentialStore
    {
        public int Reads;
        public string? Read(AiProviderKind provider) { Reads++; throw new InvalidOperationException("must not read the saved key"); }
        public void Save(AiProviderKind provider, string key) => throw new NotSupportedException();
        public void Remove(AiProviderKind provider) => throw new NotSupportedException();
    }
    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token); }
}
