using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;

namespace FlowDesk.Core.Tests;

/// <summary>"Arrange open windows" must never place one window exactly on another, even when the
/// workspace has more windows than the preset has zones.</summary>
public sealed class LayoutArrangeTests
{
    public static IEnumerable<object[]> Counts()
    {
        foreach (var preset in Enum.GetValues<LayoutPreset>())
            for (int count = 1; count <= 6; count++)
                yield return [preset, count];
    }

    [Theory]
    [MemberData(nameof(Counts))]
    public void Every_window_gets_its_own_non_overlapping_rect(LayoutPreset preset, int count)
    {
        var rects = LayoutEngine.Compute(preset, count);
        Assert.Equal(count, rects.Count);
        Assert.All(rects, r => Assert.True(r.X >= 0 && r.Y >= 0 && r.X + r.W <= 1.000001 && r.Y + r.H <= 1.000001
            && r.W > 0 && r.H > 0));
        for (int i = 0; i < rects.Count; i++)
            for (int j = i + 1; j < rects.Count; j++)
                Assert.True(OverlapArea(rects[i], rects[j]) < 1e-9,
                    $"{preset} with {count} windows: windows {i} and {j} overlap.");
    }

    private static double OverlapArea(FractionRect a, FractionRect b)
    {
        double width = Math.Max(0, Math.Min(a.X + a.W, b.X + b.W) - Math.Max(a.X, b.X));
        double height = Math.Max(0, Math.Min(a.Y + a.H, b.Y + b.H) - Math.Max(a.Y, b.Y));
        return width * height;
    }
}
