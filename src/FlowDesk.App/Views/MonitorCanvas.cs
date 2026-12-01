using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Windows.Foundation;

namespace FlowDesk.App.Views;

/// <summary>
/// Canvas for the monitor frames. It positions children but never reports their extents as its own
/// desired width: a frame rendered while the editor was full width must not keep the page wide after
/// the app panel takes its column.
/// </summary>
public sealed class MonitorCanvas : Canvas
{
    protected override Size MeasureOverride(Size availableSize)
    {
        foreach (var child in Children)
            child.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));
        return new Size(0, double.IsNaN(Height) ? 0 : Height);
    }
}
