using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

/// <summary>Focused source/markup guards for the TASK-071 live-check fixes.</summary>
public sealed class Task071MarkupTests
{
    private static string App(params string[] parts) => File.ReadAllText(Path.Combine([AppContext.BaseDirectory, "AppSources", .. parts]));
    private static string Fixture(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", name));

    [Fact]
    public void AnswerViewAndHistoryShowTheActionLabelNotTheInternalPrompt()
    {
        string thread = App("Views", "CommandPaletteWindow.AiMarkdown.cs");
        Assert.Contains("turn.ShownQuestion", thread);
        Assert.Contains("answer.ShownQuestion", thread);
        string ai = App("Views", "CommandPaletteWindow.Ai.cs");
        Assert.Contains("answer.ShownQuestion", ai);
        string selection = App("Services", "CommandPaletteService.Selection.cs");
        Assert.Contains("AiQuestionDisplay.Label(submission.Title, submission.Text)", selection);
        string commands = App("Services", "CommandPaletteService.AiCommands.cs");
        Assert.Contains("AiQuestionDisplay.Label(\"AI · \" + command.Name", commands);
        string content = App("Services", "CommandPaletteService.Content.cs");
        Assert.Contains("AiQuestionDisplay.Label(submission.Title, submission.Text)", content);
    }

    [Fact]
    public void PasteIntoUsesTheSharedFriendlyAppName()
    {
        string source = App("Services", "CommandPaletteService.AnswerActions.cs");
        Assert.Contains("services.Windows.Get(window)", source);
        Assert.Contains("WorkspaceCapture.DisplayName(info)", source);
        Assert.Contains("TargetAppName(target, capturedProcess)", App("Services", "CommandPaletteService.cs"));
    }

    [Fact]
    public void AttachmentChipAndFooterKeepOneLine()
    {
        string xaml = Fixture("CommandPaletteWindow.xaml");
        int status = xaml.IndexOf("x:Name=\"StatusText\"", StringComparison.Ordinal);
        Assert.True(status >= 0);
        string block = xaml[status..xaml.IndexOf("/>", status, StringComparison.Ordinal)];
        Assert.Contains("TextWrapping=\"NoWrap\"", block);
        Assert.Contains("MaxLines=\"1\"", block);
        Assert.DoesNotContain("size checked on send", new AiAttachment("image.png", 0, new FakeSource()).Label);
        Assert.DoesNotContain("OpenCode Go with this model", AiAttachments.Validate(
            [new AiAttachment("image.png", 1, new FakeSource())],
            new AiOptions(provider: AiProviderKind.OpenCodeGo, model: "deepseek-v4.1-flash")));
    }

    private sealed class FakeSource : IAiAttachmentSource
    {
        public Task<byte[]> ReadAsync(int maximumBytes, CancellationToken token) => Task.FromResult(Array.Empty<byte>());
        public Task<byte[]> ResizeImageAsync(byte[] bytes, CancellationToken token) => Task.FromResult(bytes);
    }
}
