using FlowDesk.Core.Layout;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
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
        // A disabled horizontal ScrollMode still measures the content with infinity on some
        // Windows builds. finalSize is then the content extent, not the visible width; use the
        // ScrollViewer's viewport so the same MaxWidth panel stays centred on wide windows.
        double available = ViewportWidth() ?? finalSize.Width;
        foreach (var child in Children.OfType<FrameworkElement>())
        {
            double slot = PageScrollLayout.SlotWidth(available, child.MaxWidth, child.Margin.Left, child.Margin.Right);
            double left = PageScrollLayout.Left(available, slot);
            child.Arrange(new Rect(left, 0, slot, Math.Max(child.DesiredSize.Height, finalSize.Height)));
        }
        return finalSize;
    }

    private double? ViewportWidth()
    {
        DependencyObject? node = this;
        while (node is not null)
        {
            if (node is ScrollViewer scroll && double.IsFinite(scroll.ViewportWidth) && scroll.ViewportWidth > 0)
                return scroll.ViewportWidth;
            node = VisualTreeHelper.GetParent(node);
        }
        return null;
    }
}
