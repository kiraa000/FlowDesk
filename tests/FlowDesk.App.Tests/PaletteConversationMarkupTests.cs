namespace FlowDesk.App.Tests;

public sealed class PaletteConversationMarkupTests
{
    private static string Source(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Views", name));

    [Fact] public void DraftTypingDoesNotEnterTheSearchPipelineAndOnlyComposerEnterSends()
    {
        string window = Source("CommandPaletteWindow.xaml.cs");
        Assert.Contains("if (answer.Visible && !localContentPreview && contentPreview is null) return;", window);
        string answer = Source("CommandPaletteWindow.Ai.cs");
        Assert.Contains("SearchBox.IsReadOnly = visible && localContentPreview", answer);
        Assert.Contains("ReferenceEquals(FocusManager.GetFocusedElement(Root.XamlRoot), SearchBox)", answer);
        Assert.Contains("!e.KeyStatus.WasKeyDown && !answer.Streaming && !ctrl", answer);
        Assert.Contains("ShowAnswerAsync(provider, SearchBox.Text.Trim())", answer);
    }

    [Fact] public void ResetAndCloseClearConversationAndPreviewsUseTheirOwnBody()
    {
        string answer = Source("CommandPaletteWindow.Ai.cs");
        Assert.Contains("ctrl && e.Key == VirtualKey.N", answer);
        Assert.Contains("ReturnFromAnswer(); SetMode(PaletteMode.Ai)", answer);
        Assert.Contains("threadProvider = null", Source("CommandPaletteWindow.xaml.cs"));
        Assert.Contains("ClearAnswerThread()", Source("CommandPaletteWindow.xaml.cs"));
        Assert.Contains("renderedTurns = []; renderedQuestion = null", Source("CommandPaletteWindow.AiMarkdown.cs"));
        Assert.Contains("AnswerThread.Visibility = Visibility.Collapsed", Source("CommandPaletteWindow.ContentAi.cs"));
        string markup = Source("CommandPaletteWindow.xaml");
        Assert.Contains("New question (Ctrl+N)", markup);
        Assert.Contains("x:Name=\"AnswerThread\"", markup);
    }

    [Fact] public void MarkdownUsesNativeLinksWithSafetyCheckAndStaticThemedMarkupOnly()
    {
        string renderer = Source("CommandPaletteWindow.AiMarkdown.cs");
        Assert.Contains("AiMarkdown.SafeLink(url)", renderer);
        Assert.Contains("link.Click +=", renderer);
        Assert.Contains("Launcher.LaunchUriAsync(new Uri(url))", renderer);
        Assert.Contains("new Run { Text = span.Text }", renderer);
        Assert.Contains("ThemeResource TextFillColorPrimaryBrush", renderer);
        Assert.Contains("ThemeResource DividerStrokeColorDefaultBrush", renderer);
        Assert.DoesNotContain("XamlReader.Load(span", renderer);
        Assert.DoesNotContain("WebView", renderer);
    }
}
