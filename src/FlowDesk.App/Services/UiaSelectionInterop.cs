using System.Runtime.InteropServices;

namespace FlowDesk.App.Services;

// Same SDK vtable prefixes as ExpansionTarget's selection/caret probe. No unused slots are called.
[ComImport, Guid("32EBA289-3583-42C9-9C59-3B6D9A1E9B6A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISelectionTextPattern
{
    void RangeFromPoint();
    void RangeFromChild();
    void GetSelection(out ISelectionTextRangeArray ranges);
}
[ComImport, Guid("CE4AE76A-E717-4C98-81EA-47371D028EB6"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISelectionTextRangeArray
{
    int Length { get; }
    [return: MarshalAs(UnmanagedType.Interface)] ISelectionTextRange GetElement(int index);
}
[ComImport, Guid("A543CC6A-F4AE-494B-8239-C814481187A8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ISelectionTextRange
{
    void Clone();
    void Compare();
    void CompareEndpoints(int sourceEndpoint, ISelectionTextRange target, int targetEndpoint, out int distance);
    void ExpandToEnclosingUnit();
    void FindAttribute();
    void FindText();
    void GetAttributeValue();
    void GetBoundingRectangles();
    void GetEnclosingElement();
    void GetText(int maxLength, [MarshalAs(UnmanagedType.BStr)] out string text);
    void Move(int unit, int count, out int moved);
    void MoveEndpointByUnit(int endpoint, int unit, int count, out int moved);
}
