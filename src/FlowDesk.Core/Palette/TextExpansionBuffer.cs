using System.Threading.Channels;

namespace FlowDesk.Core.Palette;

public readonly record struct ExpansionKey(int Key, bool Down, bool Shift, bool Blocked, long Time, long Epoch);

/// <summary>Hook-side work is bounded buffering only. No text decoding, COM, UIA, IO or callbacks here.</summary>
public sealed class TextExpansionBuffer
{
    private readonly Channel<ExpansionKey> queue = Channel.CreateBounded<ExpansionKey>(new BoundedChannelOptions(64) { SingleReader = true, SingleWriter = true, FullMode = BoundedChannelFullMode.Wait });
    private long epoch;
    public ChannelReader<ExpansionKey> Reader => queue.Reader;
    public long Epoch => Interlocked.Read(ref epoch);
    public void Reset() => Interlocked.Increment(ref epoch);
    public void Buffer(int key, bool down, bool shift, bool blocked)
    {
        long version = blocked ? Interlocked.Increment(ref epoch) : Interlocked.Read(ref epoch);
        if (!queue.Writer.TryWrite(new(key, down, shift, blocked, Environment.TickCount64, version))) Reset();
    }
}

/// <summary>Conservative US-keyboard token state. Unknown editing/navigation input discards the candidate.</summary>
public sealed class TextExpansionSequence
{
    private string word = "", pending = "";
    private bool tooLong;
    public void Reset() { word = pending = ""; tooLong = false; }
    public string? Observe(ExpansionKey key)
    {
        if (key.Blocked) { Reset(); return null; }
        if (!key.Down)
        {
            if (key.Key != 0x20) return null;
            string result = pending; pending = "";
            return result.Length == 0 ? null : result;
        }
        if (key.Key == 0x20)
        {
            pending = tooLong ? "" : word; word = ""; tooLong = false; return null;
        }
        pending = "";
        char c = key.Key switch
        {
            >= 0x41 and <= 0x5A => (char)(key.Key + (key.Shift ? 0 : 32)),
            >= 0x30 and <= 0x39 when !key.Shift => (char)key.Key,
            0xBD => key.Shift ? '_' : '-', _ => '\0'
        };
        if (c == '\0') { word = ""; tooLong = false; }
        else if (!tooLong)
        {
            word += c;
            if (word.Length > SnippetRules.MaxKeywordLength) { word = ""; tooLong = true; }
        }
        return null;
    }
}

public static class TextExpansionSafety
{
    public static bool AllowsTarget(bool elevatedOrUnknown, bool nativePassword, bool? automationPassword,
        bool? automationFocused, bool editable, bool nativeCaret, bool supportedLayout) =>
        !elevatedOrUnknown && !nativePassword && automationPassword == false && automationFocused == true && editable && nativeCaret && supportedLayout;
}
