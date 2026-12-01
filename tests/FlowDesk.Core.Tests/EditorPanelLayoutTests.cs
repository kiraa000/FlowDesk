using FlowDesk.Core.Layout;

namespace FlowDesk.Core.Tests;

public sealed class EditorPanelLayoutTests
{
    [Theory]
    [InlineData(0, false, 0, 0, EditorPanelLayout.BelowListHeight)]
    [InlineData(599, false, 599, 599, EditorPanelLayout.BelowListHeight)]
    [InlineData(600, true, 240, 336, EditorPanelLayout.BesideListHeight)]
    [InlineData(668, true, 240, 404, EditorPanelLayout.BesideListHeight)] // 1284 px window at 125 % scale
    [InlineData(899, true, 240, 635, EditorPanelLayout.BesideListHeight)]
    [InlineData(900, true, 280, 596, EditorPanelLayout.BesideListHeight)]
    [InlineData(1216, true, 280, 912, EditorPanelLayout.BesideListHeight)]
    [InlineData(1280, true, 280, 976, EditorPanelLayout.BesideListHeight)]
    [InlineData(2560, true, 280, 2256, EditorPanelLayout.BesideListHeight)]
    public void Width_decides_side_panel_and_short_list(double width, bool beside,
        double panelWidth, double canvasWidth, double listHeight)
    {
        var layout = EditorPanelLayout.ForWidth(width);
        Assert.Equal(beside, layout.PanelBeside);
        Assert.Equal(panelWidth, layout.PanelWidth);
        Assert.Equal(canvasWidth, layout.CanvasWidth);
        Assert.Equal(listHeight, layout.AppListHeight);
    }

    [Fact]
    public void Never_returns_negative_widths() =>
        Assert.Equal(new EditorPanelLayout(false, 0, 0, EditorPanelLayout.BelowListHeight),
            EditorPanelLayout.ForWidth(-10));
}
