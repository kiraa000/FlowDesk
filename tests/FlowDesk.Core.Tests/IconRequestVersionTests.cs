using FlowDesk.Core.Icons;

namespace FlowDesk.Core.Tests;

public sealed class IconRequestVersionTests
{
    [Fact]
    public void Stale_result_for_a_is_rejected_after_b_starts()
    {
        var version = new IconRequestVersion();

        long a = version.Begin();
        long b = version.Begin();

        Assert.False(version.IsCurrent(a));
        Assert.True(version.IsCurrent(b));
    }

    [Fact]
    public void Old_a_is_rejected_after_a_to_b_to_a()
    {
        var version = new IconRequestVersion();

        long firstA = version.Begin();
        long b = version.Begin();
        long secondA = version.Begin();

        Assert.False(version.IsCurrent(firstA));
        Assert.False(version.IsCurrent(b));
        Assert.True(version.IsCurrent(secondA));
        Assert.NotEqual(firstA, secondA);
    }

    [Fact]
    public void Empty_or_cleared_binding_invalidates_a_pending_completion()
    {
        var version = new IconRequestVersion();

        long pending = version.Begin();
        Assert.True(version.IsCurrent(pending));

        // LoadAsync begins a new request even for an empty binding (clearing the image), and Begin()
        // is the invalidation point: the earlier completion must not paint afterwards.
        long cleared = version.Begin();
        Assert.False(version.IsCurrent(pending));
        Assert.True(version.IsCurrent(cleared));
    }
}
