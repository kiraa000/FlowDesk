using System.Xml.Linq;

namespace FlowDesk.App.Tests;

/// <summary>Structural guards for the run-output pane; native rendering is not claimed here.</summary>
public sealed class PaletteOutputMarkupTests
{
    private static string AppSource(params string[] parts) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", Path.Combine(parts)));

    [Fact]
    public void CommandOutputIsAPlainSelectableMonospacePaneInTheSharedBody()
    {
        var pane = PaletteMarkupFixture.Load().Descendants(PaletteMarkupFixture.Xaml + "Grid")
            .Single(e => (string?)e.Attribute(PaletteMarkupFixture.X + "Name") == "OutputPane");

        Assert.Equal("Collapsed", (string?)pane.Attribute("Visibility"));
        Assert.Empty(pane.Descendants(PaletteMarkupFixture.Xaml + "RichTextBlock"));
        var command = pane.Descendants(PaletteMarkupFixture.Xaml + "TextBlock")
            .Single(e => (string?)e.Attribute(PaletteMarkupFixture.X + "Name") == "OutputCommand");
        Assert.Equal("Cascadia Mono", (string?)command.Attribute("FontFamily"));
        var text = pane.Descendants(PaletteMarkupFixture.Xaml + "TextBlock")
            .Single(e => (string?)e.Attribute(PaletteMarkupFixture.X + "Name") == "OutputText");
        Assert.Equal("True", (string?)text.Attribute("IsTextSelectionEnabled"));
        Assert.Equal("Cascadia Mono", (string?)text.Attribute("FontFamily"));
        Assert.Equal("{StaticResource BodyTextBlockStyle}", (string?)text.Attribute("Style"));
        Assert.Null(text.Attribute("FontSize"));
        Assert.Equal("Command output", (string?)text.Attribute("AutomationProperties.Name"));
        var scroll = pane.Descendants(PaletteMarkupFixture.Xaml + "ScrollViewer")
            .Single(e => (string?)e.Attribute(PaletteMarkupFixture.X + "Name") == "OutputScroll");
        Assert.Equal("Disabled", (string?)scroll.Attribute("HorizontalScrollBarVisibility"));
        Assert.Equal("416", (string?)scroll.Attribute("MaxHeight"));
        var status = pane.Descendants(PaletteMarkupFixture.Xaml + "TextBlock")
            .Single(e => (string?)e.Attribute(PaletteMarkupFixture.X + "Name") == "OutputStatus");
        Assert.Equal("Polite", (string?)status.Attribute("AutomationProperties.LiveSetting"));
        Assert.Equal("Command output status", (string?)status.Attribute("AutomationProperties.Name"));
    }

    [Fact]
    public void CopyAndCancelAreNativeSmallControlsWithNarratorNames()
    {
        var pane = PaletteMarkupFixture.Load().Descendants(PaletteMarkupFixture.Xaml + "Grid")
            .Single(e => (string?)e.Attribute(PaletteMarkupFixture.X + "Name") == "OutputPane");
        var copy = pane.Descendants(PaletteMarkupFixture.Xaml + "Button")
            .Single(e => (string?)e.Attribute(PaletteMarkupFixture.X + "Name") == "CopyOutputButton");
        var cancel = pane.Descendants(PaletteMarkupFixture.Xaml + "Button")
            .Single(e => (string?)e.Attribute(PaletteMarkupFixture.X + "Name") == "CancelOutputButton");

        Assert.Equal("Copy output", (string?)copy.Attribute("Content"));
        Assert.Equal("Cancel", (string?)cancel.Attribute("Content"));
        Assert.Equal("32", (string?)copy.Attribute("MinHeight"));
        Assert.Equal("32", (string?)cancel.Attribute("MinHeight"));
        Assert.Equal("Copy command output", (string?)copy.Attribute("AutomationProperties.Name"));
        Assert.Equal("Cancel command", (string?)cancel.Attribute("AutomationProperties.Name"));
    }

    [Fact]
    public void OutputSessionCancelsAndIgnoresStaleCompletionsWithoutMarkdown()
    {
        string source = AppSource("Views", "CommandPaletteWindow.Output.cs");

        Assert.Contains("var token = cancel.Token;", source);
        Assert.Contains("outputRunner.RunAsync(command, token)", source);
        Assert.Contains("if (version != outputVersion || !outputVisible) return;", source);
        Assert.Contains("if (answer.Visible) answer.Close();", source);
        Assert.Contains("cancel?.Cancel();", source);
        Assert.Contains("Results.Visibility = Visibility.Collapsed;", source);
        Assert.Contains("OutputPane.Visibility = Visibility.Collapsed;", source);
        Assert.Contains("OutputText.Text = outputBuffer.Length == 0 ? \"(no output)\" : outputBuffer;", source);
        Assert.DoesNotContain("AiMarkdown", source);
        Assert.DoesNotContain("RichTextBlock", source);
    }

    [Fact]
    public void XamlHooksCancelOutputForHideModeQueryAndEscape()
    {
        string code = AppSource("Views", "CommandPaletteWindow.xaml.cs");

        Assert.Contains("if (HandleOutputKey(e)) return;", code);
        Assert.Contains("answer.Changed += CloseOutputForAnswer;", code);
        Assert.Contains("if (answer.Visible || outputVisible) return;", code);
        Assert.Contains("!answer.Visible && !outputVisible && !aliasEditorOpen && panel is null && Mode == PaletteMode.Commands", code);
        Assert.Contains("if (outputVisible || aliasEditorOpen) return;", code);

        int hide = code.IndexOf("public void HidePalette()", StringComparison.Ordinal);
        string hideBody = code[hide..code.IndexOf("private async Task RetryFocusAsync", hide, StringComparison.Ordinal)];
        Assert.Contains("CloseOutput();", hideBody);

        int mode = code.IndexOf("private void SetMode(PaletteMode requested, string text)", StringComparison.Ordinal);
        string modeBody = code[mode..code.IndexOf("private void ClearClipboard_Click", mode, StringComparison.Ordinal)];
        Assert.Contains("CloseOutput();", modeBody);

        int changed = code.IndexOf("private void SearchBox_TextChanged", StringComparison.Ordinal);
        string changedBody = code[changed..code.IndexOf("public void SetMode(PaletteMode requested)", changed, StringComparison.Ordinal)];
        Assert.Contains("CloseOutput();", changedBody);

        string output = AppSource("Views", "CommandPaletteWindow.Output.cs");
        Assert.Contains("if (outputRunning) CancelOutputRun();", output);
        Assert.Contains("private void CancelOutputRun()", output);
        Assert.Contains("catch (ObjectDisposedException) { }", output);
        Assert.Contains("ReturnFromOutput();", output);
    }

    [Fact]
    public void OutputSessionDisposesItsTokenSourceAndNeverLogsRawShellFailures()
    {
        string source = AppSource("Views", "CommandPaletteWindow.Output.cs");
        int run = source.IndexOf("private async Task RunOutputAsync", StringComparison.Ordinal);
        int apply = source.IndexOf("private void ApplyOutput", run, StringComparison.Ordinal);
        string runBody = source[run..apply];

        // The token is captured before Task.Run: CloseOutput may dispose the source while unwinding.
        Assert.Contains("var token = cancel.Token;", runBody);
        Assert.True(runBody.IndexOf("var token = cancel.Token;", StringComparison.Ordinal) <
            runBody.IndexOf("Task.Run(() => outputRunner.RunAsync(command, token))", StringComparison.Ordinal));
        Assert.Contains("finally { cancel.Dispose(); }", runBody);
        Assert.Contains("failure = \"The command could not run.\";", runBody);
        Assert.DoesNotContain("Log(ex)", runBody);

        int statusStart = source.IndexOf("private void SetOutputStatus", apply, StringComparison.Ordinal);
        string applyBody = source[apply..statusStart];
        Assert.Contains("outputRunning = false; outputCancel = null;", applyBody);
        Assert.Contains("UpdateHint();", applyBody);
        Assert.True(applyBody.IndexOf("UpdateHint();", StringComparison.Ordinal) >
            applyBody.IndexOf("if (result is null)", StringComparison.Ordinal));
    }

    [Fact]
    public void AnswerVisibilityClosesOutputBeforeTheAnswerRenders()
    {
        string code = AppSource("Views", "CommandPaletteWindow.xaml.cs");
        int close = code.IndexOf("answer.Changed += CloseOutputForAnswer;", StringComparison.Ordinal);
        int render = code.IndexOf("answer.Changed += QueueAnswerRender;", StringComparison.Ordinal);
        Assert.True(close >= 0 && render > close);

        string output = AppSource("Views", "CommandPaletteWindow.Output.cs");
        Assert.Contains("private void CloseOutputForAnswer() { if (answer.Visible && outputVisible) CloseOutput(); }", output);
        Assert.Contains("catch (ObjectDisposedException) { }", output); // CloseOutput after a finished run
    }
}
