namespace FlowDesk.App.Tests;

public sealed class AiSettingsPreviewWiringTests
{
    private static string Content => File.ReadAllText(Path.Combine(AppContext.BaseDirectory,
        "AppSources", "Services", "CommandPaletteService.Content.cs"));

    [Fact]
    public void Preview_filters_no_op_rows_before_counting_actions_and_does_not_offer_apply_for_an_empty_plan()
    {
        string content = Content;
        int filter = content.IndexOf("AiWindowsSettings.Preview(plan.Decisions, preparedSettings)", StringComparison.Ordinal);
        int count = content.IndexOf("int allowed =", filter, StringComparison.Ordinal);
        Assert.True(filter >= 0 && count > filter);
        Assert.Contains("plan.Decisions.Count == 0 && hadAllowedActions", content);
        Assert.Contains("Already set as requested. Nothing to change.", content);
        Assert.Contains("\"\", \"Esc · Close\", null", content);
        // A theme alias still succeeds if its other half was already set and removed as a no-op.
        Assert.Contains("preparedSettings.Any(c => c.Id is \"app_theme\" or \"windows_theme\")", content);
        Assert.DoesNotContain("preparedSettings.Any(c => c.Id == \"app_theme\") &&", content);
    }

    [Fact]
    public void Undo_success_stays_in_versioned_preview_and_only_failure_notifies_the_main_window()
    {
        string method = Content.Split("private async Task UndoAiSettingsAsync()", StringSplitOptions.None)[1]
            .Split("private IReadOnlyDictionary", StringSplitOptions.None)[0];
        string success = method.Split("catch (Exception)", StringSplitOptions.None)[0];
        Assert.Contains("long version = window.ShowContentPreview", success);
        Assert.Contains("window.UpdateContentPreview(version, new(\"Settings restored.\"", success);
        Assert.Contains("\"Esc · Close\", null", success);
        Assert.DoesNotContain("CloseContentPreview", method);
        Assert.DoesNotContain("notify(", success);
        Assert.Contains("notify(\"Some settings could not be restored.", method);
        Assert.Contains("KeepsPaletteOpen: true, RecordUsage: false", Content);
    }

    [Fact]
    public void Applied_settings_batch_reports_after_escape_instead_of_staying_silent()
    {
        string method = Content.Split("private async Task RunSafePlanAsync(", StringSplitOptions.None)[1]
            .Split("private static IReadOnlyList<AiActionOutcome> AppliedSettingsOutcomes", StringSplitOptions.None)[0];
        // Once the journaled batch starts it must finish and produce a visible result, even after Escape.
        Assert.DoesNotContain("run.Token.ThrowIfCancellationRequested()", method);
        Assert.Contains("AppliedSettingsOutcomes(plan, changes)", method);
        Assert.Contains("if (window.IsContentPreview(version))", method);
        Assert.Contains("notifyNotice(new PaletteNotice(\"Settings changed. \" + summary.Text", method);
        Assert.Contains("Undo AI settings changes", method);
        Assert.Contains("catch (OperationCanceledException) when (changes.Count > 0)", method);
        Assert.Contains("Settings could not be applied.", method);
    }
}
