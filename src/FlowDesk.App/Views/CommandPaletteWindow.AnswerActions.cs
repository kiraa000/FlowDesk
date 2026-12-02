using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FlowDesk.App.Views;

internal sealed partial class CommandPaletteWindow
{
    public Func<string, Task>? PasteAnswerText { get; set; }
    public string PreviousAppName { get; set; } = "previous app";
    private string renderedActionText = "";
    private bool snippetEditorOpen;

    private IReadOnlyList<PaletteAction> ExtendedAnswerActions()
    {
        return AiAnswerActions.Create(answer.Answer, PreviousAppName, answer.Streaming).Select(action =>
            new PaletteAction(action.Title, action.Kind switch
            {
                AiAnswerActionKind.Paste => () => PasteAnswerText?.Invoke(action.Text) ?? Task.CompletedTask,
                AiAnswerActionKind.CopyCode => () => CopyAnswerText?.Invoke(action.Text) ?? Task.CompletedTask,
                _ => () => SaveAnswerSnippetAsync(action.Text, answer.ShownQuestion)
            }, action.Kind == AiAnswerActionKind.Paste ? "\uE77F" : action.Kind == AiAnswerActionKind.CopyCode ? "\uE8C8" : "\uE74E",
            KeepsPaletteOpen: true)).ToArray();
    }

    private async Task SaveAnswerSnippetAsync(string text, string question)
    {
        if (snippetEditorOpen || !IsOpen) return;
        snippetEditorOpen = true;
        try { await ContentSettingsPanel.ShowSnippetEditorAsync(Root.XamlRoot, initialName: AiAnswerActions.SnippetName(question), initialText: text); }
        catch (Exception) { SetStatus("The snippet editor could not open. Try again."); }
        finally { snippetEditorOpen = false; }
    }

    private void RenderAnswerActionButtons()
    {
        bool ready = answer.Visible && !localContentPreview && contentPreview is null && !answer.Streaming && answer.Answer.Length > 0;
        AnswerActionButtons.Visibility = ready ? Visibility.Visible : Visibility.Collapsed;
        if (!ready) { renderedActionText = ""; AnswerActionButtons.Children.Clear(); return; }
        string identity = answer.Question + "\0" + answer.Answer + "\0" + (ReplaceSelectionAnswer is not null);
        if (identity == renderedActionText) return;
        renderedActionText = identity;
        AnswerActionButtons.Children.Clear();
        var extra = ExtendedAnswerActions();
        if (ReplaceSelectionAnswer is { } replace && answer.Status.Length == 0)
            AddAnswerButton(new("Replace selection", () => replace(answer.Answer), "\uE77F", KeepsPaletteOpen: true));
        else if (extra.FirstOrDefault() is { } paste) AddAnswerButton(paste);
        AddAnswerButton(new("Copy", CopyAnswerAsync, "\uE8C8", KeepsPaletteOpen: true));
        var codes = extra.Where(a => a.Title.StartsWith("Copy code", StringComparison.Ordinal)).ToArray();
        if (codes.Length == 1) AddAnswerButton(codes[0]);
        else if (codes.Length > 1)
        {
            var menu = new MenuFlyout();
            foreach (var code in codes)
            {
                var item = new MenuFlyoutItem { Text = code.Title };
                item.Click += async (_, _) => await RunAnswerButtonAsync(code);
                menu.Items.Add(item);
            }
            var button = new Button { Content = "Copy code", Flyout = menu };
            AutomationProperties.SetName(button, "Choose a code block to copy");
            AnswerActionButtons.Children.Add(button);
        }
        if (extra.LastOrDefault() is { } save) AddAnswerButton(save);
    }
    private void AddAnswerButton(PaletteAction action)
    {
        var button = new Button { Content = new TextBlock { Text = action.Title, TextTrimming = TextTrimming.CharacterEllipsis }, MinHeight = 32, MaxWidth = 180 };
        ToolTipService.SetToolTip(button, action.Title);
        AutomationProperties.SetName(button, action.Title);
        button.Click += async (_, _) => await RunAnswerButtonAsync(action);
        AnswerActionButtons.Children.Add(button);
    }
    private async Task RunAnswerButtonAsync(PaletteAction action)
    {
        try { await action.Run(); }
        catch (Exception) { SetStatus("That answer action could not run. Try again."); }
    }
}
