using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.Foundation;
using Windows.System;

namespace FlowDesk.App.Views;

/// <summary>
/// Run-mode output pane. It shares the answer area and is shown only for an explicit
/// "Run and show output" action; typing alone never starts a process. Output is literal text.
/// </summary>
internal sealed partial class CommandPaletteWindow
{
    private readonly ShellOutputRunner outputRunner = new();
    private CancellationTokenSource? outputCancel;
    private long outputVersion;
    private bool outputVisible, outputRunning;
    private string outputBuffer = "";
    public bool OutputVisible => outputVisible;

    /// <summary>
    /// Starts the hidden process and returns immediately: the executor gate must not wait 15 s.
    /// Every newer session, hide, mode change or query cancels this one and blocks its completion.
    /// </summary>
    public Task ShowOutputAsync(string command)
    {
        if (!IsOpen) return Task.CompletedTask;
        if (RunLineParser.Parse(command) is null)
        {
            SetStatus("Enter a valid command.");
            return Task.CompletedTask;
        }
        // The output pane and the AI answer share the body: a visible answer is closed first.
        if (answer.Visible) answer.Close();
        CloseOutput();
        ClosePreview?.Invoke(); CancelConfirmation(); CloseActions(restore: false);
        query?.Cancel(); generation++;
        var cancel = new CancellationTokenSource();
        long version = ++outputVersion;
        outputCancel = cancel;
        outputVisible = true; outputRunning = true; outputBuffer = "";
        OutputCommand.Text = command;
        AutomationProperties.SetName(OutputCommand, "Command " + command);
        OutputText.Text = "";
        OutputPane.Visibility = Visibility.Visible;
        Results.Visibility = Visibility.Collapsed;
        SearchBox.IsReadOnly = true;
        SetOutputStatus("Running - press Esc to cancel", live: false);
        CancelOutputButton.IsEnabled = true;
        CopyOutputButton.IsEnabled = false;
        SetStatus("Command output");
        ResizeForOutput();
        UpdateHint();
        // Focus the selectable text so arrow keys, Ctrl+C and Narrator act on the output, not the read-only search.
        DispatcherQueue.TryEnqueue(() =>
        {
            if (IsOpen && outputVisible) OutputText.Focus(FocusState.Programmatic);
        });
        _ = RunOutputAsync(command, version, cancel);
        return Task.CompletedTask;
    }

    private async Task RunOutputAsync(string command, long version, CancellationTokenSource cancel)
    {
        ShellOutputResult? result = null; string? failure = null;
        // Capture the token before scheduling: CloseOutput may dispose this source while the
        // background run is still unwinding, and the lambda must never read cancel.Token then.
        var token = cancel.Token;
        try { result = await Task.Run(() => outputRunner.RunAsync(command, token)); }
        catch (OperationCanceledException) when (cancel.IsCancellationRequested) { }
        // Never log the exception here: shell failures can carry the command line and file paths.
        catch (Exception) { failure = "The command could not run."; }
        finally { cancel.Dispose(); }
        if (!IsOpen) return;
        DispatcherQueue.TryEnqueue(() => ApplyOutput(version, result, failure));
    }

    private void ApplyOutput(long version, ShellOutputResult? result, string? failure)
    {
        // A completion from an older session (closed, replaced or hidden) never touches the pane.
        if (version != outputVersion || !outputVisible) return;
        outputRunning = false; outputCancel = null;
        CancelOutputButton.IsEnabled = false;
        if (result is null)
        {
            SetOutputStatus(failure ?? "The command could not run.", live: true);
            CopyOutputButton.IsEnabled = outputBuffer.Length > 0;
        }
        else
        {
            outputBuffer = result.Output;
            OutputText.Text = outputBuffer.Length == 0 ? "(no output)" : outputBuffer;
            string status = result.Cancelled ? "Cancelled"
                : result.TimedOut ? $"Timed out after {(int)ShellOutputRunner.Timeout.TotalSeconds} seconds"
                : result.ExitCode is int code ? (code == 0 ? "Finished - exit code 0" : $"Finished - exit code {code}")
                : "Finished";
            if (result.Truncated) status += " - output truncated to 64 KB";
            if (result.OutputClosed) status += " · Detached output closed after command exit";
            SetOutputStatus(status, live: true);
            CopyOutputButton.IsEnabled = outputBuffer.Length > 0;
            OutputScroll.ChangeView(null, 0, null, true);
        }
        // Finished runs must stop advertising "Esc - Cancel" on every path, including failures.
        UpdateHint();
        ResizeForOutput();
    }

    private void SetOutputStatus(string text, bool live)
    {
        OutputStatus.Text = text;
        SetAccessibleName(OutputStatus, text);
        if (live && OutputStatus.IsLoaded)
            FrameworkElementAutomationPeer.CreatePeerForElement(OutputStatus)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void CancelOutput_Click(object sender, RoutedEventArgs e)
    {
        if (!outputRunning) return;
        CancelOutputRun();
        CancelOutputButton.IsEnabled = false;
        SetOutputStatus("Cancelling...", live: true);
    }

    /// <summary>The runner disposes its source in a finally block, so late cancels must tolerate that.</summary>
    private void CancelOutputRun()
    {
        var cancel = outputCancel;
        try { cancel?.Cancel(); } catch (ObjectDisposedException) { }
    }

    private async void CopyOutput_Click(object sender, RoutedEventArgs e)
    {
        if (!outputVisible || outputBuffer.Length == 0) return;
        var copy = CopyAnswerText;
        if (copy is not null) await copy(outputBuffer);
        if (IsOpen && outputVisible && GetForegroundWindow() == hwnd) OutputText.Focus(FocusState.Programmatic);
    }

    /// <summary>Consumes keys while the pane owns the body; native text selection and buttons still work.</summary>
    private bool HandleOutputKey(KeyRoutedEventArgs e)
    {
        if (!outputVisible) return false;
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown)
            {
                // Escape is cancel-then-back while running, and back to results once finished.
                if (outputRunning) CancelOutputRun();
                ReturnFromOutput();
            }
            return true;
        }
        // Tab reaches Copy/Cancel; Enter/Space stay on a focused button. Nothing navigates hidden results.
        return true;
    }

    private void ReturnFromOutput()
    {
        CloseOutput();
        if (!IsOpen) return;
        SearchBox.Focus(FocusState.Programmatic);
        RefreshResults();
    }

    /// <summary>
    /// Runs before answer rendering: a new AI answer takes the shared body from an output pane even
    /// when ShowAnswerAsync is reached while output is visible. The guard makes the change idempotent.
    /// </summary>
    private void CloseOutputForAnswer() { if (answer.Visible && outputVisible) CloseOutput(); }

    /// <summary>Cancels the run and releases the shared body. Safe to call repeatedly and while hidden.</summary>
    private void CloseOutput()
    {
        outputVersion++;
        var cancel = outputCancel;
        outputCancel = null;
        try { cancel?.Cancel(); } catch (ObjectDisposedException) { }
        outputRunning = false;
        if (!outputVisible) return;
        outputVisible = false;
        outputBuffer = "";
        OutputPane.Visibility = Visibility.Collapsed;
        OutputCommand.Text = ""; OutputText.Text = ""; OutputStatus.Text = "";
        CopyOutputButton.IsEnabled = false; CancelOutputButton.IsEnabled = false;
        // Never leave the search read-only after hiding or closing the pane (answers own that state).
        SearchBox.IsReadOnly = answer.Visible;
        if (IsOpen && !answer.Visible && panel is null)
        {
            Results.Visibility = Visibility.Visible;
            ResizeForResults(Results.Items.Count);
        }
        UpdateHint();
    }

    private void ResizeForOutput()
    {
        if (!IsOpen) return;
        double width = Math.Max(1, (Root.ActualWidth > 0 ? Root.ActualWidth : 640) - 26 -
            OutputPane.Padding.Left - OutputPane.Padding.Right);
        var available = new Size(width, double.PositiveInfinity);
        OutputCommand.Measure(available); OutputText.Measure(available);
        OutputButtons.Measure(available);
        if (OutputStatus.Visibility == Visibility.Visible) OutputStatus.Measure(available);
        static double ContentHeight(FrameworkElement element) => Math.Max(0, element.DesiredSize.Height - element.Margin.Top - element.Margin.Bottom);
        double buttons = Math.Max(32, ContentHeight(OutputButtons));
        ResizeForHeight(Math.Min(PaletteAnswerLayout.MaximumHeight, PaletteAnswerLayout.Height(
            ContentHeight(OutputCommand), ContentHeight(OutputText) + buttons + 8,
            OutputStatus.Text.Length > 0 ? ContentHeight(OutputStatus) : 0,
            SearchBox.ActualHeight, ActionsButton.ActualHeight)));
    }
}
