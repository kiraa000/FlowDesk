namespace FlowDesk.App.Tests;

/// <summary>
/// Source-level guards for the pins/aliases editor and the shell-output lifecycle. These tests
/// read the shipped files and assert their structure and ordering; they do not instantiate the
/// WinUI window or execute any handler, so runtime behaviour is not claimed here.
/// </summary>
public sealed class PalettePersonalizationLifecycleTests
{
    private static string Source(params string[] parts) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", Path.Combine(parts)));

    private static string Between(string source, string start, string end)
    {
        int from = source.IndexOf(start, StringComparison.Ordinal);
        Assert.True(from >= 0, $"Missing '{start}'.");
        int to = source.IndexOf(end, from + start.Length, StringComparison.Ordinal);
        Assert.True(to > from, $"Missing '{end}' after '{start}'.");
        return source[from..to];
    }

    private static string Personalization => Source("Views", "CommandPaletteWindow.Personalization.cs");

    [Fact]
    public void AliasEditorVersionIncrementsWhenTheEditorOpensAndCloses()
    {
        string open = Between(Personalization, "private void OpenAliasEditor", "private void CloseAliasEditor");
        string close = Between(Personalization, "private void CloseAliasEditor", "private void HandleAliasEditorKey");

        Assert.Contains("aliasEditorVersion++;", open);
        Assert.Contains("aliasEditorVersion++;", close);
        // The version must move before the open/close state flips so pending awaits become stale.
        Assert.True(open.IndexOf("aliasEditorVersion++;", StringComparison.Ordinal) <
            open.IndexOf("aliasEditorOpen = true;", StringComparison.Ordinal));
        Assert.True(close.IndexOf("aliasEditorVersion++;", StringComparison.Ordinal) <
            close.IndexOf("aliasEditorOpen = false;", StringComparison.Ordinal));
    }

    [Fact]
    public void AliasVersionIsCapturedBeforeEachCallbackAwait()
    {
        string source = Personalization;
        string save = Between(source, "private async Task SaveAliasAsync", "private async Task RemoveAliasAsync");
        string remove = Between(source, "private async Task RemoveAliasAsync", "private void SetAliasBusy");

        foreach (var (body, call) in new[] { (save, "await SetAlias(item, alias);"), (remove, "await SetAlias(item, null);") })
        {
            int capture = body.IndexOf("long version = aliasEditorVersion;", StringComparison.Ordinal);
            int awaited = body.IndexOf(call, StringComparison.Ordinal);
            Assert.True(capture >= 0 && awaited > capture,
                "The alias version must be captured before the callback await.");
        }
    }

    [Fact]
    public void StalePostAwaitSaveAndRemoveAreGuardedByAliasLeaseCurrent()
    {
        string source = Personalization;
        string save = Between(source, "private async Task SaveAliasAsync", "private async Task RemoveAliasAsync");
        string remove = Between(source, "private async Task RemoveAliasAsync", "private void SetAliasBusy");
        const string lease = "if (!AliasLeaseCurrent(version, item)) return;";

        foreach (var body in new[] { save, remove })
        {
            int awaited = body.IndexOf("await SetAlias(item, ", StringComparison.Ordinal);
            int guarded = body.IndexOf(lease, StringComparison.Ordinal);
            int closed = body.IndexOf("CloseAliasEditor(", StringComparison.Ordinal);
            Assert.Contains(lease, body);
            Assert.True(awaited >= 0 && guarded > awaited && closed > guarded,
                "A stale callback must be dropped before the editor closes.");
        }
    }

    [Fact]
    public void AliasEditorBusyBlocksReentrantSaveAndRemove()
    {
        string source = Personalization;
        string save = Between(source, "private async Task SaveAliasAsync", "private async Task RemoveAliasAsync");
        string remove = Between(source, "private async Task RemoveAliasAsync", "private void SetAliasBusy");
        const string guard = "if (!aliasEditorOpen || aliasEditorBusy || aliasEditorItem is not { } item || SetAlias is null) return;";

        Assert.Contains(guard, save);
        Assert.Contains(guard, remove);
        Assert.True(save.IndexOf("SetAliasBusy(true);", StringComparison.Ordinal) <
            save.IndexOf("await SetAlias(item, alias);", StringComparison.Ordinal));
        Assert.True(remove.IndexOf("SetAliasBusy(true);", StringComparison.Ordinal) <
            remove.IndexOf("await SetAlias(item, null);", StringComparison.Ordinal));
    }

    [Fact]
    public void EnterOnANativeButtonBypassesSave()
    {
        string keys = Between(Personalization, "private void HandleAliasEditorKey", "private void SaveAlias_Click");

        // Enter on Remove/Cancel must activate the focused button, never reach the Save path.
        int button = keys.IndexOf("if (FocusManager.GetFocusedElement(Root.XamlRoot) is Button) return;", StringComparison.Ordinal);
        int handled = keys.IndexOf("e.Handled = true;", StringComparison.Ordinal);
        int save = keys.IndexOf("_ = SaveAliasAsync();", StringComparison.Ordinal);
        Assert.True(button >= 0 && handled > button && save > handled);
    }

    [Fact]
    public void AliasEditorMeasuresItsOwnPaneInsteadOfTheEmptyResultsHeight()
    {
        string open = Between(Personalization, "private void OpenAliasEditor", "private void CloseAliasEditor");

        Assert.Contains("AliasPane.Measure(", open);
        Assert.Contains("AliasPane.DesiredSize.Height", open);
        Assert.Contains("ResizeForHeight(PaletteAnswerLayout.Height(0, AliasPane.DesiredSize.Height", open);
        // The empty-results shell (152 px) is too short for title, input and buttons.
        Assert.DoesNotContain("ResizeForResults(", open);
    }

    [Fact]
    public void PaletteAliasValidationRunsBeforeTheSaveCallback()
    {
        string save = Between(Personalization, "private async Task SaveAliasAsync", "private async Task RemoveAliasAsync");

        int validation = save.IndexOf(
            "if (!PaletteAlias.TryNormalize(alias, item.Id, out _, out string? error))", StringComparison.Ordinal);
        int callback = save.IndexOf("await SetAlias(item, alias);", StringComparison.Ordinal);
        Assert.True(validation >= 0 && callback > validation);
        Assert.Contains("SetStatus(error ?? \"Choose a different alias.\");", save);
    }

    [Fact]
    public void PinEpochAfterTheAwaitDropsNotificationsFromAnOldSession()
    {
        string pin = Between(Personalization, "private async Task TogglePinAsync", "/// <summary>Opens the small inline editor");

        int awaited = pin.IndexOf("await TogglePin(item);", StringComparison.Ordinal);
        int guarded = pin.IndexOf("if (!IsOpen || epoch != openEpoch) return;", StringComparison.Ordinal);
        int notified = pin.IndexOf("SetStatus(personalizationStatus);", StringComparison.Ordinal);
        Assert.True(awaited >= 0 && guarded > awaited && notified > guarded);
        Assert.Contains("long epoch = openEpoch;", pin);
        Assert.Contains(
            "catch { if (IsOpen && epoch == openEpoch) SetStatus(\"The pin could not be changed. Try again.\"); return; }",
            pin);
    }

    [Fact]
    public void ShellOutputNeverLogsErrorsAndCancellationToleratesADisposedSource()
    {
        string output = Source("Views", "CommandPaletteWindow.Output.cs");
        string run = Between(output, "private async Task RunOutputAsync", "private void ApplyOutput");

        // Shell failures can carry command lines and paths, so the catch records only a generic text.
        Assert.DoesNotContain("Log(", run);
        Assert.Contains("catch (Exception) { failure = \"The command could not run.\"; }", run);
        int capture = run.IndexOf("var token = cancel.Token;", StringComparison.Ordinal);
        int scheduled = run.IndexOf("await Task.Run(", StringComparison.Ordinal);
        Assert.True(capture >= 0 && scheduled > capture,
            "The token must be captured before the background run is scheduled.");

        const string safeCancel = "try { cancel?.Cancel(); } catch (ObjectDisposedException) { }";
        string cancelRun = Between(output, "private void CancelOutputRun", "private async void CopyOutput_Click");
        string close = Between(output, "private void CloseOutput()", "private void ResizeForOutput");
        Assert.Contains(safeCancel, cancelRun);
        Assert.Contains(safeCancel, close);
        Assert.DoesNotContain("Log(", cancelRun);
        Assert.DoesNotContain("Log(", close);
    }
}
