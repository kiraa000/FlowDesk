using System.Buffers.Binary;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

/// <summary>
/// DIB hardening: biSizeImage must be absent/zero or exactly the stride-computed pixel size, and the
/// declared pixels must actually fit the buffer. A top-down DIB (negative height) is still valid.
/// </summary>
public sealed class ClipboardImageHardeningTests
{
    private static byte[] Dib(int width, int height, ushort bits = 24, uint? declared = null, int? pixelBytes = null)
    {
        int stride = (int)(((long)width * bits + 31) / 32 * 4);
        int pixels = pixelBytes ?? stride * Math.Abs(height);
        var bytes = new byte[40 + pixels];
        BinaryPrimitives.WriteInt32LittleEndian(bytes, 40);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(4), width);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(8), height);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(12), 1);
        BinaryPrimitives.WriteUInt16LittleEndian(bytes.AsSpan(14), bits);
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(16), 0);
        BinaryPrimitives.WriteUInt32LittleEndian(bytes.AsSpan(20), declared ?? (uint)(stride * Math.Abs(height)));
        BinaryPrimitives.WriteInt32LittleEndian(bytes.AsSpan(32), 0);
        return bytes;
    }

    [Fact]
    public void WindowsBitfieldsScreenshotIsConvertedToAPlainDib()
    {
        // The layout Windows builds for Print Screen: 32 bits, compression 3, three masks, then pixels.
        var plain = Dib(2, 2, 32);
        for (int i = 40; i < plain.Length; i++) plain[i] = (byte)i;
        var fields = new byte[plain.Length + 12];
        plain.AsSpan(0, 40).CopyTo(fields);
        plain.AsSpan(40).CopyTo(fields.AsSpan(52));
        BinaryPrimitives.WriteInt32LittleEndian(fields.AsSpan(16), 3);
        BinaryPrimitives.WriteUInt32LittleEndian(fields.AsSpan(40), 0xFF0000);
        BinaryPrimitives.WriteUInt32LittleEndian(fields.AsSpan(44), 0xFF00);
        BinaryPrimitives.WriteUInt32LittleEndian(fields.AsSpan(48), 0xFF);
        Assert.False(ClipboardImageRules.IsSupportedDib(fields));
        var result = ClipboardImageRules.Normalize(fields);
        Assert.Equal(plain, result);
        Assert.True(ClipboardImageRules.IsSupportedDib(result));

        BinaryPrimitives.WriteUInt32LittleEndian(fields.AsSpan(40), 0xFF); // other channel order: left alone, still refused
        Assert.Same(fields, ClipboardImageRules.Normalize(fields));
        Assert.Same(plain, ClipboardImageRules.Normalize(plain));
        Assert.Empty(ClipboardImageRules.Normalize([]));
    }

    [Fact]
    public void ZeroSizeImageFallsBackToTheStrideComputedPixelSize()
    {
        Assert.True(ClipboardImageRules.IsSupportedDib(Dib(2, 2, declared: 0u)));
    }

    [Fact]
    public void ExactSizeImageIsAccepted()
    {
        // 2px * 24bpp rounds to an 8-byte stride, two rows = 16 declared pixel bytes.
        Assert.True(ClipboardImageRules.IsSupportedDib(Dib(2, 2, declared: 16u)));
    }

    [Fact]
    public void NegativeSizeImageIsRejected()
    {
        byte[] dib = Dib(2, 1);
        BinaryPrimitives.WriteInt32LittleEndian(dib.AsSpan(20), -1);
        Assert.False(ClipboardImageRules.IsSupportedDib(dib));
    }

    [Fact]
    public void SizeImageMismatchIsRejectedEvenWhenTheBufferWouldFitTheComputedSize()
    {
        byte[] dib = Dib(2, 1, declared: 4u); // computed stride is 8 bytes
        Assert.True(dib.Length >= 40 + 8);
        Assert.False(ClipboardImageRules.IsSupportedDib(dib));
    }

    [Fact]
    public void PixelDataPastTheEndOfTheBufferIsRejectedWithZeroOrExactSizeImage()
    {
        // Two rows need 16 pixel bytes but only 8 are present.
        Assert.False(ClipboardImageRules.IsSupportedDib(Dib(2, 2, declared: 0u, pixelBytes: 8)));
        Assert.False(ClipboardImageRules.IsSupportedDib(Dib(2, 2, declared: 16u, pixelBytes: 8)));
    }

    [Fact]
    public void TopDownDibWithNegativeHeightUsesTheAbsolutePixelSize()
    {
        Assert.True(ClipboardImageRules.IsSupportedDib(Dib(2, -2, declared: 16u)));
        Assert.True(ClipboardImageRules.IsSupportedDib(Dib(2, -2, declared: 0u)));
    }
}
