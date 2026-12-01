using FlowDesk.Core.Model;

namespace FlowDesk.Core.Placement;

/// <summary>Pure zone mathematics. Every rect is a fraction of the monitor's WORK area, never its full bounds.</summary>
public static class PlacementZones
{
    public static IReadOnlyList<PlacementZone> All { get; } = Enum.GetValues<PlacementZone>();

    public static string Label(PlacementZone zone) => zone switch
    {
        PlacementZone.Full => "Full",
        PlacementZone.LeftHalf => "Left half",
        PlacementZone.RightHalf => "Right half",
        PlacementZone.TopHalf => "Top half",
        PlacementZone.BottomHalf => "Bottom half",
        PlacementZone.TopLeftQuarter => "Top left quarter",
        PlacementZone.TopRightQuarter => "Top right quarter",
        PlacementZone.BottomLeftQuarter => "Bottom left quarter",
        PlacementZone.BottomRightQuarter => "Bottom right quarter",
        PlacementZone.LeftThird => "Left third",
        PlacementZone.CenterThird => "Centre third",
        PlacementZone.RightThird => "Right third",
        _ => throw new ArgumentOutOfRangeException(nameof(zone)),
    };

    public static PixelRect Rect(PlacementZone zone, PixelRect workArea)
    {
        if (workArea.IsEmpty) throw new ArgumentException("A placement needs a nonempty work area.", nameof(workArea));
        var (left, top, right, bottom) = Fractions(zone);
        // Round edges, not sizes, so odd resolutions never leave a crack or overlap.
        return PixelRect.FromLtrb(
            workArea.X + (int)Math.Round(left * workArea.Width),
            workArea.Y + (int)Math.Round(top * workArea.Height),
            workArea.X + (int)Math.Round(right * workArea.Width),
            workArea.Y + (int)Math.Round(bottom * workArea.Height));
    }

    private static (double Left, double Top, double Right, double Bottom) Fractions(PlacementZone zone) => zone switch
    {
        PlacementZone.Full => (0, 0, 1, 1),
        PlacementZone.LeftHalf => (0, 0, 0.5, 1),
        PlacementZone.RightHalf => (0.5, 0, 1, 1),
        PlacementZone.TopHalf => (0, 0, 1, 0.5),
        PlacementZone.BottomHalf => (0, 0.5, 1, 1),
        PlacementZone.TopLeftQuarter => (0, 0, 0.5, 0.5),
        PlacementZone.TopRightQuarter => (0.5, 0, 1, 0.5),
        PlacementZone.BottomLeftQuarter => (0, 0.5, 0.5, 1),
        PlacementZone.BottomRightQuarter => (0.5, 0.5, 1, 1),
        PlacementZone.LeftThird => (0, 0, 1.0 / 3, 1),
        PlacementZone.CenterThird => (1.0 / 3, 0, 2.0 / 3, 1),
        PlacementZone.RightThird => (2.0 / 3, 0, 1, 1),
        _ => throw new ArgumentOutOfRangeException(nameof(zone)),
    };
}
