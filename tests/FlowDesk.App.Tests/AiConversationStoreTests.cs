using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public sealed class AiConversationStoreTests : IDisposable
{
    private readonly string folder = Path.Combine(TestPaths.Root, "ai-history-" + Guid.NewGuid().ToString("N"));
    private string SavedPath => Path.Combine(folder, "ai-conversations.dpapi");
    private static readonly DateTimeOffset Now = new(2026, 12, 1, 12, 0, 0, TimeSpan.Zero);
    private static AiConversation Chat(int minute = 0) => new(Guid.NewGuid(), Now.AddMinutes(minute), "Anthropic", "model", [new("Sentinel question", "Sentinel answer", ["chart.png"])]);
    [Fact] public async Task RoundTripEncryptedWithOnlyAttachmentNames()
    {
        var store = new EncryptedAiConversationStore(folder);
        var chat = Chat() with { Turns = [new("Sentinel question", "Sentinel answer", ["private/folder/chart.png"])] };
        await store.SaveAsync(chat);
        byte[] encrypted = await File.ReadAllBytesAsync(SavedPath);
        Assert.True(encrypted.AsSpan().IndexOf(Encoding.UTF8.GetBytes("Sentinel")) < 0);
        var saved = Assert.Single(await new EncryptedAiConversationStore(folder).ReadAsync());
        Assert.Equal(chat.Id, saved.Id); Assert.Equal(chat.UpdatedAt, saved.UpdatedAt);
        Assert.Equal(chat.Provider, saved.Provider); Assert.Equal(chat.Model, saved.Model);
        Assert.Equal("Sentinel question", saved.Turns[0].Question); Assert.Equal("Sentinel answer", saved.Turns[0].Answer);
        Assert.Equal(["chart.png"], saved.Turns[0].AttachmentNames);
        Assert.False(File.Exists(SavedPath + ".tmp"));
    }
    [Fact] public async Task CapDropsOldestAndUpdatingKeepsIdentity()
    {
        var store = new EncryptedAiConversationStore(folder);
        for (int i = 0; i < 103; i++) await store.SaveAsync(Chat(i));
        var saved = await store.ReadAsync();
        Assert.Equal(100, saved.Length); Assert.Equal(Now.AddMinutes(3), saved[^1].UpdatedAt);
        await store.SaveAsync(saved[^1] with { UpdatedAt = Now.AddMinutes(104) });
        Assert.Equal(100, (await store.ReadAsync()).Length);
        Assert.Equal(saved[^1].Id, (await store.ReadAsync())[0].Id);
        await store.SaveAsync(saved[^1]); // A late save of an older revision cannot replace the updated chat.
        Assert.Equal(Now.AddMinutes(104), (await store.ReadAsync())[0].UpdatedAt);
    }
    [Fact] public async Task CorruptAndUndecryptableStartEmptyAndKeepBadCopy()
    {
        Directory.CreateDirectory(folder);
        byte[] bad = [1, 2, 3, 4]; await File.WriteAllBytesAsync(SavedPath, bad);
        Assert.Empty(await new EncryptedAiConversationStore(folder).ReadAsync());
        Assert.Equal(bad, await File.ReadAllBytesAsync(SavedPath + ".bad"));
        byte[] malformed = EncryptedClipboardStore.Transform(Encoding.UTF8.GetBytes("not json"), true);
        await File.WriteAllBytesAsync(SavedPath, malformed);
        Assert.Empty(await new EncryptedAiConversationStore(folder).ReadAsync());
        Assert.Equal(malformed, await File.ReadAllBytesAsync(SavedPath + ".bad"));
        await File.WriteAllBytesAsync(SavedPath, EncryptedClipboardStore.Transform(Encoding.UTF8.GetBytes("[null]"), true));
        Assert.Empty(await new EncryptedAiConversationStore(folder).ReadAsync());
    }
    [Fact] public async Task OffStopsWritesButKeepsReadableHistoryAndClearDeletesIt()
    {
        var store = new EncryptedAiConversationStore(folder);
        store.Configure(false); await store.SaveAsync(Chat()); Assert.False(File.Exists(SavedPath));
        store.Configure(true); await store.SaveAsync(Chat());
        byte[] before = await File.ReadAllBytesAsync(SavedPath);
        store.Configure(false); await store.SaveAsync(Chat(1));
        Assert.Equal(before, await File.ReadAllBytesAsync(SavedPath));
        Assert.Single(await store.ReadAsync());
        await store.ClearAsync(); Assert.Empty(await store.ReadAsync()); Assert.False(File.Exists(SavedPath));
    }
    [Fact] public async Task ClearInvalidatesQueuedSavesAndDeletePersists()
    {
        var store = new EncryptedAiConversationStore(folder);
        var pending = Enumerable.Range(0, 20).Select(i => store.SaveAsync(Chat(i))).ToArray();
        await store.ClearAsync(); await Task.WhenAll(pending);
        Assert.Empty(await store.ReadAsync()); Assert.False(File.Exists(SavedPath));
        var chat = Chat(); await store.SaveAsync(chat); await store.DeleteAsync(chat.Id);
        Assert.Empty(await new EncryptedAiConversationStore(folder).ReadAsync());
        var queued = Enumerable.Range(0, 20).Select(_ => store.SaveAsync(chat)).ToArray();
        await store.DeleteAsync(chat.Id); await Task.WhenAll(queued);
        Assert.Empty(await new EncryptedAiConversationStore(folder).ReadAsync());
    }
    [Fact] public void SettingDefaultsOnPersistsButNeverTravels()
    {
        Assert.True(JsonSerializer.Deserialize<AiOptions>("{}")!.SaveConversations);
        var settings = new AppSettings { Ai = new() { SaveConversations = false } };
        Assert.False(JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(settings))!.Ai.SaveConversations);
        string exported = SettingsTransfer.Export(new(), settings, new(), "test");
        Assert.DoesNotContain("SaveConversations", exported); Assert.DoesNotContain("Sentinel", exported);
        Assert.DoesNotContain("ai-conversations", exported); Assert.DoesNotContain("Turns", exported);
        var parsed = SettingsTransfer.Parse(Encoding.UTF8.GetBytes(exported));
        Assert.True(SettingsTransfer.Merge(new(), new(), parsed, new()).Settings.Ai.SaveConversations);
        var old = JsonNode.Parse(exported)!; old["sections"]!["settings"]!["Ai"]!["SaveConversations"] = true;
        var oldParsed = SettingsTransfer.Parse(Encoding.UTF8.GetBytes(old.ToJsonString()));
        Assert.False(SettingsTransfer.Merge(new(), settings, oldParsed, new()).Settings.Ai.SaveConversations);
    }
    [Fact] public async Task LongDisplayQuestionIsTruncatedWithoutRejectingConversation()
    {
        var chat = Chat() with { Turns = [new(new string('q', 24000), "answer", [], new string('q', 24000))] };
        await new EncryptedAiConversationStore(folder).SaveAsync(chat);
        var saved = Assert.Single(await new EncryptedAiConversationStore(folder).ReadAsync());
        Assert.Equal(1000, saved.Turns[0].DisplayQuestion!.Length);
        Assert.Equal(24000, saved.Turns[0].Question.Length);
    }
    [Fact] public async Task InvalidRecordDoesNotHideGoodRecordsOrOverwriteBadBackup()
    {
        Directory.CreateDirectory(folder);
        var good = Chat();
        string json = "[null," + JsonSerializer.Serialize(good) + ",{\"Id\":42}]";
        var original = EncryptedClipboardStore.Transform(Encoding.UTF8.GetBytes(json), true);
        await File.WriteAllBytesAsync(SavedPath, original);
        var store = new EncryptedAiConversationStore(folder);
        Assert.Equal(good.Id, Assert.Single(await store.ReadAsync()).Id);
        await store.SaveAsync(Chat(1));
        Assert.Equal(2, (await new EncryptedAiConversationStore(folder).ReadAsync()).Length);
        Assert.Equal(original, await File.ReadAllBytesAsync(SavedPath + ".bad"));
    }
    [Fact] public async Task FailedLoadBlocksWritesUntilExplicitClear()
    {
        Directory.CreateDirectory(folder);
        byte[] bad = [1, 2, 3]; await File.WriteAllBytesAsync(SavedPath, bad);
        var store = new EncryptedAiConversationStore(folder);
        Assert.Empty(await store.ReadAsync());
        await Assert.ThrowsAsync<IOException>(() => store.SaveAsync(Chat()));
        Assert.Equal(bad, await File.ReadAllBytesAsync(SavedPath));
        await store.ClearAsync(); await store.SaveAsync(Chat());
        Assert.Single(await store.ReadAsync());
    }
    [Fact] public void NullAiCommandsImportDoesNotThrow()
    {
        var exported = JsonNode.Parse(SettingsTransfer.Export(new(), new(), new(), "test"))!;
        exported["sections"]!["settings"]!["AiCommands"] = null;
        var parsed = SettingsTransfer.Parse(Encoding.UTF8.GetBytes(exported.ToJsonString()));
        Assert.NotNull(SettingsTransfer.Merge(new(), new(), parsed, new()).Settings.AiCommands);
    }
    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}
