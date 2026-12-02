using FlowDesk.Core.Palette;
using FlowDesk.App.Views;

namespace FlowDesk.App.Services;

internal sealed partial class CommandPaletteService
{
    private CommandItem? AiTemplateItem(string id) => new AiTemplateCommandSource(
        () => services.Settings.AiCommands.Entries.ToArray(), PreviewAiCommandAsync).Query("").Select(m => m.Item).FirstOrDefault(i => i.Id == id);

    private async Task PreviewAiCommandAsync(AiCommandDefinition command, string query)
    {
        if (disposed || !window.IsOpen) return;
        var target = SelectionDestination();
        long version = window.ShowContentPreview(new("AI · " + command.Name, "Preparing preview…", "Nothing has been sent.",
            "Esc · Cancel", null, KeepVisibleOnDeactivation: command.Input == AiCommandInput.SelectedText));
        string input = "";
        string selectionNotice = "";
        try
        {
            if (command.Input == AiCommandInput.SelectedText)
            {
                var selected = await ReadSelectionAsync(target, version);
                selectionNotice = selected.Notice;
                if (selected.Error is { } error) throw new ArgumentException(error);
                input = selected.Text;
            }
            else if (command.Input == AiCommandInput.Clipboard) input = ClipboardTextReader.ReadExplicit();
            if (!window.IsContentPreview(version)) return;
            string prompt = AiCommandRules.Expand(command, input, query);
            var configuration = Volatile.Read(ref ai);
            string original = input;
            window.UpdateContentPreview(version, new("AI · " + command.Name,
                configuration.Configured ? "Press Enter to send. Nothing has been sent yet." : "Add an AI key in Settings to send.",
                prompt + (configuration.Configured ? "\n\nModel " + configuration.Options.Model : "") +
                    (selectionNotice.Length == 0 ? "" : "\n\n" + selectionNotice),
                "Enter · Send   Esc · Cancel", configuration.Configured ? async () =>
                {
                    if (!window.IsContentPreview(version)) return;
                    window.CloseContentPreview();
                    await window.ShowAnswerAsync(new PaletteAiProvider(configuration.Options, aiCredentials, machineContext: MachineContext),
                        prompt, AiQuestionDisplay.Label("AI · " + command.Name, input.Length > 0 ? input : query));
                    if (command.Result == AiCommandResult.ReplaceSelection) ConfigureSelectionReplacement(target, original);
                    if (command.Result == AiCommandResult.Copy) window.CopyCompletedAnswer = true;
                } : null));
        }
        catch (Exception ex)
        {
            if (!window.IsContentPreview(version)) return;
            // Plain words: a failed selected-text read is a missing selection, not a settings problem.
            string detail = ex is ArgumentException { Message: var message } && message.Contains("too long", StringComparison.OrdinalIgnoreCase)
                ? message : command.Input == AiCommandInput.SelectedText
                    ? "No text is selected. Select text first, or use the clipboard version."
                    : "The command input is unavailable. Nothing was sent.";
            window.UpdateContentPreview(version, new("AI · " + command.Name,
                detail,
                "Select text in the previous app, or use a clipboard command." +
                    (selectionNotice.Length == 0 ? "" : "\n\n" + selectionNotice),
                "Esc · Close", null));
        }
    }
}
