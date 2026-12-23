using FlowDesk.Core.Model;

namespace FlowDesk.Core.Layout;

/// <summary>Fixed, resolution-independent zones, ordered left to right then top to bottom.</summary>
public static class ZoneGeometry
{
    public static int Count(ZonePreset preset) => preset switch
    {
        ZonePreset.Full => 1, ZonePreset.Halves or ZonePreset.MainSide => 2,
        ZonePreset.Thirds => 3, ZonePreset.Grid => 4,
        _ => throw new ArgumentOutOfRangeException(nameof(preset)),
    };

    public static PixelRect Rect(ZonePreset preset, int zoneIndex, PixelRect workArea)
    {
        int count = Count(preset);
        if (zoneIndex < 0 || zoneIndex >= count) throw new ArgumentOutOfRangeException(nameof(zoneIndex));
        if (workArea.IsEmpty) throw new ArgumentException("A zone needs a nonempty work area.", nameof(workArea));
        double left, right, top = 0, bottom = 1;
        if (preset == ZonePreset.MainSide)
        { left = zoneIndex == 0 ? 0 : 0.68; right = zoneIndex == 0 ? 0.68 : 1; }
        else
        {
            int columns = preset == ZonePreset.Grid ? 2 : count;
            left = (double)(zoneIndex % columns) / columns;
            right = (double)(zoneIndex % columns + 1) / columns;
            if (preset == ZonePreset.Grid) { top = zoneIndex / 2 * 0.5; bottom = top + 0.5; }
        }
        // Round edges, not widths: odd resolutions must have no cracks or overlaps.
        return PixelRect.FromLtrb(workArea.X + (int)Math.Round(left * workArea.Width),
            workArea.Y + (int)Math.Round(top * workArea.Height),
            workArea.X + (int)Math.Round(right * workArea.Width),
            workArea.Y + (int)Math.Round(bottom * workArea.Height));
    }
}

public sealed record PresetFitResult(ZonePreset Preset, IReadOnlyList<int?> Zones);

public static class PresetFit
{
    /// <summary>
    /// A window joins a zone only when it already nearly fills it. A quarter covers 50% of a half and must not
    /// become one; a snapped window with its invisible borders still scores above 95%.
    /// </summary>
    public const double MinimumFit = 0.8;

    /// <summary>Fit by intersection over union. Unrecognizable freeform windows remain unplaced.</summary>
    public static PresetFitResult Best(IReadOnlyList<PixelRect> windows, PixelRect workArea)
    {
        if (workArea.IsEmpty) throw new ArgumentException("A fit needs a work area.", nameof(workArea));
        var best = new PresetFitResult(ZonePreset.Full, windows.Select(_ => (int?)null).ToArray());
        double bestScore = -1;
        foreach (var preset in Enum.GetValues<ZonePreset>())
        {
            var zones = new List<int?>();
            double total = 0;
            foreach (var window in windows)
            {
                double score = 0; int? selected = null;
                for (int z = 0; z < ZoneGeometry.Count(preset); z++)
                {
                    var rect = ZoneGeometry.Rect(preset, z, workArea);
                    long overlap = rect.Intersect(window).Area;
                    double fit = (double)overlap / Math.Max(1, rect.Area + window.Area - overlap);
                    if (fit > score) { score = fit; selected = z; }
                }
                zones.Add(score >= MinimumFit ? selected : null);
                total += score >= MinimumFit ? score : 0;
            }
            if (total > bestScore) { bestScore = total; best = new(preset, zones); }
        }
        return best;
    }
}
