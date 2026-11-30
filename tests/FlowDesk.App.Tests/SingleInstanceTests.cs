using FlowDesk.App.Services;

namespace FlowDesk.App.Tests;

public sealed class SingleInstanceTests
{
    [Fact]
    public void UnusableLockFileStartsUnlockedInsteadOfRefusing()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            // A folder where the lock file should be: creating the lock fails with access denied, not a sharing violation.
            Directory.CreateDirectory(Path.Combine(folder, "instance.lock"));
            using var instance = SingleInstance.TryOwn(folder, () => { });
            Assert.NotNull(instance);
            Assert.False(instance.HoldsLock);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task LaunchDuringShutdownWaitsForTheOwnerAndThenStarts()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            var closing = SingleInstance.TryOwn(folder, () => throw new InvalidOperationException("closing copy must not activate"));
            Assert.NotNull(closing);
            closing.StopAcceptingActivations();

            Assert.False(SingleInstance.ActivateOwner(folder, TimeSpan.FromMilliseconds(400)));
            _ = Task.Delay(300).ContinueWith(_ => closing.Dispose());
            using var next = await Task.Run(() => SingleInstance.TryOwnAfterOwnerExits(folder, () => { }, TimeSpan.FromSeconds(5)));
            Assert.NotNull(next);
            Assert.True(next.HoldsLock);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task RunningOwnerAcceptsTheHandOver()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using var owner = SingleInstance.TryOwn(folder, () => activated.TrySetResult());
            Assert.NotNull(owner);
            Assert.True(SingleInstance.ActivateOwner(folder));
            await activated.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public void NormalStartHoldsTheLock()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        try
        {
            using var instance = SingleInstance.TryOwn(folder, () => { });
            Assert.NotNull(instance);
            Assert.True(instance.HoldsLock);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task SharedFolderRedirectsSecondLaunchAndAllowsRestart()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        var activation = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        try
        {
            using (var first = SingleInstance.TryOwn(folder, () => activation.TrySetResult()))
            {
                Assert.NotNull(first);
                using var second = SingleInstance.TryOwn(folder, () => { });
                Assert.Null(second);
                SingleInstance.ActivateOwner(folder);
                await activation.Task.WaitAsync(TimeSpan.FromSeconds(5));
            }

            using var restarted = SingleInstance.TryOwn(folder, () => { });
            Assert.NotNull(restarted);
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task ExistingRequestFileDoesNotBlockSubsequentActivations()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        var activated = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        string requestPath = Path.Combine(folder, "activate.request");
        try
        {
            using var first = SingleInstance.TryOwn(folder, () => activated.TrySetResult());
            Assert.NotNull(first);

            // Simulate a leftover request file locked briefly against delete, then released for write.
            File.WriteAllBytes(requestPath, [1]);
            SingleInstance.ActivateOwner(folder);
            await activated.Task.WaitAsync(TimeSpan.FromSeconds(5));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }

    [Fact]
    public async Task StaleRequestFileFromPriorSessionIsIgnoredOnStartup()
    {
        string folder = Directory.CreateTempSubdirectory().FullName;
        string requestPath = Path.Combine(folder, "activate.request");
        int count = 0;
        try
        {
            File.WriteAllBytes(requestPath, [1]);
            File.SetLastWriteTimeUtc(requestPath, DateTime.UtcNow.AddMinutes(-5));

            using var owner = SingleInstance.TryOwn(folder, () => Interlocked.Increment(ref count));
            Assert.NotNull(owner);
            await Task.Delay(100);
            Assert.Equal(0, Volatile.Read(ref count));
            Assert.False(File.Exists(requestPath));
        }
        finally { Directory.Delete(folder, recursive: true); }
    }
}
