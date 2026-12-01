namespace FlowDesk.Core.Layout;

/// <summary>
/// Width decision for the workspace editor's app panel. Beside the monitor canvas at common sizes,
/// below it only when the editor itself is narrow; the app list also gets shorter when below.
/// </summary>
public readonly record struct EditorPanelLayout(bool PanelBeside, double PanelWidth, double CanvasWidth, double AppListHeight)
{
    public const double Gap = 24;
    public const double PanelBreakpoint = 600;
    public const double SidePanelWidth = 280;
    public const double CompactPanelWidth = 240;
    public const double CompactBelow = 900;
    public const double BesideListHeight = 320;
    public const double BelowListHeight = 240;

    public static EditorPanelLayout ForWidth(double editorWidth)
    {
        double width = Math.Max(0, editorWidth);
        if (width < PanelBreakpoint) return new(false, width, width, BelowListHeight);
        double panel = Math.Min(width < CompactBelow ? CompactPanelWidth : SidePanelWidth, Math.Max(0, width - Gap));
        return new(true, panel, Math.Max(0, width - panel - Gap), BesideListHeight);
    }
}
