using System.Runtime.InteropServices;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>
/// Explicit, read-only UIA selection read. The caller bounds its wait to 700 ms; a stuck provider
/// retains the single-flight guard until its worker really exits. No clipboard, activation or ValuePattern.
/// </summary>
internal sealed class UiaSelectionReader
{
    private int busy;
    public async Task<string?> ReadAsync(SelectionTarget target, CancellationToken token)
        => (await RunAsync(target, token, null)).Text;
    /// <summary>Confirms that an accepted paste left exactly the inserted text at the caret.</summary>
    public async Task<bool> VerifyInsertedAsync(SelectionTarget target, string text, CancellationToken token)
    {
        if (text.Length is 0 or > 64000) return false;
        string expected = Normalize(text);
        try
        {
            bool confirmed = await PasteVerification.VerifyAsync(() => RunAsync(target, token, expected), expected, token);
            new SelectionDiagnostics().Mark(confirmed ? SelectionStage.PasteAccepted : SelectionStage.PasteUnconfirmed);
            return confirmed;
        }
        catch (Exception) { return false; }
    }
    private static string Normalize(string value) => value.Replace("\r\n", "\n", StringComparison.Ordinal);
    private Task<PasteReadResult> RunAsync(SelectionTarget target, CancellationToken token, string? inserted)
    {
        var trace = new SelectionDiagnostics(); trace.Mark(SelectionStage.UiaStart);
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) { trace.Mark(SelectionStage.UiaBusy); return Task.FromResult(new PasteReadResult(PasteReadState.Unavailable)); }
        // Do not pass a cancellation token to Task.Run: even a queued cancelled read must release busy.
        return Task.Run(() =>
        {
            try
            {
                token.ThrowIfCancellationRequested();
                bool noPattern = false;
                string? text = ReadCore(target, token, trace, inserted, ref noPattern);
                return new PasteReadResult(text is not null ? PasteReadState.Read : noPattern ? PasteReadState.NoTextPattern : PasteReadState.Unavailable, text);
            }
            catch (Exception) { trace.Mark(SelectionStage.UiaError); return new PasteReadResult(PasteReadState.Unavailable); }
            finally { Volatile.Write(ref busy, 0); }
        });
    }

    /// <summary>The target thread's focused HWND, captured before the palette takes the foreground.</summary>
    public static nint CaptureFocusWindow(nint window)
    {
        uint thread = GetWindowThreadProcessId(window, out _);
        var gui = new GuiInfo { Size = (uint)Marshal.SizeOf<GuiInfo>() };
        return thread != 0 && GetGUIThreadInfo(thread, ref gui) && gui.Focus != 0 && GetAncestor(gui.Focus, 2) == window ? gui.Focus : 0;
    }
    private static string? ReadCore(SelectionTarget target, CancellationToken token, SelectionDiagnostics trace, string? inserted, ref bool noPattern)
    {
        uint thread = GetWindowThreadProcessId(target.Window, out uint process);
        if (thread == 0 || process != target.Process || ClipboardPaste.ElevatedOrUnknown(process)) { trace.Mark(SelectionStage.TargetUnavailable); return null; }
        var gui = new GuiInfo { Size = (uint)Marshal.SizeOf<GuiInfo>() };
        bool hasGui = GetGUIThreadInfo(thread, ref gui);
        if (hasGui && (gui.Flags & 0x1E) != 0) { trace.Mark(SelectionStage.GuiFocusUnavailable); return null; }
        if (!hasGui || gui.Focus == 0 || GetAncestor(gui.Focus, 2) != target.Window)
        {
            // A background GUI thread may report no focus. The HWND saved before the palette opened is
            // still the control that owns the retained selection; search only its subtree.
            trace.Mark(SelectionStage.GuiFocusUnavailable);
            gui.Focus = target.FocusWindow;
            if (gui.Focus == 0 || GetAncestor(gui.Focus, 2) != target.Window) { trace.Mark(SelectionStage.FocusChanged); return null; }
            trace.Mark(SelectionStage.SavedFocusUsed);
        }

        IUIAutomation? automation = null;
        IUIAutomationElement? nativeFocus = null, focused = null;
        object? condition = null;
        try
        {
            automation = (IUIAutomation?)Activator.CreateInstance(Type.GetTypeFromCLSID(new("ff48dba4-60ef-4201-aa87-54103eef594e"), true)!);
            if (automation is null) { trace.Mark(SelectionStage.TargetUnavailable); return null; }
            // Global GetFocusedElement would read the PALETTE. The target GUI thread retains its
            // focused HWND while inactive; search only that HWND's UIA subtree, never the whole desktop.
            automation.ElementFromHandle(gui.Focus, out nativeFocus);
            if (nativeFocus is null) { trace.Mark(SelectionStage.NativeFocusUnresolved); return null; }
            trace.Mark(SelectionStage.NativeFocusResolved);
            // First try the retained native Edit itself. HasKeyboardFocus is usually false after
            // the palette activates; it is not a prerequisite for reading a retained selection.
            string? text = ReadElement(nativeFocus, token, trace, inserted, ref noPattern);
            if (text is null)
            {
                automation.CreatePropertyCondition(30008, true, out condition); // HasKeyboardFocus
                nativeFocus.FindFirst(4, condition, out focused); // descendants (web/native hosted controls)
                if (focused is not null)
                {
                    trace.Mark(SelectionStage.FocusedChildResolved);
                    bool childNoPattern = false;
                    text = ReadElement(focused, token, trace, inserted, ref childNoPattern);
                    noPattern &= childNoPattern;
                }
            }
            if (GetWindowThreadProcessId(target.Window, out uint currentProcess) == 0 || currentProcess != target.Process)
            { noPattern = false; trace.Mark(SelectionStage.FocusChanged); return null; }
            trace.Mark(text is null ? SelectionStage.PatternUnavailable : SelectionStage.UiaSuccess);
            return text;
        }
        finally { Release(focused); Release(condition); Release(nativeFocus); Release(automation); }
    }
    private static string? ReadElement(IUIAutomationElement element, CancellationToken token, SelectionDiagnostics trace, string? inserted, ref bool noPattern)
    {
        noPattern = false;
        token.ThrowIfCancellationRequested();
        element.GetCurrentPropertyValue(30019, out object password); // IsPassword; unknown fails closed
        if (password is not bool isPassword) { trace.Mark(SelectionStage.PasswordUnknown); return null; }
        if (isPassword) { trace.Mark(SelectionStage.PasswordProtected); return null; }
        bool available = false;
        string? text = ReadSelectedRange(element, 10014, token, trace, inserted, ref available);
        text ??= ReadSelectedRange(element, 10024, token, trace, inserted, ref available);
        noPattern = !available;
        return text;
    }

    private static string? ReadSelectedRange(IUIAutomationElement element, int patternId, CancellationToken token, SelectionDiagnostics trace, string? inserted, ref bool available)
    {
        object? pattern = null;
        ISelectionTextRangeArray? ranges = null;
        ISelectionTextRange? range = null;
        try
        {
            element.GetCurrentPattern(patternId, out pattern);
            if (pattern is not ISelectionTextPattern textPattern) return null;
            available = true;
            textPattern.GetSelection(out ranges);
            trace.Mark(SelectionStage.SelectionRanges);
            // Multiple disjoint ranges have app-specific copy semantics: let Ctrl+C handle those.
            if (ranges.Length != 1) return null;
            range = ranges.GetElement(0);
            range.CompareEndpoints(0, range, 1, out int distance); // Start vs End: collapsed is NOT text.
            if (inserted is not null)
            {
                // A successful paste leaves a collapsed caret at the end of the inserted text. Try the
                // LF count first, then CRLF (Win32 edits usually expand LF); a control that keeps the
                // pasted text selected is also accepted.
                if (distance != 0) return ReadTail(ranges, 0, trace, token, inserted.Length + 2);
                Release(range); range = null;
                foreach (int characters in new[] { inserted.Length, inserted.Length + inserted.Count(c => c == '\n') })
                {
                    token.ThrowIfCancellationRequested();
                    range = ranges.GetElement(0);
                    range.CompareEndpoints(0, range, 1, out int spread);
                    if (spread != 0) { Release(range); range = null; continue; }
                    range.MoveEndpointByUnit(0, 0, -characters, out int moved);
                    if (moved != -characters) { Release(range); range = null; continue; }
                    range.GetText(characters + 2, out string tail);
                    token.ThrowIfCancellationRequested();
                    if (Normalize(tail) == inserted) { trace.Mark(SelectionStage.TextRead); return Normalize(tail); }
                    Release(range); range = null;
                }
                return ""; // A readable caret whose tail did not match is a positive mismatch.
            }
            if (distance == 0) { trace.Mark(SelectionStage.CollapsedRange); return null; }
            token.ThrowIfCancellationRequested();
            range.GetText(AiTextSubmission.MaxCharacters + 1, out string text);
            trace.Mark(SelectionStage.TextRead);
            token.ThrowIfCancellationRequested();
            return string.IsNullOrWhiteSpace(text) ? null : text;
        }
        catch (OperationCanceledException) { throw; }
        catch (COMException ex) when (pattern is null && ex.HResult == unchecked((int)0x80040204))
        { trace.Mark(SelectionStage.PatternUnavailable); return null; } // UIA_E_NOTSUPPORTED: explicitly no pattern
        catch (Exception) { available = true; trace.Mark(SelectionStage.PatternUnavailable); return null; }
        finally { Release(range); Release(ranges); Release(pattern); }
    }
    private static string? ReadTail(ISelectionTextRangeArray ranges, int index, SelectionDiagnostics trace, CancellationToken token, int maximum)
    {
        ISelectionTextRange? range = null;
        try
        {
            range = ranges.GetElement(index);
            range.GetText(maximum, out string text);
            trace.Mark(SelectionStage.TextRead);
            token.ThrowIfCancellationRequested();
            return text;
        }
        finally { Release(range); }
    }
    private static void Release(object? value)
    {
        if (value is null || !Marshal.IsComObject(value)) return;
        try { Marshal.ReleaseComObject(value); } catch (Exception) { }
    }
    [StructLayout(LayoutKind.Sequential)]
    private struct GuiInfo
    {
        public uint Size, Flags;
        public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret;
        public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint window, out uint process);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    [DllImport("user32.dll")] private static extern nint GetAncestor(nint window, uint flags);
}
