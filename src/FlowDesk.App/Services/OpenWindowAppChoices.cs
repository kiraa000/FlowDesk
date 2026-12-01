using FlowDesk.App.ViewModels;
using FlowDesk.Core.Apps;
using FlowDesk.Core.Capture;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;

namespace FlowDesk.App.Services;

/// <summary>
/// The "Open now" app list shared by the AppPicker dialog and the workspace editor panel.
/// Capture and name resolution stay here so both surfaces offer the same rows.
/// </summary>
internal static class OpenWindowAppChoices
{
    public static IReadOnlyList<AppChoice> Read(WorkspaceCapture capture)
    {
        var candidates = capture.CaptureOpenWindows();
        int? currentDesktop = DesktopLabels.CurrentDesktopIndex(candidates.Select(c => c.Window));
        return candidates.Where(c => c.Problem is null && c.Item.App is not null).Select(c =>
        {
            var item = c.Item.Clone(); item.App = ShellLauncher.StableApp(item.App!);
            return new AppChoice("window:" + c.Window.Handle, item, c.Window.ExePath,
                DesktopLabels.Prefix(c.Window, c.Window.Title, currentDesktop));
        }).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
}
