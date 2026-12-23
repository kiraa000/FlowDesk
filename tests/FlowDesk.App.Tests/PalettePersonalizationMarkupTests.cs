using System.Xml.Linq;

namespace FlowDesk.App.Tests;

/// <summary>
/// Structural guards for the pins/aliases UI. The window is not instantiated here; native rendering
/// and real keyboard routing are runtime checks, not claimed by these tests.
/// </summary>
public sealed class PalettePersonalizationMarkupTests
{
    private static string AppSource(params string[] parts) =>
        File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", Path.Combine(parts)));

    [Fact]
    public void AliasEditorIsInlineInTheSameSurfaceAndNeverADialog()
    {
        var doc = PaletteMarkupFixture.Load();
        Assert.Empty(doc.Descendants(PaletteMarkupFixture.Xaml + "ContentDialog"));

        var pane = doc.Descendants(PaletteMarkupFixture.Xaml + "Grid")
            .Single(e => (string?)e.Attribute(PaletteMarkupFixture.X + "Name") == "AliasPane");
        Assert.Equal("Collapsed", (string?)pane.Attribute("Visibility"));
        Assert.Equal("Alias editor", (string?)pane.Attribute("AutomationProperties.Name"));

        var title = pane.Descendants(PaletteMarkupFixture.Xaml + "TextBlock")
            .Single(e => (string?)e.Attribute(PaletteMarkupFixture.X + "Name") == "AliasTitle");
        Assert.Equal("{StaticResource BodyStrongTextBlockStyle}", (string?)title.Attribute("Style"));

        var box = pane.Descendants(PaletteMarkupFixture.Xaml + "TextBox")
            .Single(e => (string?)e.Attribute(PaletteMarkupFixture.X + "Name") == "AliasBox");
        Assert.Equal("64", (string?)box.Attribute("MaxLength"));
        Assert.Equal("32", (string?)box.Attribute("MinHeight"));
        Assert.Contains("press Enter", (string?)box.Attribute("PlaceholderText"));
        Assert.Null(box.Attribute("TextChanged")); // typing never dispatches a query

        var buttons = pane.Descendants(PaletteMarkupFixture.Xaml + "Button")
            .ToDictionary(e => (string)e.Attribute(PaletteMarkupFixture.X + "Name")!);
        Assert.Equal("Save", (string?)buttons["SaveAliasButton"].Attribute("Content"));
        Assert.Equal("Remove", (string?)buttons["RemoveAliasButton"].Attribute("Content"));
        Assert.Equal("Cancel", (string?)buttons["CancelAliasButton"].Attribute("Content"));
        Assert.Equal("SaveAlias_Click", (string?)buttons["SaveAliasButton"].Attribute("Click"));
        Assert.Equal("RemoveAlias_Click", (string?)buttons["RemoveAliasButton"].Attribute("Click"));
        Assert.Equal("CancelAlias_Click", (string?)buttons["CancelAliasButton"].Attribute("Click"));
        Assert.All(buttons.Values, button => Assert.Equal("32", (string?)button.Attribute("MinHeight")));
    }

    [Fact]
    public void WindowExposesTheFivePersonalizationCallbacksWithExactNames()
    {
        string source = AppSource("Views", "CommandPaletteWindow.Personalization.cs");

        Assert.Contains("public Func<CommandItem, Task>? TogglePin { get; set; }", source);
        Assert.Contains("public Func<CommandItem, string?, Task>? SetAlias { get; set; }", source);
        Assert.Contains("public Func<string, bool>? IsPinned { get; set; }", source);
        Assert.Contains("public Func<string, string?>? AliasFor { get; set; }", source);
        Assert.Contains("public Func<IReadOnlyList<CommandMatch>, string, PaletteMode, IReadOnlyList<CommandMatch>>? PromoteResults { get; set; }", source);
    }

    [Fact]
    public void DecoratorAppendsPinAndAliasActionsAfterTheOriginalOnes()
    {
        string source = AppSource("Views", "CommandPaletteWindow.Personalization.cs");
        int start = source.IndexOf("private CommandMatch DecorateResult", StringComparison.Ordinal);
        int end = source.IndexOf("private async Task TogglePinAsync", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        string decorate = source[start..end];

        Assert.Contains("NamedActions = [.. item.Actions, .. extras]", decorate);
        Assert.True(decorate.IndexOf("item.Actions", StringComparison.Ordinal) <
            decorate.IndexOf(".. extras", StringComparison.Ordinal));
        Assert.Contains("Shortcut: \"Ctrl+Shift+P\"", decorate);
        Assert.Contains("KeepsPaletteOpen: true", decorate);
        Assert.DoesNotContain("NeedsConfirm: true", decorate);
        Assert.DoesNotContain("RequiresEnter: true", decorate);
        Assert.Contains("!PalettePin.IsEphemeral(item.Kind, item.Id)", decorate); // stable AI command ids support aliases too
        Assert.Contains("(session ? \"Pinned for this session", source); // ephemeral pins are session-only
    }

    [Fact]
    public void CtrlShiftPPinsOnlyTheSelectedResultAndKeepsCtrlKForAnswers()
    {
        string code = AppSource("Views", "CommandPaletteWindow.xaml.cs");

        Assert.Contains("bool shift = (GetKeyState(0x10) & 0x8000) != 0;", code);
        Assert.Contains("if (ctrl && shift && e.Key == VirtualKey.P && !answer.Visible && !outputVisible && panel is null)", code);
        Assert.Contains("if (!e.KeyStatus.WasKeyDown && Results.SelectedItem is PaletteResultRow pinRow) _ = TogglePinAsync(pinRow.Match.Item);", code);
        Assert.Contains("if (ctrl && e.Key == VirtualKey.K)", code);
        Assert.True(code.IndexOf("HandleAnswerKey(e, ctrl)", StringComparison.Ordinal) <
            code.IndexOf("e.Key == VirtualKey.P", StringComparison.Ordinal));
    }

    [Fact]
    public void TypingInHelpStartsANewSearch()
    {
        string code = AppSource("Views", "CommandPaletteWindow.xaml.cs");
        Assert.Contains("Mode == PaletteMode.Help && text.Length > 0) { SetMode(PaletteMode.Commands, text);", code);
    }

    [Fact]
    public void EveryStreamingBatchPromotesBeforeRowsAndPreservesSelection()
    {
        string code = AppSource("Views", "CommandPaletteWindow.xaml.cs");
        int loop = code.IndexOf("await foreach (var matches in QueryMatchesAsync", StringComparison.Ordinal);
        int promote = code.IndexOf("var promoted = PromoteResults is null ? matches : PromoteResults(matches, text, queryMode);", loop, StringComparison.Ordinal);
        int rows = code.IndexOf("var rows = decorated.Select(m => new PaletteResultRow(m)).ToArray();", loop, StringComparison.Ordinal);

        Assert.True(loop >= 0 && promote > loop && rows > promote);
        Assert.Contains("Results.SelectedIndex = PaletteResultMerge.Selection(decorated, selectedId, keepFallback: preserveSelection || selectionMoved || queryMode != PaletteMode.Commands);", code);
    }

    [Fact]
    public void AliasEditorKeysSaveAndReturnAndTypingNeverRunsAQuery()
    {
        string window = AppSource("Views", "CommandPaletteWindow.xaml.cs");
        string source = AppSource("Views", "CommandPaletteWindow.Personalization.cs");

        Assert.Contains("if (aliasEditorOpen) { HandleAliasEditorKey(e); return; }", window);
        Assert.Contains("if (!e.KeyStatus.WasKeyDown) _ = SaveAliasAsync();", source);
        Assert.Contains("if (!e.KeyStatus.WasKeyDown) CloseAliasEditor(focusSearch: true);", source);
        Assert.Contains("private void HandleAliasEditorKey(KeyRoutedEventArgs e)", source);

        // No query may start while the editor owns input; the guard precedes every dispatch.
        Assert.Contains("if (aliasEditorOpen) return;", window);
        Assert.Contains("if (!IsOpen || opening || changingMode || aliasEditorOpen) return;", window);

        int save = source.IndexOf("private async Task SaveAliasAsync", StringComparison.Ordinal);
        int remove = source.IndexOf("private async Task RemoveAliasAsync", save, StringComparison.Ordinal);
        string saveBody = source[save..remove];
        Assert.Contains("AliasTitle.Text = \"Alias for \" + item.Title;", source);
        Assert.Contains("await SetAlias(item, alias);", saveBody);
        Assert.True(saveBody.IndexOf("CloseAliasEditor(", StringComparison.Ordinal) <
            saveBody.IndexOf("RefreshResults();", StringComparison.Ordinal));
        int removeEnd = source.IndexOf("private void SetAliasBusy", remove, StringComparison.Ordinal);
        Assert.Contains("await SetAlias(item, null);", source[remove..removeEnd]);
    }
}
