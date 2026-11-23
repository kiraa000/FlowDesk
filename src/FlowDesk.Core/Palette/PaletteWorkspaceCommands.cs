namespace FlowDesk.Core.Palette;

/// <summary>The workspace identity the palette shows; the app resolves the live view model by id at run time.</summary>
public sealed record PaletteWorkspaceTarget(string Id, string Name);

/// <summary>
/// Rename and delete commands for the workspace list. The app supplies the existing view-model
/// flows (open the details editor, delete with its confirmation and undo); this file only builds
/// the rows and never touches storage itself. Delete is a destructive action and therefore uses
/// the palette's Enter-only confirmation.
/// </summary>
public static class PaletteWorkspaceCommands
{
    public static IReadOnlyList<CommandItem> Create(
        IReadOnlyList<PaletteWorkspaceTarget> workspaces,
        Func<string, Task> rename,
        Func<string, Task> delete)
    {
        var items = new List<CommandItem>(workspaces.Count * 2);
        foreach (var workspace in workspaces)
        {
            string id = workspace.Id, name = workspace.Name;
            Func<Task> remove = () => delete(id);
            items.Add(new("action:rename-workspace:" + id, "Rename workspace " + name,
                "Workspace · Opens the workspace editor", CommandKind.Action, "\uE8AC",
                () => rename(id), Synonyms: name + " rename workspace", ActionHint: "Rename"));
            items.Add(new("action:delete-workspace:" + id, "Delete workspace " + name,
                "Workspace · Undo is offered on the Workspaces page", CommandKind.Action, "\uE74D",
                remove, Synonyms: name + " delete workspace remove",
                ActionHint: "Delete", NamedActions:
                [new("Delete workspace", remove, "\uE74D", "Enter", NeedsConfirm: true,
                    ConfirmationPrompt: "Press Enter again to delete \"" + name + "\"")]));
        }
        return items;
    }
}
