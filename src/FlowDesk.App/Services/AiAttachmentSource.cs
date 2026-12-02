using FlowDesk.Core.Palette;
using Windows.Graphics.Imaging;
using Windows.Storage.Streams;

namespace FlowDesk.App.Services;

internal sealed class AiAttachmentSource(Func<CancellationToken, Task<Stream>> open) : IAiAttachmentSource
{
    public static AiAttachmentSource File(string path) => new(_ => Task.FromResult<Stream>(System.IO.File.OpenRead(path)));
    public async Task<byte[]> ReadAsync(int maximumBytes, CancellationToken token)
    {
        await using var stream = await open(token);
        using var memory = new MemoryStream();
        byte[] buffer = new byte[8192];
        while (memory.Length <= maximumBytes)
        {
            int read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, maximumBytes + 1L - memory.Length)), token);
            if (read == 0) break;
            memory.Write(buffer, 0, read);
        }
        return memory.ToArray();
    }
    public async Task<byte[]> ResizeImageAsync(byte[] bytes, CancellationToken token)
    {
        using var input = new MemoryStream(bytes);
        using var random = input.AsRandomAccessStream();
        var decoder = await BitmapDecoder.CreateAsync(random).AsTask(token);
        // Bound decompression before allocating pixels.
        if ((long)decoder.PixelWidth * decoder.PixelHeight > 100_000_000) throw new AiAnswerException("Choose an image smaller than 100 megapixels.");
        double scale = Math.Min(1, 2048d / Math.Max(decoder.PixelWidth, decoder.PixelHeight));
        var transform = new BitmapTransform { ScaledWidth = Math.Max(1, (uint)(decoder.PixelWidth * scale)), ScaledHeight = Math.Max(1, (uint)(decoder.PixelHeight * scale)) };
        using var bitmap = await decoder.GetSoftwareBitmapAsync(BitmapPixelFormat.Bgra8, BitmapAlphaMode.Premultiplied, transform,
            ExifOrientationMode.RespectExifOrientation, ColorManagementMode.ColorManageToSRgb).AsTask(token);
        using var output = new InMemoryRandomAccessStream();
        var encoder = await BitmapEncoder.CreateAsync(BitmapEncoder.PngEncoderId, output).AsTask(token);
        encoder.SetSoftwareBitmap(bitmap);
        await encoder.FlushAsync().AsTask(token);
        output.Seek(0);
        using var reader = new DataReader(output);
        await reader.LoadAsync((uint)output.Size).AsTask(token);
        byte[] result = new byte[(int)output.Size]; reader.ReadBytes(result); return result;
    }
}
