using FlowDesk.Core.Advanced;

namespace FlowDesk.App.Services;

/// <summary>
/// Starts the Advanced tools the user chose to open with FlowDesk. Best effort and quiet: a failure is written to
/// the advanced-tools log and never shown as a dialog. The decision itself lives in Core (AdvancedAutoStart).
/// </summary>
public sealed class AdvancedAutoStartHost(AdvancedToolService service)
{
    private readonly AdvancedAutoStartGate gate = new();

    /// <summary>One pass per FlowDesk launch; a second activation never starts the tools again.</summary>
    public async Task StartOnLaunchAsync(bool advancedEnabled, IReadOnlyCollection<string> enabledIds)
    {
        if (!gate.TryClaimStartup() || !advancedEnabled || enabledIds.Count == 0) return;
        ToolSnapshot snapshot;
        try { snapshot = await service.DetectAsync().ConfigureAwait(false); }
        catch (Exception ex) { service.LogStartFailure(null, ex); return; }
        var candidates = AdvancedTools.All.Select(tool => new AutoStartCandidate(tool,
            enabledIds.Contains(tool.Id), snapshot.Paths[tool.Id] is not null, AdvancedToolService.IsRunning(tool)));
        foreach (var tool in AdvancedAutoStart.Select(true, candidates)) TryStart(tool, snapshot.Paths[tool.Id]!);
    }

    /// <summary>Turning a toggle on while FlowDesk runs starts that tool once when it is not already running.</summary>
    public async Task StartOnToggleAsync(bool advancedEnabled, AdvancedTool tool, string? installedPath)
    {
        if (!advancedEnabled) return;
        var path = installedPath;
        if (path is null)
        {
            try { path = (await service.DetectAsync().ConfigureAwait(false)).Paths[tool.Id]; }
            catch (Exception ex) { service.LogStartFailure(tool, ex); return; }
        }
        var candidate = new AutoStartCandidate(tool, true, path is not null, AdvancedToolService.IsRunning(tool));
        if (AdvancedAutoStart.StartOnToggle(advancedEnabled, candidate)) TryStart(tool, path!);
    }

    private void TryStart(AdvancedTool tool, string path)
    {
        try { AdvancedToolService.Start(tool, path); }
        catch (Exception ex) { service.LogStartFailure(tool, ex); }
    }
}
