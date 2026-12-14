using FlowDesk.App.Services;

namespace FlowDesk.App.Tests;

public sealed class FocusReturnPolicyTests
{
    [Fact] public void UsableInvokerWinsWithoutMovingToOtherControls()
    {
        var attempts = new List<string>();
        Assert.True(FocusReturnPolicy.TryRestore(new[] { "Install", "Open", "Website" }, candidate => { attempts.Add(candidate); return true; }));
        Assert.Equal(new[] { "Install" }, attempts);
    }
    [Theory]
    [InlineData("Open")]
    [InlineData("Website")]
    public void DisabledOrHiddenInvokerFallsBackWithinCard(string available)
    {
        var attempts = new List<string>();
        Assert.True(FocusReturnPolicy.TryRestore(new[] { "Install", "Open", "Website" }, candidate =>
        { attempts.Add(candidate); return candidate == available; }));
        Assert.Equal(available == "Open" ? new[] { "Install", "Open" } : new[] { "Install", "Open", "Website" }, attempts);
    }
    [Fact] public void NoUsableCardControlDoesNotFocusUnrelatedNavigation()
    {
        Assert.False(FocusReturnPolicy.TryRestore(new[] { "Install", "Open", "Website" }, _ => false));
        Assert.False(FocusReturnPolicy.TryRestore(Array.Empty<string>(), _ => throw new Exception("No target")));
    }

    [Theory]
    [InlineData(true, true, false, true, false, FocusReturnDecision.Focus)]
    [InlineData(false, true, false, true, false, FocusReturnDecision.Cancel)]  // page gone
    [InlineData(true, false, false, true, false, FocusReturnDecision.Cancel)] // user moved to another page
    [InlineData(true, true, true, true, false, FocusReturnDecision.Cancel)]   // operation still busy
    [InlineData(true, true, false, false, false, FocusReturnDecision.WaitForForeground)] // not foreground
    [InlineData(true, true, false, true, true, FocusReturnDecision.Cancel)]   // user moved to another control
    public void Focus_decision_is_safe_for_every_state(
        bool pageLoaded, bool pageIsCurrent, bool busy, bool foreground, bool moved, FocusReturnDecision expected) =>
        Assert.Equal(expected, FocusReturnPolicy.Decide(pageLoaded, pageIsCurrent, busy, foreground, moved));

    [Fact]
    public void Displaced_focus_is_not_a_user_move()
    {
        var paneToggle = new object();
        Assert.False(FocusReturnPolicy.IsUserMoved(paneToggle, paneToggle));
        Assert.Equal(FocusReturnDecision.Focus,
            FocusReturnPolicy.Decide(true, true, false, true, FocusReturnPolicy.IsUserMoved(paneToggle, paneToggle)));
    }

    [Fact]
    public void User_moved_to_another_control_while_busy_is_a_move_and_cancels()
    {
        var paneToggle = new object();
        var settings = new object();
        Assert.True(FocusReturnPolicy.IsUserMoved(settings, paneToggle));
        Assert.Equal(FocusReturnDecision.Cancel,
            FocusReturnPolicy.Decide(true, true, false, true, FocusReturnPolicy.IsUserMoved(settings, paneToggle)));
    }

    [Fact]
    public void Not_foreground_waits_and_next_activation_can_focus()
    {
        Assert.Equal(FocusReturnDecision.WaitForForeground, FocusReturnPolicy.Decide(true, true, false, false, false));
        Assert.Equal(FocusReturnDecision.Focus, FocusReturnPolicy.Decide(true, true, false, true, false));
    }

    [Fact]
    public void Page_changed_before_activation_cancels()
    {
        Assert.Equal(FocusReturnDecision.Cancel, FocusReturnPolicy.Decide(true, false, false, true, false));
    }
}
