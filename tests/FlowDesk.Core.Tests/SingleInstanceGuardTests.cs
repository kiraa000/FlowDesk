using FlowDesk.Core.Platform;

namespace FlowDesk.Core.Tests;

public sealed class SingleInstanceGuardTests
{
    [Theory]
    [InlineData(true, true, LaunchDecision.Start)]
    [InlineData(true, false, LaunchDecision.Duplicate)]
    [InlineData(false, true, LaunchDecision.Redirect)]
    [InlineData(false, false, LaunchDecision.Redirect)]
    public void SameExeRedirectStaysAndASecondFolderOwnerIsDuplicated(bool appInstancePrimary, bool folderLockHeld, LaunchDecision expected)
        => Assert.Equal(expected, SingleInstanceGuard.Decide(appInstancePrimary, folderLockHeld));

    [Fact]
    public void MutexNameIsSessionLocalAndScopedToTheUser()
        => Assert.Equal(@"Local\FlowDesk-S-1-5-21-1-single", SingleInstanceGuard.MutexName("S-1-5-21-1"));

    [Fact]
    public async Task SecondOwnerInTheSameProcessFailsUntilTheFirstReleases()
    {
        string name = SingleInstanceGuard.MutexName("test-" + Guid.NewGuid().ToString("N"));
        using var first = SingleInstanceGuard.TryEnter(name);
        Assert.NotNull(first);
        Assert.True(await Task.Run(() =>
        {
            using var second = SingleInstanceGuard.TryEnter(name);
            return second is null;
        }));
        first!.Dispose();
        Assert.True(await Task.Run(() =>
        {
            using var released = SingleInstanceGuard.TryEnter(name);
            return released is not null;
        }));
    }
}
