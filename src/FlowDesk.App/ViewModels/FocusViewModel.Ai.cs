using FlowDesk.Core.Model;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.ViewModels;

public partial class FocusViewModel
{
    /// <summary>FocusWatcher already clones per-session settings. Never persist this temporary app list.</summary>
    internal async Task<bool> StartWithBlockedAppsAsync(int minutes, IReadOnlyList<FocusAppRule> blocked)
    {
        if (owner.IsBusy || IsRunning || minutes is < 1 or > 240 || blocked.Count is < 1 or > 10) return false;
        bool started = false;
        await owner.ExecuteAsync(async () =>
        {
            await operations.WaitAsync();
            try
            {
                if (await Task.Run(() => owner.Services.Focus.State is not null)) return;
                var snapshot = AiFocusActions.SessionSettings(owner.Services.Data.Focus, minutes, blocked);
                totalSeconds = minutes * 60;
                SessionChanged?.Invoke();
                await Task.Run(() => owner.Services.Focus.Start(snapshot));
                await RefreshAsync();
                started = IsRunning;
            }
            finally { operations.Release(); }
        });
        return started;
    }
}
