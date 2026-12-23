using System.Runtime.InteropServices;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>All clipboard reads, writes and notifications run synchronously on the palette UI thread.
/// A single OpenClipboard transaction reads privacy metadata and text from the same owner.</summary>
internal sealed class ClipboardHistoryService : IDisposable
{
    private readonly nint hwnd;
    private readonly SubclassProc callback;
    private readonly Action changed;
    private readonly uint exclude = RegisterClipboardFormatW("ExcludeClipboardContentFromMonitorProcessing");
    private readonly uint history = RegisterClipboardFormatW("CanIncludeInClipboardHistory");
    private readonly uint cloud = RegisterClipboardFormatW("CanUploadToCloudClipboard");
    private bool listening, writing;
    private uint ownSequence;
    private int suppression;
    public IDisposable SuppressCapture() { suppression++; return new CaptureScope(this); }
    private sealed class CaptureScope(ClipboardHistoryService owner) : IDisposable
    {
        private bool disposed;
        public void Dispose()
        {
            if (disposed) return;
            disposed = true;
            owner.ownSequence = GetClipboardSequenceNumber();
            owner.suppression--;
        }
    }
    public ClipboardHistory History { get; } = new();
    public ClipboardHistoryService(nint hwnd, Action changed) { this.hwnd = hwnd; this.changed = changed; callback = OnMessage; }
    public void SetEnabled(bool enabled)
    {
        if (enabled == listening) { History.SetEnabled(enabled); return; }
        if (enabled)
        {
            if (exclude == 0 || history == 0 || cloud == 0 || !SetWindowSubclass(hwnd, callback, 16016, 0)) throw new InvalidOperationException("Clipboard monitor is unavailable.");
            if (!AddClipboardFormatListener(hwnd)) { RemoveWindowSubclass(hwnd, callback, 16016); throw new InvalidOperationException("Clipboard monitor is unavailable."); }
            listening = true; History.SetEnabled(true);
            changed();
        }
        else
        {
            History.SetEnabled(false); listening = false;
            RemoveClipboardFormatListener(hwnd); RemoveWindowSubclass(hwnd, callback, 16016);
            changed();
        }
    }
    public void Clear() { History.Clear(); changed(); }
    public void TogglePin(long id) { if (History.TogglePin(id)) changed(); }
    public void Delete(long id) { History.Delete(id); changed(); }
    private nint OnMessage(nint window, uint message, nuint wParam, nint lParam, nuint id, nuint data)
    {
        if (message == 0x031D && listening && !writing && suppression == 0 && GetClipboardSequenceNumber() != ownSequence)
        {
            // Never let clipboard failures (or contents) escape into a native callback or a crash log.
            try { Capture(); } catch { }
        }
        return DefSubclassProc(window, message, wParam, lParam);
    }
    private void Capture()
    {
        if (!OpenClipboard(hwnd)) return; // busy owners are skipped, never read later under stale metadata
        bool added = false;
        try
        {
            GetWindowThreadProcessId(GetClipboardOwner(), out uint ownerProcess);
            if (ownerProcess == (uint)Environment.ProcessId) return; // includes WinUI's own Ctrl+C/Ctrl+X
            var privacy = ClipboardPrivacyReader.Read(exclude, history, cloud);
            if (!privacy.AllowsCapture(writing)) return;
            if (!IsClipboardFormatAvailable(13))
            {
                if (IsClipboardFormatAvailable(15))
                {
                    nint drop = GetClipboardData(15);
                    uint count = drop == 0 ? 0 : DragQueryFileW(drop, uint.MaxValue, null, 0);
                    if (count is > 0 and <= 100)
                    {
                        var paths = new List<string>();
                        long totalCharacters = 0;
                        for (uint i = 0; i < count; i++)
                        {
                            uint length = DragQueryFileW(drop, i, null, 0);
                            if (length is 0 or > 32767) return;
                            totalCharacters += length;
                            if (totalCharacters * 2 > ClipboardHistory.MaxBytes) return;
                            var path = new System.Text.StringBuilder((int)length + 1);
                            if (DragQueryFileW(drop, i, path, length + 1) != length) return;
                            paths.Add(path.ToString());
                        }
                            privacy = ClipboardPrivacyReader.Read(exclude, history, cloud);
                        added = History.CaptureFiles(paths.ToArray(), privacy, writing, DateTimeOffset.UtcNow);
                    }
                }
                else if (IsClipboardFormatAvailable(8))
                {
                    nint image = GetClipboardData(8); nuint size = image == 0 ? 0 : GlobalSize(image);
                    if (size >= 40 && size <= ClipboardHistory.MaxImageBytes)
                    {
                        nint pointer = GlobalLock(image); if (pointer == 0) return;
                        try
                        {
                            byte[] bytes = new byte[(int)size]; Marshal.Copy(pointer, bytes, 0, bytes.Length);
                            bytes = ClipboardImageRules.Normalize(bytes);
                        privacy = ClipboardPrivacyReader.Read(exclude, history, cloud);
                            if (ClipboardImageRules.IsSupportedDib(bytes)) added = History.CaptureImage(bytes, privacy, writing, DateTimeOffset.UtcNow);
                        }
                        finally { GlobalUnlock(image); }
                    }
                }
            }
            else
            {
            nint text = GetClipboardData(13);
            // Delayed rendering of text may materialize privacy formats too. Recheck before use.
            privacy = ClipboardPrivacyReader.Read(exclude, history, cloud);
            if (!privacy.AllowsCapture(writing)) return;
            nuint bytes = text == 0 ? 0 : GlobalSize(text);
            // Global allocations may be rounded up. Bound the scan rather than treating allocation
            // padding as text; an over-limit item never gets allocated as a managed string.
            if (bytes < 2) return;
            nint ptr = GlobalLock(text); if (ptr == 0) return;
            try
            {
                int length = 0, max = (int)Math.Min(bytes / 2, (nuint)(ClipboardHistory.MaxBytes / 2 + 1));
                while (length < max && Marshal.ReadInt16(ptr, length * 2) != 0) length++;
                if (length == max) return; // malformed, unterminated
                added = History.Capture(Marshal.PtrToStringUni(ptr, length), privacy, writing, DateTimeOffset.UtcNow);
            }
            finally { GlobalUnlock(text); }
            }
        }
        finally { CloseClipboard(); }
        if (added) changed();
    }
    public void Copy(string text)
    {
        // Mark every write as excluded as well as suppressing its sequence: queued notifications must
        // not re-capture it, and Windows/cloud history should not persist our memory-only history.
        if (exclude == 0 || history == 0 || cloud == 0) throw new InvalidOperationException("Clipboard privacy unavailable.");
        nint value = AllocateText(text);
        writing = true;
        try
        {
            if (!OpenClipboard(hwnd)) throw new InvalidOperationException("Clipboard busy.");
            try
            {
                if (!EmptyClipboard()) throw new InvalidOperationException("Clipboard unavailable.");
                // Set the exclusion before text; if it fails, do not expose text without its privacy flag.
                SetPrivacyMarker(exclude, 1);
                SetPrivacyMarker(history, 0);
                SetPrivacyMarker(cloud, 0);
                if (SetClipboardData(13, value) == 0) throw new InvalidOperationException("Clipboard unavailable.");
                value = 0;
                ownSequence = GetClipboardSequenceNumber();
            }
            finally { CloseClipboard(); }
        }
        finally { writing = false; if (value != 0) GlobalFree(value); }
    }
    private static void SetPrivacyMarker(uint format, int flag)
    {
        nint marker = GlobalAlloc(0x42, 4);
        if (marker == 0) throw new InvalidOperationException("Clipboard unavailable.");
        try
        {
            nint pointer = GlobalLock(marker);
            if (pointer == 0) throw new InvalidOperationException("Clipboard unavailable.");
            try { Marshal.WriteInt32(pointer, flag); } finally { GlobalUnlock(marker); }
            if (SetClipboardData(format, marker) == 0) throw new InvalidOperationException("Clipboard unavailable.");
            marker = 0;
        }
        finally { if (marker != 0) GlobalFree(marker); }
    }
    public void CopyEntry(ClipboardEntry entry)
    {
        if (entry.Kind == ClipboardContentKind.Text) { Copy(entry.Text); return; }
        byte[] payload;
        uint format;
        if (entry.Kind == ClipboardContentKind.Image && entry.Image is { } image && ClipboardImageRules.IsSupportedDib(image)) { payload = image; format = 8; }
        else if (entry.Kind == ClipboardContentKind.Files && entry.Files is { Length: > 0 } files)
        {
            byte[] names = System.Text.Encoding.Unicode.GetBytes(string.Join('\0', files) + "\0\0");
            payload = new byte[20 + names.Length]; BitConverter.GetBytes(20).CopyTo(payload, 0); BitConverter.GetBytes(1).CopyTo(payload, 16); names.CopyTo(payload, 20); format = 15;
        }
        else throw new InvalidOperationException("Clipboard content is unavailable.");
        CopyBinary(format, payload);
    }
    private void CopyBinary(uint format, byte[] payload)
    {
        nint value = 0, marker = 0;
        nint Allocate(byte[] bytes)
        {
            nint handle = GlobalAlloc(0x42, (nuint)bytes.Length);
            if (handle == 0) throw new InvalidOperationException("Clipboard unavailable.");
            nint pointer = GlobalLock(handle);
            if (pointer == 0) { GlobalFree(handle); throw new InvalidOperationException("Clipboard unavailable."); }
            try { Marshal.Copy(bytes, 0, pointer, bytes.Length); } finally { GlobalUnlock(handle); }
            return handle;
        }
        try
        {
            value = Allocate(payload); marker = Allocate(BitConverter.GetBytes(1)); writing = true;
            if (!OpenClipboard(hwnd)) throw new InvalidOperationException("Clipboard busy.");
            try
            {
                if (!EmptyClipboard() || SetClipboardData(exclude, marker) == 0) throw new InvalidOperationException("Clipboard unavailable.");
                marker = 0;
                if (SetClipboardData(format, value) == 0) throw new InvalidOperationException("Clipboard unavailable.");
                value = 0; ownSequence = GetClipboardSequenceNumber();
            }
            finally { CloseClipboard(); }
        }
        finally { writing = false; if (value != 0) GlobalFree(value); if (marker != 0) GlobalFree(marker); }
    }
    private static nint AllocateText(string text)
    {
        nint h = GlobalAlloc(0x42, (nuint)((text.Length + 1) * 2));
        if (h == 0) throw new InvalidOperationException("Clipboard unavailable.");
        nint p = GlobalLock(h);
        if (p == 0) { GlobalFree(h); throw new InvalidOperationException("Clipboard unavailable."); }
        try { Marshal.Copy((text + '\0').ToCharArray(), 0, p, text.Length + 1); } finally { GlobalUnlock(h); }
        return h;
    }
    public void CopyFile(string path)
    {
        // CF_HDROP: DROPFILES header followed by a double-NUL terminated UTF-16 file list.
        byte[] names = System.Text.Encoding.Unicode.GetBytes(path + "\0\0");
        nint value = GlobalAlloc(0x42, (nuint)(20 + names.Length)), marker = 0;
        if (value == 0) throw new InvalidOperationException("Clipboard unavailable.");
        try
        {
            nint p = GlobalLock(value);
            if (p == 0) throw new InvalidOperationException("Clipboard unavailable.");
            try { Marshal.WriteInt32(p, 20); Marshal.WriteInt32(p, 16, 1); Marshal.Copy(names, 0, p + 20, names.Length); }
            finally { GlobalUnlock(value); }
            // Same privacy marker as every other FlowDesk write: Windows/cloud clipboard history skips it.
            marker = GlobalAlloc(0x42, 4);
            if (marker == 0) throw new InvalidOperationException("Clipboard unavailable.");
            nint m = GlobalLock(marker);
            if (m == 0) throw new InvalidOperationException("Clipboard unavailable.");
            Marshal.WriteInt32(m, 1); GlobalUnlock(marker);
            writing = true;
            try
            {
                if (!OpenClipboard(hwnd)) throw new InvalidOperationException("Clipboard busy.");
                try
                {
                    if (!EmptyClipboard() || SetClipboardData(exclude, marker) == 0) throw new InvalidOperationException("Clipboard unavailable.");
                    marker = 0;
                    if (SetClipboardData(15, value) == 0) throw new InvalidOperationException("Clipboard unavailable.");
                    value = 0; ownSequence = GetClipboardSequenceNumber();
                }
                finally { CloseClipboard(); }
            }
            finally { writing = false; }
        }
        finally { if (value != 0) GlobalFree(value); if (marker != 0) GlobalFree(marker); }
    }
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)] private static extern uint DragQueryFileW(nint drop, uint index, System.Text.StringBuilder? path, uint length);
    public void Dispose() { SetEnabled(false); History.SetEnabled(false); }
    private delegate nint SubclassProc(nint hwnd, uint msg, nuint wp, nint lp, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool SetWindowSubclass(nint hwnd, SubclassProc proc, nuint id, nuint data);
    [DllImport("comctl32.dll")] private static extern bool RemoveWindowSubclass(nint hwnd, SubclassProc proc, nuint id);
    [DllImport("comctl32.dll")] private static extern nint DefSubclassProc(nint hwnd, uint msg, nuint wp, nint lp);
    [DllImport("user32.dll")] private static extern bool AddClipboardFormatListener(nint hwnd);
    [DllImport("user32.dll")] private static extern bool RemoveClipboardFormatListener(nint hwnd);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern uint RegisterClipboardFormatW(string name);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint hwnd);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll")] private static extern bool IsClipboardFormatAvailable(uint format);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint value);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint bytes);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint memory);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint memory);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint memory);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint memory);
}
