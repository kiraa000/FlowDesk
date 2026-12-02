using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

internal sealed partial class CommandPaletteService
{
    private IReadOnlyList<string> aiRunningApps = [], aiMonitors = [];
    private async Task RefreshAiDesktopCatalogueAsync(CancellationToken token)
    {
        var snapshot = await Task.Run(() => (
            Apps: Unique(AiSafeActionExecutor.CreateWindowActions(services).Snapshot().Select(a => a.Name)),
            Monitors: Unique(services.Windows.GetMonitors().Select(AiWindowActions.MonitorName))), token);
        aiRunningApps = snapshot.Apps;
        aiMonitors = snapshot.Monitors;
    }
}
