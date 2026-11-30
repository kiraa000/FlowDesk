using System.Globalization;
using System.Diagnostics;
using FlowDesk.App.ViewModels;
using FlowDesk.App.Views;
using FlowDesk.Core.Model;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Services;

/// <summary>
/// Typed allow-list executor for an already-reviewed AI action plan. Names never become commands:
/// every branch maps to one existing FlowDesk operation, and catalogue values are matched exactly
/// against a fresh snapshot. Unsupported actions report and are skipped.
/// </summary>
internal sealed class AiSafeActionExecutor(
    AppServices services,
    AppViewModels vm,
    CommandIndex apps,
    IPaletteSystem system,
    Func<nint> capturedTarget,
    Func<uint> capturedProcess,
    Action<string> report,
    Func<AiSafeAction, bool> settingApplied) : IAiActionExecutor
{
    public async Task<bool> ExecuteAsync(AiSafeAction action, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        switch (action.Kind)
        {
            case AiSafeActionKind.Guide:
                return action.Guide is { } guide && AiGuidance.Open(guide, Environment.SystemDirectory, LaunchPage);
            case AiSafeActionKind.SetSetting:
                // The service applies the complete write-ahead-journaled batch before other actions.
                return settingApplied(action);
            case AiSafeActionKind.Brightness:
                if (!await PanelBrightness.ChangeAsync(action.Value, token))
                {
                    report("Brightness could not be changed on this display. Use Windows Settings instead.");
                    return false;
                }
                return true;
            case AiSafeActionKind.Volume:
                if (services.AudioOutput is not AudioOutputService audio || !await audio.ChangeVolumeAsync(action.Value))
                {
                    report("Volume could not be changed. Check the playback device in Windows Settings.");
                    return false;
                }
                return true;
            case AiSafeActionKind.Mute:
                await system.RunAsync(action.Value == "on" ? SystemCommand.Mute : SystemCommand.Unmute);
                return true;
            case AiSafeActionKind.DoNotDisturb:
                await system.RunAsync(action.Value == "on" ? SystemCommand.DndOn : SystemCommand.DndOff);
                return true;
            case AiSafeActionKind.Theme:
                return settingApplied(action); // Both theme values were applied by the journaled batch.
            case AiSafeActionKind.ShowDesktop:
                await system.RunAsync(SystemCommand.ShowDesktop);
                return true;
            case AiSafeActionKind.GameMode:
                await services.Hotkeys.SetGameModeAsync(action.Value == "on");
                return true;
            case AiSafeActionKind.OpenApp:
                return await OpenAppAsync(action.Value);
            case AiSafeActionKind.OpenSettings:
                return await OpenSettingsAsync(action.Value);
            case AiSafeActionKind.OpenWorkspace:
            case AiSafeActionKind.SwitchWorkspace:
                return await OpenWorkspaceAsync(action.Value);
            case AiSafeActionKind.ApplyLayout:
                return await ApplyLayoutAsync(action.Value);
            case AiSafeActionKind.StartFocus:
                return await StartFocusAsync(action);
            case AiSafeActionKind.StopFocus:
                return await StopFocusAsync();
            default:
                report("That action is not supported.");
                return false;
        }
    }

    private async Task<bool> OpenAppAsync(string name)
    {
        var match = apps.Snapshot.Where(item => item.Title == name).Take(2).ToArray();
        if (match.Length != 1) { report("That app is no longer available or no longer unique."); return false; }
        await match[0].Primary();
        return true;
    }

    private Task<bool> OpenSettingsAsync(string title)
    {
        var match = SettingsPageCatalog.Targets.Where(page => page.Title == title).Take(2).ToArray();
        if (match.Length != 1) { report("That Settings page is no longer available."); return Task.FromResult(false); }
        // Only a current code-owned target becomes launch info, including classic Control Panel applets.
        var start = AiGuidance.LaunchInfo(match[0].Id, Environment.SystemDirectory);
        try { return Task.FromResult(start is not null && LaunchPage(start)); }
        catch (Exception) { report("I can't open that page."); return Task.FromResult(false); }
    }

    private static bool LaunchPage(ProcessStartInfo start)
    {
        using var process = Process.Start(start);
        return true; // Shell URI activation can succeed without returning a new process.
    }

    private async Task<bool> OpenWorkspaceAsync(string name)
    {
        var match = vm.WorkspacesCollection.Where(workspace => workspace.Name == name).Take(2).ToArray();
        if (match.Length != 1) { report("That workspace is no longer available or no longer unique."); return false; }
        if (vm.IsBusy) { report("FlowDesk is busy. Try again when the current operation finishes."); return false; }
        await vm.OpenAsync(match[0]);
        if (vm.StatusKind is StatusKind.Warning or StatusKind.Error) { report(vm.StatusMessage); return false; }
        return true;
    }

    private async Task<bool> ApplyLayoutAsync(string name)
    {
        var match = vm.Layouts.Presets.Where(preset => preset.Name == name).Take(2).ToArray();
        if (match.Length != 1) { report("That layout is no longer available."); return false; }
        nint target = capturedTarget();
        uint process = capturedProcess();
        var active = services.Windows.Get((long)target);
        if (active is null || CommandPaletteWindow.ProcessOf(target) != process ||
            !PaletteTargetRules.IsAppTarget(process, (uint)services.Windows.OwnProcessId, active.ClassName))
        {
            report("The window the palette opened from is no longer available.");
            return false;
        }
        if (vm.IsBusy) { report("FlowDesk is busy. Try again when the current operation finishes."); return false; }
        var preset = match[0].Preset;
        await vm.ExecuteAsync(async () =>
        {
            var results = await Task.Run(() => services.Layouts.Apply(preset, [active], active.MonitorDevice));
            int placed = results.Count(result => result.Outcome == FlowDesk.Core.Windows.PlaceOutcome.Ok);
            vm.ShowStatus($"Placed {placed} of {FlowDesk.Core.CountText.Format(results.Count, "window")}.",
                placed == results.Count ? StatusKind.Success : StatusKind.Warning);
        });
        if (vm.StatusKind is StatusKind.Warning or StatusKind.Error) { report(vm.StatusMessage); return false; }
        return true;
    }

    private async Task<bool> StartFocusAsync(AiSafeAction action)
    {
        if (vm.Focus.IsRunning) { report("A focus session is already running."); return false; }
        if (action.Mode is not "normal") { report("Only normal focus can start from here."); return false; }
        if (!int.TryParse(action.Value, NumberStyles.None, CultureInfo.InvariantCulture, out int minutes) || minutes is < 1 or > 240)
        {
            report("Choose a focus length from 1 to 240 minutes.");
            return false;
        }
        // Start through the existing focus command, then restore the user's stored last choice.
        int previousDuration = vm.Focus.Duration, previousStrictness = vm.Focus.StrictnessIndex;
        try
        {
            vm.Focus.Duration = minutes;
            vm.Focus.StrictnessIndex = 0; // Normal is the first (and default) strictness choice
            if (!vm.Focus.CanStart)
            {
                report("Focus cannot start until a blocked app is set or Block every app is on.");
                return false;
            }
            await vm.Focus.StartCommand.ExecuteAsync(null);
            if (!vm.Focus.IsRunning) { report("Focus could not start. Open the Focus page to check your session."); return false; }
            return true;
        }
        finally
        {
            vm.Focus.Duration = previousDuration;
            vm.Focus.StrictnessIndex = previousStrictness;
        }
    }

    private async Task<bool> StopFocusAsync()
    {
        var state = services.Focus.State;
        if (state is null) { report("No focus session is running."); return false; }
        if (state.Strictness == FocusStrictness.Strict)
        {
            report("Strict focus can only be ended on the Focus page.");
            return false;
        }
        await vm.Focus.EndSessionAsync();
        return true;
    }
}
