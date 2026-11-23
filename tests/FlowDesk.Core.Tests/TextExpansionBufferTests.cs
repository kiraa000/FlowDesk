using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class TextExpansionBufferTests
{
    [Fact]
    public void EmptyBufferHasNoItemsAndResetOnlyAdvancesTheEpoch()
    {
        var buffer = new TextExpansionBuffer();

        Assert.Equal(0, buffer.Epoch);
        Assert.False(buffer.Reader.TryRead(out _));
        Assert.Equal(0, buffer.Reader.Count);

        buffer.Reset();
        Assert.Equal(1, buffer.Epoch);
        Assert.False(buffer.Reader.TryRead(out _));
    }

    [Fact]
    public void OverflowingTheBoundedQueueInvalidatesEveryBufferedKey()
    {
        var buffer = new TextExpansionBuffer();
        for (int i = 0; i < 64; i++)
            buffer.Buffer(0x41 + i % 26, true, false, false);

        Assert.Equal(0, buffer.Epoch);
        buffer.Buffer(0x5A, true, false, false);
        Assert.Equal(1, buffer.Epoch);

        int count = 0;
        while (buffer.Reader.TryRead(out var key))
        {
            count++;
            Assert.Equal(0, key.Epoch);
            Assert.NotEqual(buffer.Epoch, key.Epoch);
        }

        Assert.Equal(64, count);
    }

    [Fact]
    public void BlockedKeysAdvanceTheEpochAndAreMarkedBlocked()
    {
        var buffer = new TextExpansionBuffer();
        buffer.Buffer(0x41, true, false, false);
        Assert.Equal(0, buffer.Epoch);

        buffer.Buffer(0x41, true, true, true);
        Assert.Equal(1, buffer.Epoch);

        Assert.True(buffer.Reader.TryRead(out var first));
        Assert.False(first.Blocked);
        Assert.Equal(0, first.Epoch);
        Assert.True(buffer.Reader.TryRead(out var blocked));
        Assert.True(blocked.Blocked);
        Assert.Equal(1, blocked.Epoch);
        Assert.Equal(buffer.Epoch, blocked.Epoch);
        Assert.False(buffer.Reader.TryRead(out _));
    }

    [Fact]
    public void ResetInvalidatesKeysQueuedBeforeIt()
    {
        var buffer = new TextExpansionBuffer();
        buffer.Buffer(0x41, true, false, false);
        Assert.True(buffer.Reader.TryPeek(out var queued));

        buffer.Reset();
        Assert.NotEqual(buffer.Epoch, queued.Epoch);
        Assert.True(buffer.Reader.TryRead(out var read));
        Assert.NotEqual(buffer.Epoch, read.Epoch);
    }

    [Fact]
    public async Task KeysWrittenOnOneThreadAreReadOnAnother()
    {
        var buffer = new TextExpansionBuffer();
        var reading = Task.Run(async () =>
        {
            var seen = new List<ExpansionKey>();
            while (seen.Count < 64)
                seen.Add(await buffer.Reader.ReadAsync());
            return seen;
        });

        for (int i = 0; i < 64; i++)
            buffer.Buffer(0x41 + i, true, false, false);

        var keys = await reading.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(64, keys.Count);
        Assert.Equal(Enumerable.Range(0x41, 64), keys.Select(k => k.Key));
        Assert.All(keys, k => Assert.Equal(0, k.Epoch));
    }

    [Fact]
    public void ConcurrentResetsProduceOneEpochPerReset()
    {
        var buffer = new TextExpansionBuffer();
        Parallel.For(0, 1000, _ => buffer.Reset());
        Assert.Equal(1000, buffer.Epoch);
        Assert.Equal(0, buffer.Reader.Count);
    }

    [Fact]
    public void BufferSourceContainsNoNativeHooksOrDecoding()
    {
        var directory = new DirectoryInfo(AppContext.BaseDirectory);
        while (directory is not null && !File.Exists(Path.Combine(directory.FullName, "FlowDesk.slnx")))
            directory = directory.Parent;
        Assert.NotNull(directory);
        string source = File.ReadAllText(Path.Combine(directory!.FullName,
            "src", "FlowDesk.Core", "Palette", "TextExpansionBuffer.cs"));

        Assert.DoesNotContain("DllImport", source);
        Assert.DoesNotContain("InteropServices", source);
        Assert.DoesNotContain("SetWindowsHook", source);
        Assert.DoesNotContain("SendInput", source);
        Assert.DoesNotContain("OpenClipboard", source);
        Assert.DoesNotContain("Marshal", source);
        Assert.DoesNotContain("COMImport", source);
        Assert.Contains("Channel.CreateBounded<ExpansionKey>(new BoundedChannelOptions(64)", source);
        Assert.Contains("BoundedChannelFullMode.Wait", source);
    }
}

public sealed class TextExpansionSafetyTests
{
    [Fact]
    public void AllowsOnlyAKnownSafeEditableTarget()
    {
        Assert.True(TextExpansionSafety.AllowsTarget(false, false, false, true, true, true, true));
        Assert.False(TextExpansionSafety.AllowsTarget(true, false, false, true, true, true, true));
        Assert.False(TextExpansionSafety.AllowsTarget(false, true, false, true, true, true, true));
        Assert.False(TextExpansionSafety.AllowsTarget(false, false, true, true, true, true, true));
        Assert.False(TextExpansionSafety.AllowsTarget(false, false, false, false, true, true, true));
        Assert.False(TextExpansionSafety.AllowsTarget(false, false, false, true, false, true, true));
        Assert.False(TextExpansionSafety.AllowsTarget(false, false, false, true, true, false, true));
        Assert.False(TextExpansionSafety.AllowsTarget(false, false, false, true, true, true, false));
    }

    [Fact]
    public void UnknownAccessibilityPasswordOrFocusFailsClosed()
    {
        Assert.False(TextExpansionSafety.AllowsTarget(false, false, null, true, true, true, true));
        Assert.False(TextExpansionSafety.AllowsTarget(false, false, false, null, true, true, true));
        Assert.True(TextExpansionSafety.AllowsTarget(false, false, false, true, true, true, true));
    }
}
