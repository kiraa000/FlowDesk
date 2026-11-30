using System.Runtime.CompilerServices;
using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteConversationTests
{
    [Fact] public void BothBuildersKeepSystemAndAlternatingHistoryBeforeCurrentQuestion()
    {
        AiTurn[] history = [new("first", "answer"), new("second", "reply")];
        using var json = JsonDocument.Parse(AiRequestBuilder.OpenAI(new(), "follow-up", history));
        var messages = json.RootElement.GetProperty("messages").EnumerateArray().ToArray();
        Assert.Equal(new[] { "system", "user", "assistant", "user", "assistant", "user" }, messages.Select(m => m.GetProperty("role").GetString()));
        Assert.Equal(AiRules.SystemPrompt, messages[0].GetProperty("content").GetString());
        Assert.Equal(new[] { "first", "answer", "second", "reply", "follow-up" }, messages.Skip(1).Select(m => m.GetProperty("content").GetString()));
        var anthropic = AiRequestBuilder.Anthropic(new(), "follow-up", history);
        Assert.Equal(5, anthropic.Messages.Count());
        Assert.Equal(AiRules.SystemPrompt, JsonSerializer.Deserialize<string>(anthropic.System!.ToString()));
    }

    [Fact] public void HistoryDropsWholeOldestTurnsForCountAndCharacterCaps()
    {
        var history = Enumerable.Range(0, 20).Select(i => new AiTurn("q" + i, "a" + i)).ToArray();
        var capped = AiRequestBuilder.History("current", history);
        Assert.Equal(10, capped.Count); Assert.Equal("q10", capped[0].Question); Assert.Equal("q19", capped[^1].Question);
        AiTurn[] large = [new("old", new string('a', 6000)), new("new", new string('a', 6000))];
        Assert.Equal("new", Assert.Single(AiRequestBuilder.History("current", large)).Question);
        Assert.Empty(AiRequestBuilder.History(new string('q', 12001), large));
        using var json = JsonDocument.Parse(AiRequestBuilder.OpenAI(new(), new string('q', 12001), large));
        Assert.Equal(12001, json.RootElement.GetProperty("messages")[1].GetProperty("content").GetString()!.Length);
        Assert.Empty(AiRequestBuilder.History("q", [new("q", "partial", "Cancelled"), new("q", "")]));
    }

    [Fact] public async Task SessionPassesCompletedTurnsAndCloseErasesAllContext()
    {
        var provider = new RecordingProvider(); var session = new AiAnswerSession();
        await session.AskAsync(provider, "first");
        await session.AskAsync(provider, "follow-up");
        Assert.Equal("first", Assert.Single(provider.History).Question);
        Assert.Equal("reply", Assert.Single(session.Turns).Answer);
        session.Close();
        Assert.Empty(session.Turns); Assert.Empty(session.Question); Assert.Empty(session.Answer);
        await session.AskAsync(provider, "new question"); Assert.Empty(provider.History);
    }

    [Fact] public async Task FailedTurnRemainsVisibleButIsNotSentAsSuccessfulContext()
    {
        var provider = new RecordingProvider(); var session = new AiAnswerSession();
        await session.AskAsync(provider, "good");
        provider.Fail = true; await session.AskAsync(provider, "bad");
        provider.Fail = false; await session.AskAsync(provider, "retry");
        Assert.Equal(2, session.Turns.Count); Assert.Contains("unavailable", session.Turns[1].Status);
        Assert.Equal("good", Assert.Single(provider.History).Question);
    }

    [Fact] public async Task CancelledLateStreamCannotAddContextOrChangeNewTurn()
    {
        var provider = new LateProvider(); var session = new AiAnswerSession();
        Task old = session.AskAsync(provider, "old"); session.Cancel();
        var next = new RecordingProvider(); await session.AskAsync(next, "next");
        Assert.Empty(next.History);
        provider.Ready.SetResult(); await old;
        Assert.Equal("reply", session.Answer); Assert.Equal("next", session.Question);
        Assert.Equal("Cancelled", Assert.Single(session.Turns).Status);
    }

    private sealed class RecordingProvider : IAiAnswerProvider
    {
        public IReadOnlyList<AiTurn> History = [];
        public bool Fail;
        public IAsyncEnumerable<AiChunk> StreamAsync(string question, CancellationToken token) => StreamAsync(question, [], token);
        public async IAsyncEnumerable<AiChunk> StreamAsync(string question, IReadOnlyList<AiTurn> history, [EnumeratorCancellation] CancellationToken token)
        { History = history; await Task.Yield(); if (Fail) throw new AiAnswerException("Provider unavailable"); yield return new("reply"); }
    }
    private sealed class LateProvider : IAiAnswerProvider
    {
        public TaskCompletionSource Ready = new(TaskCreationOptions.RunContinuationsAsynchronously);
        public async IAsyncEnumerable<AiChunk> StreamAsync(string question, [EnumeratorCancellation] CancellationToken token)
        { await Ready.Task; yield return new("late"); }
    }
}
