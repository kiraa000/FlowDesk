using System.Runtime.InteropServices;

namespace FlowDesk.App.Services;

internal sealed record ExpansionTarget(nint Window, nint Focus, uint Process, string Element)
{
    public static ExpansionTarget? Read(string? expectedSuffix = null)
    {
        nint window = GetForegroundWindow(); uint thread = GetWindowThreadProcessId(window, out uint process);
        if (window == 0 || process == 0 || process == Environment.ProcessId || ClipboardPaste.ElevatedOrUnknown(process)) return null;
        // US keyboard only for now; other layouts/dead keys/IME must never be guessed at.
        if (((long)GetKeyboardLayout(thread) & 0xffff) != 0x0409) return null;
        var info = new GuiInfo { Size = (uint)Marshal.SizeOf<GuiInfo>() };
        if (!GetGUIThreadInfo(thread, ref info) || info.Flags != 0 || info.Focus == 0 || info.Caret == 0) return null;
        if ((GetWindowLongPtrW(info.Focus, -16).ToInt64() & 0x20) != 0) return null; // ES_PASSWORD (conservatively applies to other classes too)
        IAutomation? automation = null; IElement? element = null;
        try
        {
            automation = (IAutomation)Activator.CreateInstance(Type.GetTypeFromCLSID(new("FF48DBA4-60EF-4201-AA87-54103EEF594E"), true)!)!;
            Marshal.ThrowExceptionForHR(automation.GetFocusedElement(out element));
            Marshal.ThrowExceptionForHR(element.GetCurrentPropertyValue(30019, out object password));
            Marshal.ThrowExceptionForHR(element.GetCurrentPropertyValue(30003, out object control));
            Marshal.ThrowExceptionForHR(element.GetCurrentPropertyValue(30008, out object focused));
            if (!FlowDesk.Core.Palette.TextExpansionSafety.AllowsTarget(false, false, password as bool?, focused as bool?,
                control is int type && type == 50004, true, true)) return null;
            if (expectedSuffix is not null && !HasSuffix(element, expectedSuffix)) return null;
            Marshal.ThrowExceptionForHR(element.GetRuntimeId(out int[] id));
            if (id.Length == 0 || GetForegroundWindow() != window) return null;
            return new(window, info.Focus, process, string.Join(',', id));
        }
        catch (Exception) { return null; } // unknown accessibility/password state always disables expansion
        finally { if (element is not null) Marshal.ReleaseComObject(element); if (automation is not null) Marshal.ReleaseComObject(automation); }
    }
    private static bool HasSuffix(IElement element, string suffix)
    {
        object? pattern = null; IRangeArray? ranges = null; ITextRange? range = null;
        try
        {
            Marshal.ThrowExceptionForHR(element.GetCurrentPattern(10014, out pattern)); // UIA_TextPatternId
            Marshal.ThrowExceptionForHR(((ITextPattern)pattern).GetSelection(out ranges));
            Marshal.ThrowExceptionForHR(ranges.GetLength(out int count)); if (count != 1) return false;
            Marshal.ThrowExceptionForHR(ranges.GetElement(0, out range));
            Marshal.ThrowExceptionForHR(range.CompareEndpoints(0, range, 1, out int distance));
            if (distance != 0) return false; // a selection must never be replaced by simulated backspace
            Marshal.ThrowExceptionForHR(range.MoveEndpointByUnit(0, 0, -suffix.Length, out int moved));
            if (moved != -suffix.Length) return false;
            Marshal.ThrowExceptionForHR(range.GetText(suffix.Length + 1, out string text));
            return string.Equals(text, suffix, StringComparison.OrdinalIgnoreCase);
        }
        catch (Exception) { return false; }
        finally
        {
            if (range is not null) Marshal.ReleaseComObject(range);
            if (ranges is not null) Marshal.ReleaseComObject(ranges);
            if (pattern is not null && Marshal.IsComObject(pattern)) Marshal.ReleaseComObject(pattern);
        }
    }
    [ComImport, Guid("30CBE57D-D9D0-452A-AB13-7AC5AC4825EE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IAutomation
    {
        void CompareElements(); void CompareRuntimeIds(); void GetRootElement(); void ElementFromHandle(); void ElementFromPoint();
        [PreserveSig] int GetFocusedElement(out IElement element);
    }
    [ComImport, Guid("D22108AA-8AC5-49A5-837B-37BBB3D7591E"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IElement
    {
        void SetFocus();
        [PreserveSig] int GetRuntimeId([MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_I4)] out int[] runtimeId);
        void FindFirst(); void FindAll(); void FindFirstBuildCache(); void FindAllBuildCache(); void BuildUpdatedCache();
        [PreserveSig] int GetCurrentPropertyValue(int property, [MarshalAs(UnmanagedType.Struct)] out object value);
        void GetCurrentPropertyValueEx(); void GetCachedPropertyValue(); void GetCachedPropertyValueEx();
        void GetCurrentPatternAs(); void GetCachedPatternAs();
        [PreserveSig] int GetCurrentPattern(int patternId, [MarshalAs(UnmanagedType.IUnknown)] out object pattern);
    }
    // Vtable order/GUIDs match Microsoft's UIAutomationClient.h (win32metadata). Unused slots are never called.
    [ComImport, Guid("32EBA289-3583-42C9-9C59-3B6D9A1E9B6A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITextPattern
    {
        void RangeFromPoint(); void RangeFromChild();
        [PreserveSig] int GetSelection(out IRangeArray ranges);
    }
    [ComImport, Guid("CE4AE76A-E717-4C98-81EA-47371D028EB6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IRangeArray
    {
        [PreserveSig] int GetLength(out int length);
        [PreserveSig] int GetElement(int index, out ITextRange range);
    }
    [ComImport, Guid("A543CC6A-F4AE-494B-8239-C814481187A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface ITextRange
    {
        void Clone(); void Compare();
        [PreserveSig] int CompareEndpoints(int sourceEndpoint, ITextRange range, int targetEndpoint, out int comparison);
        void ExpandToEnclosingUnit(); void FindAttribute(); void FindText(); void GetAttributeValue(); void GetBoundingRectangles(); void GetEnclosingElement();
        [PreserveSig] int GetText(int maxLength, [MarshalAs(UnmanagedType.BStr)] out string text);
        void Move();
        [PreserveSig] int MoveEndpointByUnit(int endpoint, int unit, int count, out int moved);
    }
    [StructLayout(LayoutKind.Sequential)] private struct GuiInfo
    {
        public uint Size, Flags; public nint Active, Focus, Capture, MenuOwner, MoveSize, Caret; public int Left, Top, Right, Bottom;
    }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();
    [DllImport("user32.dll")] private static extern uint GetWindowThreadProcessId(nint hwnd, out uint process);
    [DllImport("user32.dll")] private static extern bool GetGUIThreadInfo(uint thread, ref GuiInfo info);
    [DllImport("user32.dll")] private static extern nint GetWindowLongPtrW(nint hwnd, int index);
    [DllImport("user32.dll")] private static extern nint GetKeyboardLayout(uint thread);
}
