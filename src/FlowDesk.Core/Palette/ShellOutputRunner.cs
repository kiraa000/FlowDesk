using System.Diagnostics;
using System.Text;

namespace FlowDesk.Core.Palette;

public sealed record ShellOutputResult(string Output, int? ExitCode, bool TimedOut, bool Cancelled, bool Truncated,
    bool OutputClosed = false);

/// <summary>Explicit invocation only. One shared UTF-8 byte budget covers both redirected streams.</summary>
public sealed class ShellOutputRunner
{
    public const int MaxOutputBytes = 64 * 1024;
    public static readonly TimeSpan Timeout = TimeSpan.FromSeconds(15);

    public async Task<ShellOutputResult> RunAsync(string command, CancellationToken token = default,
        TimeSpan? timeout = null)
    {
        if (RunLineParser.Parse(command) is null) throw new ArgumentException("Enter a valid command.", nameof(command));
        token.ThrowIfCancellationRequested();
        var start = new ProcessStartInfo
        {
            FileName = "cmd.exe", UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
            // cmd uses its own /S /C quoting, NOT the CommandLineToArgvW convention of ArgumentList.
            Arguments = "/d /s /c \"" + command + "\""
        };
        using var process = new Process { StartInfo = start };
        using var deadline = new CancellationTokenSource(timeout ?? Timeout);
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(token, deadline.Token);
        using var readerCancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellation.Token);
        var output = new StringBuilder();
        var gate = new object();
        int bytes = 0; bool truncated = false;
        if (!process.Start()) throw new InvalidOperationException("The command could not start.");

        async Task DrainAsync(StreamReader reader)
        {
            char[] buffer = new char[2048];
            try
            {
                while (true)
                {
                    int read = await reader.ReadAsync(buffer.AsMemory(), readerCancellation.Token).ConfigureAwait(false);
                    if (read == 0) break;
                    lock (gate)
                    {
                        // Count Unicode scalars so a cap never splits a surrogate pair.
                        foreach (var rune in new string(buffer, 0, read).EnumerateRunes())
                        {
                            int length = rune.Utf8SequenceLength;
                            if (bytes + length > MaxOutputBytes) { truncated = true; continue; }
                            if (truncated) continue;
                            bytes += length; output.Append(rune.ToString());
                        }
                    }
                    // Continue draining after the cap: a full pipe must never deadlock the child.
                }
            }
            catch (OperationCanceledException) when (readerCancellation.IsCancellationRequested) { }
            catch (IOException) when (readerCancellation.IsCancellationRequested) { }
            catch (ObjectDisposedException) when (readerCancellation.IsCancellationRequested) { }
        }

        var stdout = DrainAsync(process.StandardOutput);
        var stderr = DrainAsync(process.StandardError);
        var readers = Task.WhenAll(stdout, stderr);
        void CloseReaders()
        {
            readerCancellation.Cancel();
            process.StandardOutput.Dispose(); process.StandardError.Dispose();
            _ = readers.ContinueWith(t => { _ = t.Exception; },
                CancellationToken.None, TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
        }
        bool cancelled = false, timedOut = false, outputClosed = false;
        try
        {
            await process.WaitForExitAsync(cancellation.Token).ConfigureAwait(false);
            // Once the shell exits, drain its final pipe buffers, but do not wait for a deliberately
            // detached child to close inherited stdout/stderr. Ordinary children are awaited by cmd.
            try { await readers.WaitAsync(TimeSpan.FromMilliseconds(250), cancellation.Token).ConfigureAwait(false); }
            catch (TimeoutException) { outputClosed = true; CloseReaders(); }
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
        {
            cancelled = token.IsCancellationRequested; timedOut = !cancelled;
            try { process.Kill(entireProcessTree: true); }
            catch (InvalidOperationException) { }
            catch (System.ComponentModel.Win32Exception) { }
            cancellation.Cancel();
            // A detached descendant may keep an inherited pipe open after cmd has exited.
            // Native pipe reads are not guaranteed to honour cancellation: never re-await them
            // without a deadline. Closing the readers releases the handles; observe late faults.
            CloseReaders();
        }
        finally
        {
            // Also stops readers if waiting/starting failed unexpectedly. Never leave a hidden live child.
            if (!process.HasExited)
            {
                try { process.Kill(entireProcessTree: true); }
                catch (InvalidOperationException) { }
                catch (System.ComponentModel.Win32Exception) { }
            }
            cancellation.Cancel();
        }
        lock (gate) return new(output.ToString(), process.HasExited ? process.ExitCode : null, timedOut, cancelled, truncated, outputClosed);
    }
}
