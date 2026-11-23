using System.Runtime.InteropServices;
using FlowDesk.Core.QuickLook;

namespace FlowDesk.App.Services;

internal static class ShellIconRenderer
{
    // ICONONLY prevents document thumbnails (and the wrong content) in app/file identity rows.
    public static byte[]? Render(string location)
    {
        object? item = null;
        nint bitmap = 0, dc = 0;
        try
        {
            var iid = typeof(IShellItemImageFactory).GUID;
            Marshal.ThrowExceptionForHR(SHCreateItemFromParsingName(location, 0, ref iid, out item));
            ((IShellItemImageFactory)item).GetImage(new Size { Width = 48, Height = 48 }, 0x4 | 0x1, out bitmap);
            if (bitmap == 0 || GetObject(bitmap, Marshal.SizeOf<Bitmap>(), out var native) == 0) return null;
            int width = native.Width, height = Math.Abs(native.Height);
            if (width <= 0 || height <= 0 || width > 256 || height > 256) return null;
            var pixels = new byte[width * height * 4];
            var info = new BitmapInfo { Size = 40, Width = width, Height = -height, Planes = 1, BitCount = 32 };
            dc = CreateCompatibleDC(0);
            if (dc == 0 || GetDIBits(dc, bitmap, 0, (uint)height, pixels, ref info, 0) != height) return null;
            pixels = ShellThumbnailPixels.StraightBgra(pixels, width, height, width * 4, true);
            // Synchronous GDI+ encoding: never block an STA on apartment-bound WinRT completion.
            using var image = new System.Drawing.Bitmap(width, height, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            var data = image.LockBits(new System.Drawing.Rectangle(0, 0, width, height),
                System.Drawing.Imaging.ImageLockMode.WriteOnly, System.Drawing.Imaging.PixelFormat.Format32bppArgb);
            try
            {
                for (int row = 0; row < height; row++) Marshal.Copy(pixels, row * width * 4, data.Scan0 + row * data.Stride, width * 4);
            }
            finally { image.UnlockBits(data); }
            using var stream = new MemoryStream();
            image.Save(stream, System.Drawing.Imaging.ImageFormat.Png);
            return stream.ToArray();
        }
        catch (Exception) { return null; }
        finally
        {
            if (dc != 0) DeleteDC(dc);
            if (bitmap != 0) DeleteObject(bitmap);
            if (item is not null && Marshal.IsComObject(item)) Marshal.ReleaseComObject(item);
        }
    }

    public static bool IsValid(byte[] bytes)
    {
        try
        {
            using var stream = new MemoryStream(bytes, false);
            using var image = System.Drawing.Image.FromStream(stream, false, true);
            return image.Width is > 0 and <= 256 && image.Height is > 0 and <= 256;
        }
        catch (Exception) { return false; }
    }

    [StructLayout(LayoutKind.Sequential)] private struct Size { public int Width, Height; }
    [StructLayout(LayoutKind.Sequential)] private struct Bitmap
    { public int Type, Width, Height, WidthBytes; public ushort Planes, BitsPixel; public nint Bits; }
    [StructLayout(LayoutKind.Sequential)] private struct BitmapInfo
    { public uint Size; public int Width, Height; public ushort Planes, BitCount; public uint Compression, SizeImage; public int XPels, YPels; public uint ClrUsed, ClrImportant; }
    [ComImport, Guid("bcc18b79-ba16-442f-80c4-8a59c30c463b"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory { void GetImage(Size size, uint flags, out nint bitmap); }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode, PreserveSig = true)]
    private static extern int SHCreateItemFromParsingName(string path, nint bindContext, ref Guid iid, [MarshalAs(UnmanagedType.Interface)] out object item);
    [DllImport("gdi32.dll", EntryPoint = "GetObjectW")] private static extern int GetObject(nint value, int size, out Bitmap bitmap);
    [DllImport("gdi32.dll")] private static extern nint CreateCompatibleDC(nint dc);
    [DllImport("gdi32.dll")] private static extern int GetDIBits(nint dc, nint bitmap, uint start, uint lines, [Out] byte[] pixels, ref BitmapInfo info, uint usage);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint value);
    [DllImport("gdi32.dll")] private static extern bool DeleteDC(nint dc);
}
