using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace FlowDesk.App.Views;

/// <summary>
/// Host for page content inside a ScrollViewer. The old ScrollViewer centres its content by the
/// measured extent and then arranges it at its MaxWidth, so a MaxWidth page panel drifts right and
/// clips on wide windows (microsoft-ui-xaml#4619). This panel reports the viewport width instead,
/// and arranges its single child at min(viewport, child.MaxWidth + margins), centred. Vertical
/// scrolling, focus scrolling and the child's own layout are unchanged.
/// </summary>
public sealed class PageScrollPanel : Grid
{
    protected override Size MeasureOverride(Size availableSize)
    {
        double width = 0, height = 0;
        foreach (var child in Children)
        {
            child.Measure(new Size(availableSize.Width, double.PositiveInfinity));
            width = Math.Max(width, child.DesiredSize.Width);
            height = Math.Max(height, child.DesiredSize.Height);
        }
        return new Size(double.IsInfinity(availableSize.Width) ? width : availableSize.Width, height);
    }

    protected override Size ArrangeOverride(Size finalSize)
    {
        foreach (var child in Children.OfType<FrameworkElement>())
        {
            double slot = SlotWidth(child, finalSize.Width);
            double left = (finalSize.Width - slot) / 2;
            child.Arrange(new Rect(left, 0, slot, Math.Max(child.DesiredSize.Height, finalSize.Height)));
        }
        return finalSize;
    }

    private static double SlotWidth(FrameworkElement child, double available)
    {
        double max = child.MaxWidth;
        if (double.IsNaN(max) || double.IsInfinity(max)) return available;
        return Math.Min(available, max + child.Margin.Left + child.Margin.Right);
    }
}
