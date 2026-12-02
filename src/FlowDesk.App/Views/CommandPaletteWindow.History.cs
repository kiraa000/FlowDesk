using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Windows.System;

namespace FlowDesk.App.Views;

internal sealed partial class CommandPaletteWindow
{
    private Guid conversationId = Guid.NewGuid();
    public Func<string, CancellationToken, Task<IReadOnlyList<CommandMatch>>>? ConversationQuery { get; set; }
    public Func<AiConversation, Task>? SaveConversation { get; set; }
    public Func<IAiAnswerProvider>? ConversationProvider { get; set; }
    private void ResetConversationIdentity() => conversationId = Guid.NewGuid();
    private async Task SaveFinishedConversationAsync(IAiAnswerProvider provider)
    {
        if (localContentPreview || SaveConversation is null || provider is not PaletteAiProvider configured) return;
        var turns = answer.Snapshot().Select(AiConversationTurn.FromTurn).ToArray();
        if (turns.Length == 0) return;
        try { await SaveConversation(new(conversationId, DateTimeOffset.UtcNow, configured.Options.Provider.ToString(), configured.Options.Model, turns)); }
        catch (System.Text.Json.JsonException) { if (IsOpen) SetStatus("This conversation could not be saved because its content is unsupported."); }
        catch (Exception) { if (IsOpen) SetStatus("Conversation history could not be saved. Check file access or clear damaged history in Settings."); }
    }
    public Task ReopenConversationAsync(AiConversation conversation)
    {
        if (!IsOpen) return Task.CompletedTask;
        if (contentPreview is not null) ClearContentPreview(notifyClosed: true);
        ClosePreview?.Invoke(); CancelConfirmation(); CloseActions(); query?.Cancel(); generation++;
        ClearAttachments();
        localContentPreview = false;
        CopyCompletedAnswer = false; ReplaceSelectionAnswer = null;
        conversationId = conversation.Id;
        threadProvider = ConversationProvider?.Invoke();
        answerFocusVersion++; answerLoadVersion++;
        SearchBox.Text = "";
        answer.Restore(conversation.Turns.Select(t => t.ToTurn()).ToArray());
        SetStatus("Saved chat · " + conversation.Provider + " · " + conversation.Model);
        SearchBox.Focus(FocusState.Programmatic);
        return Task.CompletedTask;
    }
    private bool HandleNewConversationKey(Microsoft.UI.Xaml.Input.KeyRoutedEventArgs e, bool ctrl)
    {
        if (!ctrl || e.Key != VirtualKey.N || contentPreview is not null || panel is not null || Mode != PaletteMode.Ai) return false;
        e.Handled = true;
        if (!e.KeyStatus.WasKeyDown) NewQuestion_Click(this, new RoutedEventArgs());
        return true;
    }
    private async Task<IReadOnlyList<CommandMatch>> QueryConversationsAsync(string text, CancellationToken token) =>
        ConversationQuery is null ? [] : await ConversationQuery(text, token);
    private static bool HistoryQuery(string text, out string filter)
    {
        string value = text.Trim();
        foreach (string prefix in new[] { "history", "chats" })
        {
            if (value.Equals(prefix, StringComparison.OrdinalIgnoreCase)) { filter = ""; return true; }
            if (value.StartsWith(prefix + " ", StringComparison.OrdinalIgnoreCase)) { filter = value[(prefix.Length + 1)..]; return true; }
        }
        filter = value; return false;
    }
}
