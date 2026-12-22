using System.Net;
using System.Text;
using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiAgentInstructionsTests : IDisposable
{
    private readonly string folder = Path.Combine(Path.GetTempPath(), "flowdesk-agent-tests-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(folder, true); } catch (DirectoryNotFoundException) { }
    }

    private void WriteAgent(string text, Encoding? encoding = null)
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(AiAgentInstructions.FilePath(folder), text, encoding ?? new UTF8Encoding(false));
    }

    [Fact]
    public void TheFileIsAgentMdInTheDataFolder()
    {
        Assert.Equal(Path.Combine(folder, "agent.md"), AiAgentInstructions.FilePath(folder));
    }

    [Fact]
    public void MissingFileGivesNoInstructions()
    {
        Assert.Equal("", AiAgentInstructions.Read(folder));
    }

    [Fact]
    public void LineEndingsBomAndControlCharactersAreNormalizedSoTheBytesStayStable()
    {
        WriteAgent("# Agent\r\n\r\nBe brief.\u0007\r\n", new UTF8Encoding(true));
        string first = AiAgentInstructions.Read(folder);
        WriteAgent("# Agent\n\nBe brief.\n");
        Assert.Equal("# Agent\n\nBe brief.", first);
        Assert.Equal(first, AiAgentInstructions.Read(folder));
    }

    [Fact]
    public void LongFilesAreCutAtTheCap()
    {
        WriteAgent(new string('a', AiAgentInstructions.MaxChars + 500));
        Assert.Equal(AiAgentInstructions.MaxChars, AiAgentInstructions.Read(folder).Length);
    }

    [Fact]
    public void ComposePutsInstructionsFirstAndKeepsThePromptUnchangedWithoutThem()
    {
        Assert.Equal(AiRules.SystemPrompt, AiAgentInstructions.Compose("", AiRules.SystemPrompt));
        Assert.Equal("Be brief.\n\n" + AiRules.SystemPrompt, AiAgentInstructions.Compose("Be brief.", AiRules.SystemPrompt));
    }

    [Fact]
    public void SnapshotReadsTheFileOnceForTheWholeChat()
    {
        WriteAgent("first");
        var snapshot = AiAgentInstructionSnapshot.ForFile(folder);
        Assert.Equal("first", snapshot.Value);
        WriteAgent("second");
        Assert.Equal("first", snapshot.Value);
        Assert.Equal("second", AiAgentInstructionSnapshot.ForFile(folder).Value);
    }

    [Fact]
    public void SnapshotSwallowsLoadFailures()
    {
        Assert.Equal("", new AiAgentInstructionSnapshot(() => throw new IOException("locked")).Value);
    }

    [Fact]
    public void BuildersPutTheAgentFirstInEveryFormat()
    {
        var today = new DateTimeOffset(2026, 12, 20, 12, 0, 0, TimeSpan.Zero);
        var deepSeek = new AiOptions(provider: AiProviderKind.DeepSeek);
        using (var json = JsonDocument.Parse(AiRequestBuilder.OpenAI(deepSeek, "q", [], webSearch: true, today: today, agent: "Agent text.")))
        {
            string system = json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
            Assert.StartsWith("Agent text.\n\n" + AiRules.SystemPrompt, system);
            Assert.EndsWith("Today is 2026-12-20.", system);
        }
        var openAi = new AiOptions(provider: AiProviderKind.OpenAICompatible, baseUrl: "https://api.openai.com/v1");
        using (var json = JsonDocument.Parse(AiRequestBuilder.OpenAIResponses(openAi, "q", [], today, agent: "Agent text.")))
            Assert.StartsWith("Agent text.\n\n", json.RootElement.GetProperty("instructions").GetString());
        var anthropic = new AiOptions(provider: AiProviderKind.Anthropic);
        Assert.Equal("Agent text.\n\n" + AiRules.SystemPrompt,
            JsonSerializer.Deserialize<string>(AiRequestBuilder.Anthropic(anthropic, "q", [], agent: "Agent text.").System!.ToString()));
        Assert.Equal(AiRequestBuilder.OpenAI(deepSeek, "q", []), AiRequestBuilder.OpenAI(deepSeek, "q", [], agent: ""));
    }

    [Fact]
    public async Task ChatRequestsCarryTheSameAgentBytesOnEveryTurn()
    {
        WriteAgent("Answer like a pirate.");
        var options = new AiOptions(provider: AiProviderKind.DeepSeek) { SearchWeb = false };
        var bodies = new List<string>();
        using var http = new HttpClient(new FakeHandler(async (request, token) =>
        {
            bodies.Add(await request.Content!.ReadAsStringAsync(token));
            return new HttpResponseMessage(HttpStatusCode.OK)
            { Content = new StringContent("data: {\"choices\":[{\"delta\":{\"content\":\"ok\"}}]}\n\ndata: [DONE]\n\n", Encoding.UTF8, "text/event-stream") };
        }));
        var snapshot = AiAgentInstructionSnapshot.ForFile(folder);
        var chat = new PaletteAiProvider(options, new Keys(), http, webSearch: true, agentInstructions: snapshot);
        await Drain(chat.StreamAsync("one", [], CancellationToken.None));
        WriteAgent("Changed mid-chat.");
        await Drain(chat.WithAttachments([]).StreamAsync("two", [new AiTurn("one", "ok")], CancellationToken.None));
        // An action or text request with the same snapshot never gets the agent text.
        await Drain(new PaletteAiProvider(options, new Keys(), http, agentInstructions: snapshot).StreamAsync("three", [], CancellationToken.None));

        string System(string body)
        {
            using var json = JsonDocument.Parse(body);
            return json.RootElement.GetProperty("messages")[0].GetProperty("content").GetString()!;
        }
        Assert.Equal(3, bodies.Count);
        Assert.Equal("Answer like a pirate.\n\n" + AiRules.SystemPrompt, System(bodies[0]));
        Assert.Equal(System(bodies[0]), System(bodies[1]));
        Assert.Equal(AiRules.SystemPrompt, System(bodies[2]));
    }

    private static async Task Drain(IAsyncEnumerable<AiChunk> chunks)
    {
        await foreach (var _ in chunks) { }
    }
    private sealed class Keys : IAiCredentialStore
    {
        public string? Read(AiProviderKind provider) => "test-only";
        public void Save(AiProviderKind provider, string key) => throw new NotSupportedException();
        public void Remove(AiProviderKind provider) => throw new NotSupportedException();
    }
    private sealed class FakeHandler(Func<HttpRequestMessage, CancellationToken, Task<HttpResponseMessage>> send) : HttpMessageHandler
    { protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) => send(request, token); }
}
