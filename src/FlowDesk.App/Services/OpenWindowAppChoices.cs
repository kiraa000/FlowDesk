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
    /// <param name="includeFolders">File Explorer windows as folder items: only where a workspace item is the result.</param>
    public static IReadOnlyList<AppChoice> Read(WorkspaceCapture capture, bool includeFolders = false)
    {
        var candidates = capture.CaptureOpenWindows();
        int? currentDesktop = DesktopLabels.CurrentDesktopIndex(candidates.Select(c => c.Window));
        return candidates.Where(c => OpenWindowChoices.Offerable(c, includeFolders)).Select(c =>
        {
            var item = c.Item.Clone();
            if (item.App is not null) item.App = ShellLauncher.StableApp(item.App!);
            return new AppChoice("window:" + c.Window.Handle, item, c.Window.ExePath,
                DesktopLabels.Prefix(c.Window, c.Window.Title, currentDesktop), OpenWindowChoices.OtherDesktop(c.Window));
        }).OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase).ToArray();
    }
}
