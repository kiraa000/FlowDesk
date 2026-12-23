namespace FlowDesk.App.Tests;

// Structural guard for the WinUI glue; executable decision tests live in PaletteSafetyTests.
public sealed class PaletteExecutionSourceTests
{
    [Fact] public void ConfirmationNamesNotifyRealizedPeersAndFooterExplicitlyEntersContentView()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Views", "CommandPaletteWindow.xaml.cs"));
        Assert.Contains("SetAccessibleName(container, confirmationRow.AutomationName)", source);
        Assert.Contains("AutomationElementIdentifiers.NameProperty, oldName, name", source);
        Assert.Contains("SetAccessibilityView(ConfirmationText, AccessibilityView.Content)", source);
        Assert.Contains("SetAccessibilityView(ConfirmationText, AccessibilityView.Raw)", source);
        Assert.Contains("SetAccessibilityView(KeyboardHint, AccessibilityView.Raw)", source);
        Assert.Contains("SetAccessibilityView(KeyboardHint, AccessibilityView.Content)", source);
        Assert.Contains("StatusText.Visibility = KeyboardHint.Visibility = Visibility.Collapsed", source);
    }
    [Fact] public void ConfirmationUpdatesBothVisibleSurfacesAndForegroundRequestsRequireActualOwnership()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Views", "CommandPaletteWindow.xaml.cs"));
        Assert.Contains("confirmationRow.ConfirmationPrompt = ConfirmationText.Text", source);
        Assert.Contains("ConfirmationText.Visibility = Visibility.Visible", source);
        Assert.Contains("PaletteFocusRules.ShouldHideOnDeactivation(IsOpen, opening, activationPending, foregroundAcquired,", source);
        Assert.Contains("contentPreview?.KeepVisibleOnDeactivation == true", source);
        Assert.DoesNotContain("SetForegroundWindow(hwnd) ||", source);
        Assert.Contains("RequestForegroundWithInputAttachment()", source);
        var doc = PaletteMarkupFixture.Load();
        Assert.Contains(doc.Descendants(PaletteMarkupFixture.Xaml + "TextBlock"), e =>
            (string?)e.Attribute("Text") == "{Binding ConfirmationPrompt}" &&
            (string?)e.Attribute("Visibility") == "{Binding ConfirmationTitleVisibility}");
    }
    [Fact]
    public void EveryUiInvocationUsesTheSharedExecutorAndPanelRowsCarryNoExecutableDelegate()
    {
        string source = File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Views", "CommandPaletteWindow.xaml.cs"));
        Assert.Contains("var target = row.Match.Item;", source);
        Assert.Contains("if (Mode == PaletteMode.Commands) target = SystemCommands.GuardEmptyQuery(target, SearchBox.Text);", source);
        Assert.Contains("executor.InvokeAsync(target, index, input", source);
        Assert.DoesNotContain("await action.Run()", source);
        Assert.Contains("if (panel is { } p) AfterKey(() => RunAsync(p.Target, index, input))", source);
        Assert.Contains("if (panel is { } p) _ = RunAsync(p.Target, Results.Items.IndexOf(row), PaletteInvocation.Pointer)", source);
        Assert.Contains("() => Task.CompletedTask, NamedActions: []", source);
        Assert.Contains("if (executor.IsPending) { refreshAfterConfirmation = true; return; }", source);
    }
    // Work started inside PreviewKeyDown can let a second key message in, which frees XAML's shared event route.
    [Fact]
    public void KeyHandlersNeverStartWorkInsideTheKeyEvent()
    {
        string views = Path.Combine(AppContext.BaseDirectory, "AppSources", "Views");
        string window = File.ReadAllText(Path.Combine(views, "CommandPaletteWindow.xaml.cs"));
        int start = window.IndexOf("private void Root_KeyDown(", StringComparison.Ordinal);
        string handler = window[start..window.IndexOf("private void Results_ItemClick(", start, StringComparison.Ordinal)];
        Assert.DoesNotContain("_ = RunAsync(", handler);
        Assert.Equal(3, handler.Split("AfterKey(() => RunAsync(").Length - 1);
        Assert.Contains("DispatcherQueuePriority.High, () => _ = work()", window);
        Assert.Contains("AfterKey(RunContentPreviewAsync)", File.ReadAllText(Path.Combine(views, "CommandPaletteWindow.ContentAi.cs")));
        string ai = File.ReadAllText(Path.Combine(views, "CommandPaletteWindow.Ai.cs"));
        Assert.Contains("AfterKey(CopyAnswerAsync)", ai);
        Assert.Contains("AfterKey(() => replace(text))", ai);
        Assert.Contains("AfterKey(() => { AttachFile_Click(", File.ReadAllText(Path.Combine(views, "CommandPaletteWindow.Attachments.cs")));
    }
}
