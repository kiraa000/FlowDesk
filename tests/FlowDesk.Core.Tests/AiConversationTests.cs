using System.Runtime.CompilerServices;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiConversationTests
{
    [Fact] public void FiltersQuestionsAnswersAndNamesAndTrimsTitle()
    {
        var chat = new AiConversation(Guid.NewGuid(), DateTimeOffset.UtcNow, "provider", "model", [new(" First\nquestion ", "An ANSWER", ["chart.png"])]);
        Assert.Equal("First question", chat.Title);
        Assert.True(chat.Matches("first")); Assert.True(chat.Matches("answer")); Assert.True(chat.Matches("CHART")); Assert.True(chat.Matches("")); Assert.False(chat.Matches("missing"));
        Assert.Contains("## You", chat.Markdown()); Assert.Contains("## Assistant", chat.Markdown()); Assert.Contains("chart.png", chat.Markdown());
        Assert.Equal("Just now", chat.Age(DateTimeOffset.UtcNow));
        Assert.Equal(80, (chat with { Turns = [new(new string('a', 100), "answer", [])] }).Title.Length);
    }
    [Fact] public async Task ReopeningNeverSendsAndFollowupHasBudgetedContextOnly()
    {
        var session = new AiAnswerSession(); var fake = new Provider();
        session.Restore([new("First", "Reply", AttachmentNote: "[image: chart.png was attached earlier]")]);
        Assert.True(session.Visible); Assert.False(session.Streaming); Assert.Equal(0, fake.Calls);
        await session.AskAsync(fake, "Follow up");
        Assert.Equal(1, fake.Calls); Assert.Single(fake.History);
        Assert.Contains("chart.png", AiRequestBuilder.History("Follow up", fake.History)[0].Question);
        Assert.Equal(2, session.Snapshot().Length);
        session.Close(); Assert.Empty(session.Snapshot()); Assert.Equal("", session.AttachmentNote);
    }
    [Fact] public void StoredTurnsHaveOnlyNamesNotPathsOrBytes()
    {
        var turn = new AiTurn("Explain", "Reply", AttachmentNote: "[image: chart.png was attached earlier]\n[text: notes.txt was attached earlier]");
        var stored = AiConversationTurn.FromTurn(turn);
        Assert.Equal(new[] { "chart.png", "notes.txt" }, stored.AttachmentNames);
        Assert.Contains("chart.png", stored.ToTurn().ContextQuestion);
    }
    [Fact] public async Task LongConversationIsRetainedWhileWireContextStaysBounded()
    {
        var session = new AiAnswerSession(); var provider = new Provider();
        for (int i = 0; i < 15; i++) await session.AskAsync(provider, "Question " + i);
        var snapshot = session.Snapshot(); Assert.Equal(15, snapshot.Length);
        Assert.Equal(10, AiRequestBuilder.History("Next", snapshot).Count);
        var reopened = new AiAnswerSession(); reopened.Restore(snapshot); Assert.Equal(15, reopened.Snapshot().Length);
    }
    private sealed class Provider : IAiAnswerProvider
    {
        public int Calls;
        public IReadOnlyList<AiTurn> History = [];
        public IAsyncEnumerable<AiChunk> StreamAsync(string question, CancellationToken token) => StreamAsync(question, [], token);
        public async IAsyncEnumerable<AiChunk> StreamAsync(string question, IReadOnlyList<AiTurn> history, [EnumeratorCancellation] CancellationToken token)
        { Calls++; History = history; await Task.Yield(); yield return new("Next answer"); }
    }
}
