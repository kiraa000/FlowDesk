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
    public async Task SecondOwnerOnAnotherThreadFailsUntilTheFirstReleases()
    {
        string name = SingleInstanceGuard.MutexName("test-" + Guid.NewGuid().ToString("N"));
        using var ownerReady = new ManualResetEventSlim();
        using var release = new ManualResetEventSlim();
        SingleInstanceLock? first = null;
        var owner = new Thread(() =>
        {
            first = SingleInstanceGuard.TryEnter(name);
            ownerReady.Set();
            release.Wait(TimeSpan.FromSeconds(10));
            first?.Dispose(); // a mutex must be released by the thread that owns it
        }) { IsBackground = true };
        owner.Start();
        try
        {
            Assert.True(ownerReady.Wait(TimeSpan.FromSeconds(10)));
            Assert.NotNull(first);
            Assert.True(await Task.Run(() =>
            {
                using var second = SingleInstanceGuard.TryEnter(name);
                return second is null;
            }));
        }
        finally
        {
            release.Set();
            owner.Join(TimeSpan.FromSeconds(10));
        }
        using var released = SingleInstanceGuard.TryEnter(name);
        Assert.NotNull(released);
    }
}
