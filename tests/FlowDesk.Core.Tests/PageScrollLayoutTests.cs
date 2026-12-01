using FlowDesk.Core.Layout;

namespace FlowDesk.Core.Tests;

public sealed class PageScrollLayoutTests
{
    [Theory]
    [InlineData(1920, 1064, 428)]
    [InlineData(1366, 1064, 151)]
    [InlineData(1000, 1000, 0)]
    [InlineData(800, 800, 0)]
    public void MaxWidthPanelUsesTheViewportAndStaysCentred(double viewport, double slot, double left)
    {
        double actualSlot = PageScrollLayout.SlotWidth(viewport, 1000, 32, 32);
        Assert.Equal(slot, actualSlot, 3);
        Assert.Equal(left, PageScrollLayout.Left(viewport, actualSlot), 3);
    }

    [Fact]
    public void UnlimitedChildTakesTheWholeViewport()
    {
        Assert.Equal(1920, PageScrollLayout.SlotWidth(1920, double.NaN, 0, 0));
        Assert.Equal(0, PageScrollLayout.Left(1920, 1920));
    }
}
