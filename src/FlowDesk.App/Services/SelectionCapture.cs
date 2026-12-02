using System.Runtime.InteropServices;
using FlowDesk.Core.Palette;
using FlowDesk.App.Views;
using Windows.ApplicationModel.DataTransfer;

namespace FlowDesk.App.Services;

/// <summary>Explicit-only clipboard transaction. Unsupported native handles fail before any input.</summary>
internal sealed class SelectionCapture(ClipboardHistoryService history, nint palette, Action<string>? report = null) : ISelectionBackend
{
    private readonly UiaSelectionReader directReader = new();
    private ClipboardBackup? currentBackup;
    public bool CanAccess(SelectionTarget target) => IsWindow(target.Window) && target.Process != 0 &&
        CommandPaletteWindow.ProcessOf(target.Window) == target.Process && !ClipboardPaste.ElevatedOrUnknown(target.Process) &&
        target.Process != (uint)Environment.ProcessId;
    public bool WindowsClipboardHistoryEnabled
    {
        get
        {
            try { return Clipboard.IsHistoryEnabled() || Clipboard.IsRoamingEnabled(); }
            catch (Exception) { return true; } // Unknown state gets a notice, not a privacy promise.
        }
    }
    public Task<string?> ReadDirectAsync(SelectionTarget target, CancellationToken token) => directReader.ReadAsync(target, token);
    public IDisposable SuppressHistory() => history.SuppressCapture();
    public IDisposable BackupClipboard() => currentBackup = new ClipboardBackup(palette, report);
    public bool OwnsCopiedText(SelectionTarget target)
    {
        GetWindowThreadProcessId(GetClipboardOwner(), out uint owner);
        return owner == target.Process && CommandPaletteWindow.Foreground == target.Window && CanAccess(target);
    }
    public uint Sequence => GetClipboardSequenceNumber();
    public string ReadText() => ClipboardTextReader.ReadExplicit();
    public void WriteText(string text)
    {
        uint before = Sequence;
        try { history.Copy(text); }
        finally
        {
            GetWindowThreadProcessId(GetClipboardOwner(), out uint owner);
            if (Sequence != before && owner == (uint)Environment.ProcessId) currentBackup?.RecordSequence(Sequence);
        }
    }
    public Task DelayAsync(CancellationToken token) => Task.Delay(20, token);
    public Task<bool> PasteAsync(SelectionTarget target, CancellationToken token) => ClipboardPaste.TryPasteAsync(target.Window, target.Process, palette);
    public async Task<bool> VerifyPasteAsync(SelectionTarget target, string text, CancellationToken token)
    {
        bool confirmed = await directReader.VerifyInsertedAsync(target, text, token);
        new SelectionDiagnostics().Mark(confirmed ? SelectionStage.PasteAccepted : SelectionStage.PasteUnconfirmed);
        return confirmed;
    }
    public async Task<bool> CopyAsync(SelectionTarget target, CancellationToken token)
    {
        if (!CanAccess(target)) return false;
        nint foreground = CommandPaletteWindow.Foreground;
        if (foreground != palette && foreground != target.Window) return false;
        if (!SetForegroundWindow(target.Window) && CommandPaletteWindow.Foreground != target.Window) return false;
        for (int i = 0; i < 15 && ModifiersDown(); i++) await Task.Delay(20, token);
        token.ThrowIfCancellationRequested();
        if (!CanAccess(target) || CommandPaletteWindow.Foreground != target.Window || ModifiersDown()) return false;
        ClipboardInput[] keys = [ClipboardInput.Keyboard(0x11), ClipboardInput.Keyboard(0x43), ClipboardInput.Keyboard(0x43, true), ClipboardInput.Keyboard(0x11, true)];
        if (SendInput((uint)keys.Length, keys, Marshal.SizeOf<ClipboardInput>()) == keys.Length) return true;
        ClipboardInput[] release = [ClipboardInput.Keyboard(0x43, true), ClipboardInput.Keyboard(0x11, true)];
        SendInput((uint)release.Length, release, Marshal.SizeOf<ClipboardInput>());
        return false;
    }
    private static bool ModifiersDown() => new[] { 0x10, 0x11, 0x12, 0x5B, 0x5C, 0x0D }.Any(k => (GetAsyncKeyState(k) & 0x8000) != 0);

    private sealed class ClipboardBackup : ISelectionClipboardBackup
    {
        private readonly nint owner;
        private readonly List<(uint Format, nint Handle)> formats = [];
        private bool disposed;
        private uint? expectedSequence;
        private readonly Action<string>? report;
        public void RecordSequence(uint sequence) => expectedSequence = sequence;
        public ClipboardBackup(nint owner, Action<string>? report)
        {
            this.owner = owner;
            this.report = report;
            if (!OpenClipboard(owner)) throw new InvalidOperationException("Clipboard busy.");
            try
            {
                uint format = 0;
                long total = 0;
                while (true)
                {
                    format = EnumClipboardFormats(format);
                    if (format == 0)
                    {
                        if (Marshal.GetLastPInvokeError() != 0) throw new InvalidOperationException("The full clipboard could not be backed up.");
                        break;
                    }
                    // GDI/metafile/private handles are not HGLOBAL. Never empty a clipboard we
                    // cannot faithfully restore. DIB/DIBV5, files, HTML, RTF and registered data work.
                    if (format is 2 or 0x82)
                    {
                        nint bitmap = CopyImage(GetClipboardData(format), 0, 0, 0, 0x2000);
                        if (bitmap == 0) throw new InvalidOperationException("The clipboard image cannot be safely backed up.");
                        formats.Add((format, bitmap));
                        continue;
                    }
                    if (format < 0xC000 && format is not (1 or 4 or 5 or 6 or 7 or 8 or 10 or 11 or 12 or 13 or 15 or 16 or 17 or 0x81))
                        throw new InvalidOperationException("This clipboard format cannot be safely restored. Use the clipboard action instead.");
                    nint original = GetClipboardData(format);
                    nuint size = GlobalSize(original);
                    if (original == 0 || size == 0 || size > 64 * 1024 * 1024 || (total += (long)size) > 64 * 1024 * 1024)
                        throw new InvalidOperationException("The clipboard cannot be safely backed up. Use the clipboard action instead.");
                    nint copy = GlobalAlloc(0x42, size);
                    if (copy == 0) throw new InvalidOperationException("Clipboard backup unavailable.");
                    formats.Add((format, copy));
                    nint source = GlobalLock(original), destination = GlobalLock(copy);
                    try
                    {
                        if (source == 0 || destination == 0) throw new InvalidOperationException("Clipboard backup unavailable.");
                        byte[] bytes = new byte[(int)size]; Marshal.Copy(source, bytes, 0, bytes.Length); Marshal.Copy(bytes, 0, destination, bytes.Length);
                    }
                    finally { if (source != 0) GlobalUnlock(original); if (destination != 0) GlobalUnlock(copy); }
                }
            }
            catch { Free(); throw; }
            finally { CloseClipboard(); }
        }
        public void Dispose() => _ = RestoreAsync();
        public async Task RestoreAsync()
        {
            if (disposed) return;
            disposed = true;
            if (expectedSequence is not { } expected) { Free(); return; }
            bool restored = false;
            try { restored = await Task.Run(async () =>
            {
                var restore = formats.Select((item, index) => (Func<bool>)(() =>
                {
                    if (SetClipboardData(item.Format, item.Handle) == 0) return false;
                    formats[index] = (item.Format, 0);
                    return true;
                })).ToList();
                return await ClipboardRestoreTransaction.RestoreAsync(expected, GetClipboardSequenceNumber,
                    () => OpenClipboard(owner), () => CloseClipboard(), EmptyClipboard, restore, Free,
                    message => System.Diagnostics.Trace.TraceError(message), () => Task.Delay(20)).ConfigureAwait(false);
            }); }
            catch (Exception ex) { System.Diagnostics.Trace.TraceError("Clipboard restore failed: {0}", ex.Message); }
            if (!restored)
            {
                lock (retained) retained.Add(this);
                report?.Invoke("The original clipboard could not be fully restored. The backup is retained until FlowDesk exits.");
            }
        }
        private static readonly List<ClipboardBackup> retained = [];
        private void Free()
        {
            foreach (var item in formats) if (item.Handle != 0)
            { if (item.Format is 2 or 0x82) DeleteObject(item.Handle); else GlobalFree(item.Handle); }
            formats.Clear();
        }
    }
    [DllImport("user32.dll")] private static extern bool IsWindow(nint window);
    [DllImport("user32.dll")] private static extern bool SetForegroundWindow(nint window);
    [DllImport("user32.dll")] private static extern uint SendInput(uint count, ClipboardInput[] keys, int size);
    [DllImport("user32.dll")] private static extern short GetAsyncKeyState(int key);
    [DllImport("user32.dll")] private static extern uint GetClipboardSequenceNumber();
    [DllImport("user32.dll")] private static extern nint GetClipboardOwner();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool OpenClipboard(nint owner);
    [DllImport("user32.dll")] private static extern bool CloseClipboard();
    [DllImport("user32.dll")] private static extern bool EmptyClipboard();
    [DllImport("user32.dll", SetLastError = true)] private static extern uint EnumClipboardFormats(uint format);
    [DllImport("user32.dll")] private static extern nint GetClipboardData(uint format);
    [DllImport("user32.dll")] private static extern nint SetClipboardData(uint format, nint data);
    [DllImport("user32.dll")] private static extern nint CopyImage(nint image, uint type, int width, int height, uint flags);
    [DllImport("gdi32.dll")] private static extern bool DeleteObject(nint data);
    [DllImport("kernel32.dll")] private static extern nuint GlobalSize(nint data);
    [DllImport("kernel32.dll")] private static extern nint GlobalAlloc(uint flags, nuint size);
    [DllImport("kernel32.dll")] private static extern nint GlobalFree(nint data);
    [DllImport("kernel32.dll")] private static extern nint GlobalLock(nint data);
    [DllImport("kernel32.dll")] private static extern bool GlobalUnlock(nint data);
}
