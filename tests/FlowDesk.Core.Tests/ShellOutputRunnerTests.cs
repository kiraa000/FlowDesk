using System.Diagnostics;
using System.Text;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

/// <summary>Runs real hidden, harmless cmd.exe commands. No desktop or destructive process is touched.</summary>
public sealed class ShellOutputRunnerTests
{
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("\"unterminated path")]
    [InlineData("cmd\necho no")]
    public async Task MalformedCommandsAreRejectedBeforeAnyProcessStarts(string command)
        => await Assert.ThrowsAsync<ArgumentException>(() => new ShellOutputRunner().RunAsync(command));

    [Fact]
    public async Task EchoShowsLiteralStdoutAndStderr()
    {
        var result = await new ShellOutputRunner().RunAsync("echo hello & echo oops 1>&2");

        Assert.Contains("hello", result.Output, StringComparison.Ordinal);
        Assert.Contains("oops", result.Output, StringComparison.Ordinal);
        Assert.Equal(0, result.ExitCode);
        Assert.False(result.TimedOut);
        Assert.False(result.Cancelled);
        Assert.False(result.Truncated);
        Assert.False(result.OutputClosed);
    }

    [Fact]
    public async Task NonZeroExitCodeIsReported()
    {
        var result = await new ShellOutputRunner().RunAsync("exit /b 3");

        Assert.Equal(3, result.ExitCode);
        Assert.False(result.TimedOut);
        Assert.False(result.Cancelled);
    }

    [Fact]
    public async Task TimeoutKillsTheHiddenProcessAndIsNotReportedAsCancellation()
    {
        long started = Stopwatch.GetTimestamp();
        var result = await new ShellOutputRunner().RunAsync("ping -n 20 127.0.0.1", timeout: TimeSpan.FromMilliseconds(400));

        Assert.True(result.TimedOut);
        Assert.False(result.Cancelled);
        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(10));
    }

    [Fact]
    public async Task CallerCancellationStopsTheHiddenProcess()
    {
        using var cancel = new CancellationTokenSource(TimeSpan.FromMilliseconds(300));
        var result = await new ShellOutputRunner().RunAsync("ping -n 20 127.0.0.1", cancel.Token);

        Assert.True(result.Cancelled);
        Assert.False(result.TimedOut);
    }

    [Fact]
    public async Task DetachedChildWithInheritedPipesDoesNotHoldTheResultAfterTheParentExits()
    {
        // `start /b` lets cmd exit at once while the child keeps the inherited stdout/stderr pipes
        // for ~2 s. The runner must return as soon as the launched command is done, not wait for a
        // detached descendant (and certainly not for the 15 s deadline). The child cleans itself up.
        long started = Stopwatch.GetTimestamp();
        var result = await new ShellOutputRunner().RunAsync("start /b cmd /c ping -n 3 localhost",
            timeout: TimeSpan.FromSeconds(10));
        TimeSpan elapsed = Stopwatch.GetElapsedTime(started);

        Assert.False(result.TimedOut);
        Assert.False(result.Cancelled);
        // The post-exit drain deadline expired while a detached descendant still held a pipe.
        Assert.True(result.OutputClosed);
        Assert.True(elapsed < TimeSpan.FromSeconds(1),
            $"RunAsync waited {elapsed.TotalSeconds:F2}s for a detached child's inherited pipes.");
    }

    [Fact]
    public async Task OutputOverTheCapOnBothStreamsIsTruncatedWithoutDeadlock()
    {
        // ~120 KB per stream: the shared 64 KB budget is exceeded while both pipes keep draining.
        string chunk = new('x', 200);
        // The brackets matter: without them cmd runs the second loop inside the first and prints ~72 MB.
        string command = $"(for /L %i in (1,1,600) do @echo {chunk}) & (for /L %i in (1,1,600) do @echo {chunk} 1>&2)";
        long started = Stopwatch.GetTimestamp();
        var result = await new ShellOutputRunner().RunAsync(command, timeout: TimeSpan.FromSeconds(20));

        Assert.True(result.Truncated);
        Assert.False(result.TimedOut);
        Assert.False(result.Cancelled);
        Assert.InRange(Encoding.UTF8.GetByteCount(result.Output), 1, ShellOutputRunner.MaxOutputBytes);
        Assert.True(Stopwatch.GetElapsedTime(started) < TimeSpan.FromSeconds(15));
    }
}
