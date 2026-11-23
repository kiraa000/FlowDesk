using System.Buffers.Binary;

namespace FlowDesk.Core.Palette;

public static class ClipboardImageRules
{
    public static bool IsSupportedDib(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length < 40 || bytes.Length > ClipboardHistory.MaxImageBytes || BinaryPrimitives.ReadInt32LittleEndian(bytes) != 40) return false;
        int width = BinaryPrimitives.ReadInt32LittleEndian(bytes[4..]), height = BinaryPrimitives.ReadInt32LittleEndian(bytes[8..]);
        int bits = BinaryPrimitives.ReadUInt16LittleEndian(bytes[14..]);
        if (width is < 1 or > 4096 || height is 0 or < -4096 or > 4096 || bits is not (24 or 32) ||
            BinaryPrimitives.ReadUInt16LittleEndian(bytes[12..]) != 1 || BinaryPrimitives.ReadInt32LittleEndian(bytes[16..]) != 0 ||
            BinaryPrimitives.ReadInt32LittleEndian(bytes[32..]) != 0) return false;
        long stride = ((long)width * bits + 31) / 32 * 4;
        long imageBytes = stride * Math.Abs(height);
        uint declared = BinaryPrimitives.ReadUInt32LittleEndian(bytes[20..]);
        return (declared == 0 || declared == imageBytes) && 40 + imageBytes <= bytes.Length;
    }
    public static byte[]? ToBitmap(byte[] dib)
    {
        if (!IsSupportedDib(dib)) return null;
        var bmp = new byte[14 + dib.Length]; bmp[0] = (byte)'B'; bmp[1] = (byte)'M';
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(2), bmp.Length);
        BinaryPrimitives.WriteInt32LittleEndian(bmp.AsSpan(10), 54); dib.CopyTo(bmp, 14); return bmp;
    }
}
