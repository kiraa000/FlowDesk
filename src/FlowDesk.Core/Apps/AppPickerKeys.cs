namespace FlowDesk.Core.Apps;

/// <summary>Keyboard rule for the app picker list, kept free of WinUI so it is unit-testable.</summary>
public static class AppPickerKeys
{
    public const int NoSelection = -1;

    /// <summary>
    /// Down from the search box selects the first row in single mode. In multiple mode it must only
    /// move focus: selecting row 0 would replace the Ctrl-clicked apps that are still being chosen.
    /// </summary>
    public static int DownSelection(bool multiple, int count) => multiple || count <= 0 ? NoSelection : 0;
}
