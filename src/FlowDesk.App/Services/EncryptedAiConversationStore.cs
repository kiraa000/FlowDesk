using System.Security.Cryptography;
using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>Separate from transferable settings. All disk writes, including staging, are CurrentUser DPAPI ciphertext.
/// Epochs invalidate pending saves on opt-out or Clear all. Opt-out deliberately keeps the existing file.</summary>
internal sealed class EncryptedAiConversationStore(string folder)
{
    public const int MaxConversations = 100;
    private const int MaxBytes = 96 * 1024 * 1024;
    private readonly object gate = new();
    private readonly string path = Path.Combine(folder, "ai-conversations.dpapi");
    private bool enabled = true, loaded, purgePending;
    private long epoch;
    private AiConversation[] entries = [];
    private Task pending = Task.CompletedTask;
    private Task Enqueue(Action action)
    {
        lock (gate) return pending = pending.ContinueWith(_ => action(), CancellationToken.None,
            TaskContinuationOptions.None, TaskScheduler.Default);
    }
    public void Configure(bool value) { lock (gate) { if (enabled == value) return; enabled = value; epoch++; } }
    public async Task<AiConversation[]> ReadAsync()
    {
        AiConversation[] result = [];
        await Enqueue(() => { Load(); result = entries.ToArray(); }).ConfigureAwait(false);
        return result;
    }
    public Task SaveAsync(AiConversation conversation)
    {
        long expected;
        lock (gate) { if (!enabled) return Task.CompletedTask; expected = epoch; }
        return Enqueue(() =>
        {
                lock (gate) { if (!enabled || epoch != expected) return; }
                Load();
                var safe = Sanitize(conversation);
                if (entries.Any(c => c.Id == safe.Id && c.UpdatedAt > safe.UpdatedAt)) return;
                var next = entries.Where(c => c.Id != safe.Id).Append(safe).OrderByDescending(c => c.UpdatedAt).Take(MaxConversations).ToArray();
                lock (gate) { if (!enabled || epoch != expected) return; }
                if (Write(next, expected)) entries = next;
        });
    }
    public Task DeleteAsync(Guid id)
    {
        return Enqueue(() => { Load(); var next = entries.Where(c => c.Id != id).ToArray(); Write(next); entries = next; });
    }
    public Task ClearAsync()
    {
        lock (gate) { epoch++; }
        return Enqueue(() => { entries = []; loaded = true; loadFailed = false; purgePending = true; Purge(); });
    }
    private static AiConversation Sanitize(AiConversation c)
    {
        if (c is null || c.Id == Guid.Empty || c.Provider is null || c.Model is null || c.Turns is not { Length: > 0 } ||
            c.Provider.Length > 100 || c.Model.Length > 200 || c.Turns.Any(t => t is null || t.Question is null || t.Answer is null ||
                t.Question.Length > 32000 || t.Answer.Length > 65000 ||
                t.AttachmentNames is null || t.AttachmentNames.Length > 5 ||
                t.AttachmentNames.Any(n => n is null || n.Length > 1024))) throw new JsonException();
        return c with { Turns = c.Turns.Select(t => t with { DisplayQuestion = t.DisplayQuestion is { Length: > 1000 } display ? display[..1000] : t.DisplayQuestion,
            AttachmentNames = t.AttachmentNames.Select(AiAttachments.FileName).ToArray() }).ToArray() };
    }
    private bool loadFailed;
    private void Load()
    {
        if (loaded) return;
        loaded = true;
        if (!File.Exists(path)) return;
        byte[] plain = [];
        try
        {
            if (new FileInfo(path).Length > MaxBytes) throw new JsonException();
            plain = EncryptedClipboardStore.Transform(File.ReadAllBytes(path), false, MaxBytes);
            using var document = JsonDocument.Parse(plain, new JsonDocumentOptions { MaxDepth = 10 });
            if (document.RootElement.ValueKind != JsonValueKind.Array) throw new JsonException();
            var good = new List<AiConversation>();
            bool rejected = false;
            foreach (var row in document.RootElement.EnumerateArray())
            {
                try { good.Add(Sanitize(row.Deserialize<AiConversation>()!)); }
                catch (Exception ex) when (ex is JsonException or ArgumentException) { rejected = true; }
            }
            if (rejected)
                try { File.Copy(path, path + ".bad", overwrite: true); }
                catch (Exception backup) when (backup is IOException or UnauthorizedAccessException) { }
            entries = good.OrderByDescending(c => c.UpdatedAt).DistinctBy(c => c.Id).Take(MaxConversations).ToArray();
            loadFailed = rejected && entries.Length == 0;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or CryptographicException or JsonException or ArgumentException)
        {
            entries = [];
            loadFailed = true;
            try { File.Copy(path, path + ".bad", overwrite: true); } catch (Exception backup) when (backup is IOException or UnauthorizedAccessException) { }
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    private bool Write(AiConversation[] snapshot, long? expected = null)
    {
        if (loadFailed) throw new IOException("Conversation history could not be loaded. Clear history explicitly before saving new conversations.");
        Purge();
        byte[] plain = JsonSerializer.SerializeToUtf8Bytes(snapshot);
        try
        {
            if (plain.Length > MaxBytes - 1024) throw new IOException("Conversation history is too large.");
            byte[] encrypted = EncryptedClipboardStore.Transform(plain, true, MaxBytes);
            Directory.CreateDirectory(folder);
            File.WriteAllBytes(path + ".tmp", encrypted);
            bool valid;
            lock (gate) valid = expected is null || enabled && epoch == expected;
            if (!valid) { File.Delete(path + ".tmp"); return false; }
            File.Move(path + ".tmp", path, overwrite: true);
            return true;
        }
        finally { CryptographicOperations.ZeroMemory(plain); }
    }
    private void Purge()
    {
        if (!purgePending) return;
        try { File.Delete(path); File.Delete(path + ".tmp"); File.Delete(path + ".bad"); }
        catch (DirectoryNotFoundException) { } // An invalidated first save may never have created the folder.
        purgePending = false;
    }
}
