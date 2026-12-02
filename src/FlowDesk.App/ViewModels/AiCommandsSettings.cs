using System.Collections.ObjectModel;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.ViewModels;

public partial class SettingsViewModel
{
    public ObservableCollection<AiCommandDefinition> AiCommandEntries { get; } = [];
    internal void LoadAiCommands()
    {
        AiCommandEntries.Clear();
        foreach (var entry in owner.Services.Settings.AiCommands.Entries) AiCommandEntries.Add(entry);
    }
    internal string? SaveAiCommand(AiCommandDefinition command)
    {
        var settings = owner.Services.Settings.AiCommands;
        if (AiCommandRules.Validate(command, settings.Entries) is { } error) return error;
        var entries = settings.Entries.ToList();
        int index = entries.FindIndex(c => c.Id == command.Id);
        if (index < 0) entries.Add(command); else entries[index] = command;
        settings.Entries = entries; AiCommandsChanged(); return null;
    }
    internal void DeleteAiCommand(string id)
    {
        owner.Services.Settings.AiCommands.Entries = owner.Services.Settings.AiCommands.Entries.Where(c => c.Id != id).ToList();
        AiCommandsChanged();
    }
    internal void MoveAiCommand(string id, int direction)
    {
        var entries = owner.Services.Settings.AiCommands.Entries.ToList();
        int from = entries.FindIndex(c => c.Id == id), to = from + direction;
        if (from < 0 || to < 0 || to >= entries.Count) return;
        (entries[from], entries[to]) = (entries[to], entries[from]);
        owner.Services.Settings.AiCommands.Entries = entries; AiCommandsChanged();
    }
    private void AiCommandsChanged()
    {
        owner.Services.Settings.AiCommands.SeedVersion = 1;
        LoadAiCommands(); owner.Services.Changed(); ContentSettingsChanged?.Invoke();
    }
}
