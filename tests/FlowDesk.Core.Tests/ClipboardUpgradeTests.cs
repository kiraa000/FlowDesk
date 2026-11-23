using System.Buffers.Binary;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class ClipboardUpgradeTests
{
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 9, 30, 0, TimeSpan.Zero);
    private static readonly string[] Paths = [@"C:\temp\one.txt", @"C:\temp\two.txt"];

    private static ClipboardHistory Enabled()
    {
        var history = new ClipboardHistory();
        history.SetEnabled(true);
        return history;
    }

    private static ClipboardEntry Pin(ClipboardHistory history, string text)
    {
        var entry = history.Snapshot().Single(e => e.Text == text);
        Assert.True(history.TogglePin(entry.Id));
        return history.Snapshot().Single(e => e.Id == entry.Id);
    }

    [Fact]
    public void ClearKeepsPinsAndSetEnabledFalseRemovesThem()
    {
        var history = Enabled();
        Assert.True(history.Capture("pinned", new(), false, Now));
        var pinned = Pin(history, "pinned");
        Assert.True(history.Capture("plain", new(), false, Now.AddSeconds(1)));

        history.Clear();
        var remaining = Assert.Single(history.Snapshot());
        Assert.Equal(pinned.Id, remaining.Id);
        Assert.True(remaining.Pinned);

        history.SetEnabled(false);
        Assert.False(history.Enabled);
        Assert.Empty(history.Snapshot());
        history.SetEnabled(true);
        Assert.Empty(history.Snapshot());
    }

    [Fact]
    public void RecapturingAPinnedDuplicateKeepsThePinAndMovesItToTheFront()
    {
        var history = Enabled();
        Assert.True(history.Capture("keep", new(), false, Now));
        var pinned = Pin(history, "keep");
        Assert.True(history.Capture("other", new(), false, Now.AddSeconds(1)));
        Assert.True(history.Capture("keep", new(), false, Now.AddSeconds(2)));

        var snapshot = history.Snapshot();
        Assert.Equal(2, snapshot.Length);
        var refreshed = snapshot[0];
        Assert.Equal("keep", refreshed.Text);
        Assert.True(refreshed.Pinned);
        Assert.True(refreshed.Id > pinned.Id);
    }

    [Fact]
    public void AllPinnedCapacityRejectsNewEntriesWithoutDroppingPins()
    {
        var history = Enabled();
        for (int i = 0; i < ClipboardHistory.MaxItems; i++)
        {
            Assert.True(history.Capture($"item{i}", new(), false, Now.AddSeconds(i)));
            Pin(history, $"item{i}");
        }

        Assert.Equal(ClipboardHistory.MaxItems, history.Snapshot().Count(e => e.Pinned));
        Assert.False(history.Capture("overflow", new(), false, Now.AddMinutes(5)));
        Assert.Equal(ClipboardHistory.MaxItems, history.Snapshot().Length);
        Assert.DoesNotContain(history.Snapshot(), e => e.Text == "overflow");
    }

    [Fact]
    public void UnpinnedEntriesAreEvictedFirstWhenCapacityIsReached()
    {
        var history = Enabled();
        Assert.True(history.Capture("pinned", new(), false, Now));
        Pin(history, "pinned");
        for (int i = 0; i < ClipboardHistory.MaxItems - 1; i++)
            Assert.True(history.Capture($"u{i}", new(), false, Now.AddSeconds(i)));

        Assert.True(history.Capture("newest", new(), false, Now.AddMinutes(1)));
        var snapshot = history.Snapshot();
        Assert.Equal(ClipboardHistory.MaxItems, snapshot.Length);
        Assert.DoesNotContain(snapshot, e => e.Text == "u0");
        Assert.Contains(snapshot, e => e.Text == "pinned" && e.Pinned);
        Assert.Equal("newest", snapshot.First(e => !e.Pinned).Text);
    }

    [Fact]
    public void PinnedEntriesCannotExceedTheTotalByteBound()
    {
        var history = Enabled();
        byte[] data = new byte[ClipboardHistory.MaxImageBytes];
        for (int i = 0; i < 4; i++)
        {
            data[0] = (byte)i;
            Assert.True(history.CaptureImage(data, new(), false, Now.AddSeconds(i)));
            var captured = history.Snapshot().Single(e => e.Kind == ClipboardContentKind.Image && e.Image![0] == (byte)i);
            Assert.True(history.TogglePin(captured.Id));
        }

        Assert.Equal(4, history.Snapshot().Length);
        Assert.Equal(ClipboardHistory.MaxTotalBytes, history.Snapshot().Sum(e => e.Image!.Length));
        data[0] = 99;
        Assert.False(history.CaptureImage(data, new(), false, Now.AddMinutes(1)));
        Assert.Equal(4, history.Snapshot().Length);
    }

    [Fact]
    public void UnpinnedEntriesAreEvictedToStayUnderTheTotalByteBound()
    {
        var history = Enabled();
        byte[] data = new byte[ClipboardHistory.MaxImageBytes];
        for (int i = 0; i < 4; i++)
        {
            data[0] = (byte)i;
            Assert.True(history.CaptureImage(data, new(), false, Now.AddSeconds(i)));
        }

        data[0] = 4;
        Assert.True(history.CaptureImage(data, new(), false, Now.AddMinutes(1)));
        var snapshot = history.Snapshot();
        Assert.Equal(4, snapshot.Length);
        Assert.DoesNotContain(snapshot, e => e.Image![0] == 0);
        Assert.Equal(ClipboardHistory.MaxTotalBytes, snapshot.Sum(e => e.Image!.Length));
    }

    [Fact]
    public void ImageAndFilePayloadsAreCopiedOnCaptureAndOnSnapshot()
    {
        var history = Enabled();
        byte[] image = [1, 2, 3, 4];
        Assert.True(history.CaptureImage(image, new(), false, Now));
        image[0] = 9;
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, history.Snapshot().Single().Image!);

        var snapshot = history.Snapshot();
        snapshot[0].Image![0] = 7;
        Assert.Equal((byte)1, history.Snapshot().Single().Image![0]);

        string[] paths = [.. Paths];
        Assert.True(history.CaptureFiles(paths, new(), false, Now.AddSeconds(1)));
        paths[0] = @"C:\temp\changed.txt";
        var files = history.Snapshot().Single(e => e.Kind == ClipboardContentKind.Files).Files!;
        Assert.Equal(Paths[0], files[0]);
        files[0] = @"C:\temp\evil.txt";
        Assert.Equal(Paths[0], history.Snapshot().Single(e => e.Kind == ClipboardContentKind.Files).Files![0]);
    }

    [Fact]
    public void RestoreCopiesPayloadsBeforeStoringThem()
    {
        var history = Enabled();
        byte[] image = [5, 6, 7];
        string[] paths = [.. Paths];
        history.Restore([
            new ClipboardEntry(1, "", Now, Kind: ClipboardContentKind.Image, Image: image),
            new ClipboardEntry(2, "", Now, Kind: ClipboardContentKind.Files, Files: paths)
        ]);
        image[0] = 8;
        paths[0] = @"C:\temp\changed.txt";

        var snapshot = history.Snapshot();
        Assert.Equal((byte)5, snapshot.Single(e => e.Kind == ClipboardContentKind.Image).Image![0]);
        Assert.Equal(Paths[0], snapshot.Single(e => e.Kind == ClipboardContentKind.Files).Files![0]);
    }

    [Fact]
    public void InvalidTextImageAndFilePayloadsAreRejected()
    {
        var history = Enabled();
        Assert.False(history.Capture(null, new(), false, Now));
        Assert.False(history.Capture(" \t\r\n", new(), false, Now));
        Assert.False(history.Capture(new string('x', ClipboardHistory.MaxBytes / 2 + 1), new(), false, Now));

        Assert.False(history.CaptureImage([], new(), false, Now));
        Assert.False(history.CaptureImage(new byte[ClipboardHistory.MaxImageBytes + 1], new(), false, Now));

        Assert.False(history.CaptureFiles(null!, new(), false, Now));
        Assert.False(history.CaptureFiles([], new(), false, Now));
        Assert.False(history.CaptureFiles([@"relative\one.txt"], new(), false, Now));
        Assert.False(history.CaptureFiles([@"C:\bad" + "\0" + "name.txt"], new(), false, Now));
        Assert.False(history.CaptureFiles([""], new(), false, Now));
        Assert.False(history.CaptureFiles([null!], new(), false, Now));
        Assert.False(history.CaptureFiles([@"C:\temp\" + new string('a', ClipboardHistory.MaxBytes)], new(), false, Now));
        Assert.False(history.CaptureFiles(Enumerable.Range(0, 101).Select(i => $@"C:\temp\{i}.txt").ToArray(), new(), false, Now));

        Assert.Empty(history.Snapshot());
        Assert.True(history.CaptureFiles([@"C:\temp\ok.txt"], new(), false, Now));
        Assert.Single(history.Snapshot());
    }

    [Fact]
    public void OptOutPrivacyReadFailureAndSelfWritesExcludeEveryContentKind()
    {
        var history = Enabled();
        ClipboardPrivacy[] blocked =
        [
            new(Excluded: true),
            new(IncludeHistory: 0),
            new(UploadCloud: 0),
            new(ReadFailed: true)
        ];

        foreach (var privacy in blocked)
        {
            Assert.False(history.Capture("secret", privacy, false, Now));
            Assert.False(history.CaptureImage([1], privacy, false, Now));
            Assert.False(history.CaptureFiles([.. Paths], privacy, false, Now));
            Assert.False(history.Capture("secret", privacy, true, Now));
        }

        Assert.False(history.Capture("ours", new(), true, Now));
        Assert.False(history.CaptureImage([1], new(), true, Now));
        Assert.False(history.CaptureFiles([.. Paths], new(), true, Now));
        Assert.Empty(history.Snapshot());

        var disabled = new ClipboardHistory();
        Assert.False(disabled.Capture("text", new(), false, Now));
        Assert.False(disabled.CaptureImage([1], new(), false, Now));
        Assert.False(disabled.CaptureFiles([.. Paths], new(), false, Now));
    }

    [Fact]
    public void RestoreSkipsMalformedUnknownAndOversizeEntriesAndStaysBounded()
    {
        var history = Enabled();
        history.Restore(Enumerable.Range(0, 60).Select(i => new ClipboardEntry(i + 1, $"e{i}", Now)).ToArray());
        var snapshot = history.Snapshot();
        Assert.Equal(ClipboardHistory.MaxItems, snapshot.Length);
        Assert.Equal("e0", snapshot[0].Text);
        Assert.Equal("e49", snapshot[^1].Text);

        var invalid = Enabled();
        invalid.Restore([
            new ClipboardEntry(1, "   ", Now),
            new ClipboardEntry(2, new string('x', ClipboardHistory.MaxBytes / 2 + 1), Now),
            new ClipboardEntry(3, "", Now, Kind: (ClipboardContentKind)99),
            new ClipboardEntry(4, "", Now, Kind: ClipboardContentKind.Image, Image: null),
            new ClipboardEntry(5, "", Now, Kind: ClipboardContentKind.Image, Image: []),
            new ClipboardEntry(6, "", Now, Kind: ClipboardContentKind.Image, Image: new byte[ClipboardHistory.MaxImageBytes + 1]),
            new ClipboardEntry(7, "", Now, Kind: ClipboardContentKind.Files, Files: null),
            new ClipboardEntry(8, "", Now, Kind: ClipboardContentKind.Files, Files: []),
            new ClipboardEntry(9, "", Now, Kind: ClipboardContentKind.Files, Files: [@"relative.txt"]),
            new ClipboardEntry(10, "", Now, Kind: ClipboardContentKind.Files, Files: new string[101]),
            new ClipboardEntry(11, "", Now, Kind: ClipboardContentKind.Files, Files: [null!]),
            new ClipboardEntry(12, "", Now, Kind: ClipboardContentKind.Files, Files: [@"C:\bad" + "\0" + "name.txt"]),
            new ClipboardEntry(13, "", Now, Kind: ClipboardContentKind.Files, Files: [@"C:\temp\" + new string('a', ClipboardHistory.MaxBytes)]),
            new ClipboardEntry(14, null!, Now)
        ]);
        Assert.Empty(invalid.Snapshot());

        var pinned = Enabled();
        pinned.Restore([new ClipboardEntry(1, "pinned", Now, Pinned: true)]);
        Assert.True(Assert.Single(pinned.Snapshot()).Pinned);
        pinned.Clear();
        Assert.Single(pinned.Snapshot());

        var off = new ClipboardHistory();
        off.Restore([new ClipboardEntry(1, "text", Now)]);
        Assert.Empty(off.Snapshot());
    }
}

public sealed class ClipboardImageRulesTests
{
    private static byte[] Dib(int width, int height, ushort bits, ushort planes = 1, int compression = 0,
        int headerSize = 40, int clrUsed = 0, int? pixels = null)
    {
        int pixelBytes = pixels ?? (int)((((long)width * bits + 31) / 32 * 4) * Math.Abs((long)height));
        var bytes = new byte[headerSize + pixelBytes];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, headerSize);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), height);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), planes);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), bits);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), compression);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(32), clrUsed);
        return bytes;
    }

    [Fact]
    public void AcceptsUncompressed24And32BitDibs()
    {
        Assert.True(ClipboardImageRules.IsSupportedDib(Dib(2, 1, 24, pixels: 8)));
        Assert.True(ClipboardImageRules.IsSupportedDib(Dib(1, 1, 24, pixels: 4)));
        Assert.True(ClipboardImageRules.IsSupportedDib(Dib(3, 2, 32, pixels: 24)));
    }

    [Fact]
    public void AcceptsTopDownDibsWithNegativeHeight()
    {
        Assert.True(ClipboardImageRules.IsSupportedDib(Dib(2, -2, 24, pixels: 16)));
        Assert.True(ClipboardImageRules.IsSupportedDib(Dib(1, -1, 32, pixels: 4)));
    }

    [Fact]
    public void WrapsSupportedDibsInAValidBmpHeader()
    {
        byte[] dib = Dib(2, 1, 24, pixels: 8);
        byte[]? bmp = ClipboardImageRules.ToBitmap(dib);

        Assert.NotNull(bmp);
        Assert.Equal(14 + dib.Length, bmp!.Length);
        Assert.Equal((byte)'B', bmp[0]);
        Assert.Equal((byte)'M', bmp[1]);
        Assert.Equal(bmp.Length, BinaryPrimitives.ReadInt32LittleEndian(bmp.AsSpan(2)));
        Assert.Equal(54, BinaryPrimitives.ReadInt32LittleEndian(bmp.AsSpan(10)));
        Assert.True(bmp.AsSpan(14).SequenceEqual(dib));
        Assert.Null(ClipboardImageRules.ToBitmap(Dib(2, 1, 24, pixels: 7)));
        Assert.Null(ClipboardImageRules.ToBitmap([]));
    }

    [Theory]
    [InlineData(0, 1, 24, 0, 40, 0)]
    [InlineData(4097, 1, 24, 0, 40, 0)]
    [InlineData(2, 0, 24, 0, 40, 0)]
    [InlineData(2, 4097, 24, 0, 40, 0)]
    [InlineData(2, -4097, 24, 0, 40, 0)]
    [InlineData(2, 1, 8, 0, 40, 0)]
    [InlineData(2, 1, 16, 0, 40, 0)]
    [InlineData(2, 1, 48, 0, 40, 0)]
    [InlineData(2, 1, 24, 1, 40, 0)]
    [InlineData(2, 1, 24, 3, 40, 0)]
    [InlineData(2, 1, 24, 0, 108, 0)]
    [InlineData(2, 1, 24, 0, 40, 256)]
    public void RejectsUnsupportedHeadersRangesAndPalettes(int width, int height, ushort bits, int compression, int headerSize, int clrUsed) =>
        Assert.False(ClipboardImageRules.IsSupportedDib(Dib(width, height, bits, compression: compression, headerSize: headerSize, clrUsed: clrUsed, pixels: 64)));

    [Fact]
    public void RejectsTruncatedOversizedAndExtremeValues()
    {
        Assert.False(ClipboardImageRules.IsSupportedDib(new byte[39]));
        Assert.False(ClipboardImageRules.IsSupportedDib(Dib(2, 1, 24, pixels: 7)));
        Assert.False(ClipboardImageRules.IsSupportedDib(Dib(2, 1, 24, pixels: 0)));
        Assert.False(ClipboardImageRules.IsSupportedDib(Dib(4096, 4096, 32, pixels: 0)));

        byte[] over = Dib(2, 1, 24, pixels: 8);
        Array.Resize(ref over, ClipboardHistory.MaxImageBytes + 1);
        Assert.False(ClipboardImageRules.IsSupportedDib(over));

        Assert.False(ClipboardImageRules.IsSupportedDib(Dib(2, int.MinValue, 24, pixels: 0)));
        Assert.False(ClipboardImageRules.IsSupportedDib(Dib(int.MaxValue, 1, 24, pixels: 0)));
        Assert.False(ClipboardImageRules.IsSupportedDib(Dib(2, 1, 24, planes: 2, pixels: 8)));
    }
}
