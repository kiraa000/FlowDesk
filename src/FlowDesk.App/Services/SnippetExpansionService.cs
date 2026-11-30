using System.Runtime.InteropServices;
using FlowDesk.Core.Hotkeys;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>One background reader; all accessibility, matching and injection are outside the LL hook.</summary>
internal sealed class SnippetExpansionService : IDisposable
{
    public TextExpansionBuffer Buffer { get; } = new();
    private readonly CancellationTokenSource stopped = new();
    private SnippetDefinition[] snippets = [];
    private bool enabled;
    internal Func<bool>? RuntimeAllows { get; set; }
    /// <summary>Runs off the hook thread; one notice per failed expansion, never a feature shutdown.</summary>
    internal Action<string>? Notify { get; set; }
    public SnippetExpansionService() => _ = Task.Run(ReadAsync);
    public void Configure(bool value, IEnumerable<SnippetDefinition> entries)
    {
        Volatile.Write(ref enabled, false); Buffer.Reset();
        Volatile.Write(ref snippets, entries.Where(SnippetRules.IsUsable).Take(SnippetRules.MaxSnippets).ToArray());
        Volatile.Write(ref enabled, value);
    }
    private async Task ReadAsync()
    {
        var sequence = new TextExpansionSequence(); ExpansionTarget? previous = null; long version = -1;
        try
        {
            await foreach (var key in Buffer.Reader.ReadAllAsync(stopped.Token))
            {
                if (!Volatile.Read(ref enabled) || RuntimeAllows?.Invoke() == false || key.Blocked || key.Epoch != Buffer.Epoch || Environment.TickCount64 - key.Time > 250)
                { sequence.Reset(); previous = null; continue; }
                if (version != key.Epoch) { sequence.Reset(); previous = null; version = key.Epoch; }
                var target = ExpansionTarget.Read();
                if (target is null || target != previous) sequence.Reset();
                previous = target;
                if (target is null) continue;
                string? keyword = sequence.Observe(key);
                if (keyword is not null)
                {
                    var matches = Volatile.Read(ref snippets).Where(s => s.Keyword.Equals(keyword, StringComparison.OrdinalIgnoreCase)).Take(2).ToArray();
                    if (matches.Length != 1) continue;
                    // An additional input packet, changed focus, modifier, or opt-out cancels replacement.
                    if (Buffer.Reader.TryPeek(out _) || key.Epoch != Buffer.Epoch || !Volatile.Read(ref enabled) || ModifiersDown()) continue;
                    string replacement;
                    try
                    {
                        replacement = SnippetExpander.Expand(matches[0], DateTimeOffset.Now,
                            matches[0].Text.Contains("{clipboard}", StringComparison.Ordinal) ? ClipboardTextReader.ReadForExpansion() : "");
                    }
                    catch (InvalidOperationException ex) { Notify?.Invoke(ex.Message); sequence.Reset(); continue; } // oversized content skips only this expansion
                    // Verify the actual text behind a collapsed caret before deleting. Mouse movement or
                    // a selection within the same edit control cannot redirect the replacement.
                    if (replacement.Length > 16000 || target != ExpansionTarget.Read(keyword + " ") || Buffer.Reader.TryPeek(out _) ||
                        key.Epoch != Buffer.Epoch || !Volatile.Read(ref enabled) || RuntimeAllows?.Invoke() == false ||
                        Environment.TickCount64 - key.Time > 250 || ModifiersDown()) continue;
                    // A refused injection (input desktop changed, target closed) skips only this expansion.
                    try { Inject(keyword.Length + 1, replacement + " "); }
                    catch (InjectionFailedException) { Notify?.Invoke(InjectionFailedException.Text); }
                    Buffer.Reset(); previous = null;
                    continue;
                }
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception) { Volatile.Write(ref enabled, false); Buffer.Reset(); } // fail closed, never restart a failing injector
    }
    private static bool ModifiersDown() => new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x20 }.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0);
    private static void Inject(int erase, string text)
    {
        var input = new List<ClipboardInput>(erase * 2 + text.Length * 2);
        for (int i = 0; i < erase; i++) { input.Add(ClipboardInput.Keyboard(8)); input.Add(ClipboardInput.Keyboard(8, true)); }
        foreach (char c in text)
        {
            input.Add(new() { Type = 1, Scan = c, Flags = 4, ExtraInfo = ShortcutKeyboardState.InjectionTag });
            input.Add(new() { Type = 1, Scan = c, Flags = 6, ExtraInfo = ShortcutKeyboardState.InjectionTag });
        }
        // One contiguous input batch, no clipboard mutation or synthetic modifier releases.
        if (SendInput((uint)input.Count, input.ToArray(), Marshal.SizeOf<ClipboardInput>()) != input.Count)
            throw new InjectionFailedException();
    }
    public void Dispose() { Volatile.Write(ref enabled, false); Buffer.Reset(); stopped.Cancel(); }

    /// <summary>SendInput inserted fewer events than requested: report once, keep the feature on.</summary>
    private sealed class InjectionFailedException() : Exception(Text)
    {
        internal const string Text = "Text expansion could not type into that window.";
    }
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, ClipboardInput[] input, int size);
}
