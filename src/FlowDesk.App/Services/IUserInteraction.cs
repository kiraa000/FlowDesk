using FlowDesk.Core.Apps;
using FlowDesk.Core.Capture;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;

namespace FlowDesk.App.Services;

public interface IUserInteraction
{
    void Enqueue(Action action);
    bool TryEnqueue(Action action);
    bool HasOpenDialog { get; }
    Task<string?> ShowArrangeWindowsAsync();
    Task<bool> ConfirmAsync(string title, string message, string primary);
    Task<string?> PickPathAsync(ItemKind kind);
    Task<IReadOnlyList<WorkspaceItem>> PickAppsAsync(bool multiple = false);
    Task<AppSourceLists> LoadAppSourcesAsync();
    Task<string?> PickFileAsync(string extension);
    Task<WorkspaceItem?> NewWebsiteAsync();
    Task<WorkspaceItem?> EditItemAsync(WorkspaceItem item);
    Task ShowReportAsync(RestoreReport report, IReadOnlyList<WorkspaceItem> items);
}
