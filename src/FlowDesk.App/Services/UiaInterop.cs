using System.Runtime.InteropServices;

namespace FlowDesk.App.Services;

// Hand-written UI Automation interop. Every member up to the last one called is declared in the SDK
// vtable order (UIAutomationClient.h), with its real signature; members after the last call are omitted.
// Do not reorder these interfaces. A reflection test guards the order (including the Length getter,
// which must not be [PreserveSig]).
[ComImport, Guid("30cbe57d-d9d0-452a-ab13-7ac5ac4825ee"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomation
{
    void CompareElements(IUIAutomationElement el1, IUIAutomationElement el2, out bool areSame);
    void CompareRuntimeIds(nint runtimeId1, nint runtimeId2, out bool areSame);
    void GetRootElement(out IUIAutomationElement root);
    void ElementFromHandle(nint hwnd, out IUIAutomationElement element);
    void ElementFromPoint(POINT pt, out IUIAutomationElement element);
    void GetFocusedElement(out IUIAutomationElement element);
    void GetRootElementBuildCache([MarshalAs(UnmanagedType.Interface)] object cacheRequest, out IUIAutomationElement root);
    void ElementFromHandleBuildCache(nint hwnd, [MarshalAs(UnmanagedType.Interface)] object cacheRequest,
        out IUIAutomationElement element);
    void ElementFromPointBuildCache(POINT pt, [MarshalAs(UnmanagedType.Interface)] object cacheRequest,
        out IUIAutomationElement element);
    void GetFocusedElementBuildCache([MarshalAs(UnmanagedType.Interface)] object cacheRequest,
        out IUIAutomationElement element);
    void CreateTreeWalker([MarshalAs(UnmanagedType.Interface)] object condition,
        [MarshalAs(UnmanagedType.Interface)] out IUIAutomationTreeWalker walker);
    void get_ControlViewWalker([MarshalAs(UnmanagedType.Interface)] out IUIAutomationTreeWalker walker);
    void get_ContentViewWalker([MarshalAs(UnmanagedType.Interface)] out IUIAutomationTreeWalker walker);
    void get_RawViewWalker([MarshalAs(UnmanagedType.Interface)] out IUIAutomationTreeWalker walker);
    void get_RawViewCondition([MarshalAs(UnmanagedType.Interface)] out object condition);
    void get_ControlViewCondition([MarshalAs(UnmanagedType.Interface)] out object condition);
    void get_ContentViewCondition([MarshalAs(UnmanagedType.Interface)] out object condition);
    void CreateCacheRequest([MarshalAs(UnmanagedType.Interface)] out object cacheRequest);
    void CreateTrueCondition([MarshalAs(UnmanagedType.Interface)] out object condition);
    void CreateFalseCondition([MarshalAs(UnmanagedType.Interface)] out object condition);
    void CreatePropertyCondition(int propertyId, [MarshalAs(UnmanagedType.Struct)] object value,
        [MarshalAs(UnmanagedType.Interface)] out object condition);
}

[ComImport, Guid("4042c624-389c-4afc-a630-9df854a541fc"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationTreeWalker
{
    void GetParentElement(IUIAutomationElement element, out IUIAutomationElement parent);
    void GetFirstChildElement(IUIAutomationElement element, out IUIAutomationElement child);
    void GetLastChildElement(IUIAutomationElement element, out IUIAutomationElement child);
    void GetNextSiblingElement(IUIAutomationElement element, out IUIAutomationElement sibling);
    void GetPreviousSiblingElement(IUIAutomationElement element, out IUIAutomationElement sibling);
    void NormalizeElement(IUIAutomationElement element, out IUIAutomationElement normalized);
}

[ComImport, Guid("d22108aa-8ac5-49a5-837b-37bbb3d7591e"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationElement
{
    void SetFocus();
    void GetRuntimeId([MarshalAs(UnmanagedType.SafeArray, SafeArraySubType = VarEnum.VT_I4)] out int[] runtimeId);
    void FindFirst(int scope, [MarshalAs(UnmanagedType.Interface)] object condition,
        [MarshalAs(UnmanagedType.Interface)] out IUIAutomationElement found);
    void FindAll(int scope, [MarshalAs(UnmanagedType.Interface)] object condition,
        [MarshalAs(UnmanagedType.Interface)] out IUIAutomationElementArray found);
    void FindFirstBuildCache(int scope, [MarshalAs(UnmanagedType.Interface)] object condition,
        [MarshalAs(UnmanagedType.Interface)] object cacheRequest, [MarshalAs(UnmanagedType.Interface)] out IUIAutomationElement found);
    void FindAllBuildCache(int scope, [MarshalAs(UnmanagedType.Interface)] object condition,
        [MarshalAs(UnmanagedType.Interface)] object cacheRequest, [MarshalAs(UnmanagedType.Interface)] out IUIAutomationElementArray found);
    void BuildUpdatedCache([MarshalAs(UnmanagedType.Interface)] object cacheRequest,
        [MarshalAs(UnmanagedType.Interface)] out IUIAutomationElement updatedElement);
    void GetCurrentPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object value);
    void GetCurrentPropertyValueEx(int propertyId, [MarshalAs(UnmanagedType.Bool)] bool ignoreDefaultValue,
        [MarshalAs(UnmanagedType.Struct)] out object value);
    void GetCachedPropertyValue(int propertyId, [MarshalAs(UnmanagedType.Struct)] out object value);
    void GetCachedPropertyValueEx(int propertyId, [MarshalAs(UnmanagedType.Bool)] bool ignoreDefaultValue,
        [MarshalAs(UnmanagedType.Struct)] out object value);
    void GetCurrentPatternAs(int patternId, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object pattern);
    void GetCachedPatternAs(int patternId, in Guid iid, [MarshalAs(UnmanagedType.IUnknown)] out object pattern);
    void GetCurrentPattern(int patternId, [MarshalAs(UnmanagedType.IUnknown)] out object pattern);
}

[ComImport, Guid("14314595-b4bc-4055-95f2-58f2e42c9855"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IUIAutomationElementArray
{
    // No [PreserveSig]: the getter returns through the COM [out, retval] pointer and the HRESULT is translated.
    int Length { get; }
    [return: MarshalAs(UnmanagedType.Interface)]
    IUIAutomationElement GetElement(int index);
}

[StructLayout(LayoutKind.Sequential)]
internal struct POINT
{
    public int X;
    public int Y;
}
