using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

public class MonitorFrameLayoutTests
{
    private static MonitorInfo Monitor(string id, int x, int y, int width = 1920, int height = 1080) =>
        new(id, new(x, y, width, height), new(x, y, width, height), false, 96, id, id);

    private static void AssertNoOverlap(IReadOnlyList<MonitorFramePlacement> frames)
    {
        for (int i = 0; i < frames.Count; i++)
            for (int j = i + 1; j < frames.Count; j++)
            {
                double overlapX = Math.Min(frames[i].Left + frames[i].Width, frames[j].Left + frames[j].Width)
                    - Math.Max(frames[i].Left, frames[j].Left);
                double overlapY = Math.Min(frames[i].Top + frames[i].Height, frames[j].Top + frames[j].Height)
                    - Math.Max(frames[i].Top, frames[j].Top);
                Assert.False(overlapX > 0.01 && overlapY > 0.01,
                    $"{frames[i].Monitor.Device} and {frames[j].Monitor.Device} overlap.");
            }
    }

    [Fact]
    public void Side_by_side_frames_keep_the_gap_and_do_not_overlap()
    {
        var layout = MonitorFrameLayout.Arrange([Monitor("A", 0, 0), Monitor("B", 1920, 0)], 1000);
        Assert.False(layout.Compact);
        var a = layout.Frames.Single(f => f.Monitor.Device == "A");
        var b = layout.Frames.Single(f => f.Monitor.Device == "B");
        Assert.Equal(MonitorFrameLayout.Gap, b.Left - (a.Left + a.Width), 3);
        AssertNoOverlap(layout.Frames);
    }

    [Fact]
    public void Stacked_frames_keep_the_gap_and_do_not_overlap()
    {
        var layout = MonitorFrameLayout.Arrange([Monitor("A", 0, 0), Monitor("B", 0, 1080)], 1000);
        Assert.False(layout.Compact);
        var a = layout.Frames.Single(f => f.Monitor.Device == "A");
        var b = layout.Frames.Single(f => f.Monitor.Device == "B");
        Assert.Equal(MonitorFrameLayout.Gap, b.Top - (a.Top + a.Height), 3);
        AssertNoOverlap(layout.Frames);
    }

    [Fact]
    public void Minimum_sizes_never_overlap_a_narrow_canvas()
    {
        var monitors = Enumerable.Range(0, 5).Select(i => Monitor($"D{i}", i * 1920, 0)).ToList();
        var layout = MonitorFrameLayout.Arrange(monitors, MonitorFrameLayout.CompactBreakpoint);
        Assert.False(layout.Compact);
        AssertNoOverlap(layout.Frames);
        Assert.True(layout.Frames.Max(f => f.Left + f.Width) <= MonitorFrameLayout.CompactBreakpoint + 0.01);
    }

    [Fact]
    public void Compact_frames_stack_with_a_gap()
    {
        var layout = MonitorFrameLayout.Arrange([Monitor("A", 0, 0), Monitor("B", 1920, 0)], 600);
        Assert.True(layout.Compact);
        Assert.All(layout.Frames, f => Assert.Equal(0, f.Left));
        var a = layout.Frames.Single(f => f.Monitor.Device == "A");
        var b = layout.Frames.Single(f => f.Monitor.Device == "B");
        Assert.Equal(MonitorFrameLayout.Gap, b.Top - (a.Top + a.Height), 3);
        AssertNoOverlap(layout.Frames);
    }
}
