using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

internal sealed partial class CommandPaletteService
{
    private EncryptedAiConversationStore? conversationStore;
    private void InitializeConversationHistory()
    {
        conversationStore = new(services.Store.Folder);
        conversationStore.Configure(services.Settings.Ai.SaveConversations);
        window.ConversationQuery = QueryConversationsAsync;
        window.ConversationProvider = () =>
        {
            var options = Volatile.Read(ref ai).Options;
            return new PaletteAiProvider(options, aiCredentials, machineContext: MachineContext, webSearch: true, agentInstructions: AgentInstructions());
        };
        window.SaveConversation = conversation => conversationStore.SaveAsync(conversation);
        vm.Settings.ClearAiConversations = async () =>
        {
            await conversationStore.ClearAsync();
            if (!disposed && window.IsOpen) window.RefreshResults();
        };
    }
    private async Task<IReadOnlyList<CommandMatch>> QueryConversationsAsync(string filter, CancellationToken token)
    {
        if (conversationStore is null) return [];
        var saved = await conversationStore.ReadAsync().WaitAsync(token);
        var matching = await Task.Run(() => saved.Where(c => c.Matches(filter)).ToArray(), token);
        return matching.Select(c =>
        {
            var open = new PaletteAction("Open conversation", () => window.ReopenConversationAsync(c), "\uE8F2", "Enter", KeepsPaletteOpen: true);
            var copy = new PaletteAction("Copy conversation", () => CopyAsync(c.Markdown()), "\uE8C8", KeepsPaletteOpen: true);
            var delete = new PaletteAction("Delete", async () =>
            {
                try { await conversationStore.DeleteAsync(c.Id); window.RefreshResults(); }
                catch (Exception) { notify("This conversation could not be deleted. Try again."); }
            }, "\uE74D", KeepsPaletteOpen: true);
            return new CommandMatch(new("ai:chat:" + c.Id.ToString("N"), c.Title, "Recent chats · " + c.Age(DateTimeOffset.UtcNow) + " · " + c.Model,
                CommandKind.Ai, "\uE8F2", open.Run, NamedActions: [open, copy, delete], KeepsPaletteOpen: true, RecordUsage: false, ActionHint: "Open chat"), 2, []);
        }).ToArray();
    }
}
