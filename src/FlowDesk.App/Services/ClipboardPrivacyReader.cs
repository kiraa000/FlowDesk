using System.Runtime.InteropServices;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>
/// Reads the three Windows clipboard privacy markers inside one already-open clipboard transaction.
/// The history capture path and automatic snippet expansion share this decision so a failed marker
/// read or an exclusion marker always means the same thing: do not read the content.
/// </summary>
internal static class ClipboardPrivacyReader
{
    public static ClipboardPrivacy Read(uint exclude, uint history, uint cloud)
    {
        bool failed = false;
        uint? Flag(uint format)
        {
            if (!IsClipboardFormatAvailable(format)) return null;
            nint handle = GetClipboardData(format);
            if (handle == 0 || GlobalSize(handle) < 4) { failed = true; return null; }
            nint pointer = GlobalLock(handle);
            if (pointer == 0) { failed = true; return null; }
            try { return unchecked((uint)Marshal.ReadInt32(pointer)); } finally { GlobalUnlock(handle); }
        }
        return new ClipboardPrivacy(IsClipboardFormatAvailable(exclude), Flag(history), Flag(cloud), failed);
    }
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
}
