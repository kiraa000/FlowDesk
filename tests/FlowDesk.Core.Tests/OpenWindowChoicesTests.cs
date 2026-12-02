using FlowDesk.Core.Apps;
using FlowDesk.Core.Capture;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;

namespace FlowDesk.Core.Tests;

/// <summary>Teammate report: File Explorer never showed as "Open now"; apps that were not open did show.</summary>
public sealed class OpenWindowChoicesTests
{
    private sealed class Folders(Dictionary<long, string> paths) : IFolderPathSource
    {
        public IReadOnlyDictionary<long, string> GetOpenFolders() => paths;
    }

    [Fact]
    public void File_Explorer_windows_are_offered_as_folder_items_with_their_path()
    {
        var sys = new FakeWindowSystem();
        var explorer = sys.Add(@"C:\Windows\explorer.exe", "Reports - File Explorer", cls: "CabinetWClass");
        var unreadable = sys.Add(@"C:\Windows\explorer.exe", "Home - File Explorer", cls: "CabinetWClass");
        var capture = new WorkspaceCapture(sys, new SessionTracker(), new Folders(new() { [explorer.Handle] = @"D:\Reports" }));

        var offered = capture.CaptureOpenWindows().Where(c => OpenWindowChoices.Offerable(c)).ToList();

        var folder = Assert.Single(offered);
        Assert.Equal(explorer.Handle, folder.Window.Handle);
        Assert.Equal(ItemKind.Folder, folder.Item.Kind);
        Assert.Equal(@"D:\Reports", folder.Item.Path);
        Assert.DoesNotContain(offered, c => c.Window.Handle == unreadable.Handle);
        // Pickers that need a program (Focus mode, placement rules) never get a folder.
        Assert.DoesNotContain(capture.CaptureOpenWindows(), c => OpenWindowChoices.Offerable(c, includeFolders: false));
    }

    [Fact]
    public void Suspended_and_unidentified_windows_are_not_offered()
    {
        var sys = new FakeWindowSystem();
        sys.Add("", "Mystery");
        int i = sys.Windows.FindIndex(w => w.Title == "Mystery");
        sys.Add(@"C:\Apps\editor.exe", "Editor");
        sys.Windows.Add(sys.Windows[i] with { Handle = 999, Title = "Photos", Unresolved = true });
        var offered = new WorkspaceCapture(sys, new SessionTracker()).CaptureOpenWindows().Where(c => OpenWindowChoices.Offerable(c));
        Assert.Equal(["Editor"], offered.Select(c => c.Window.Title));
    }

    [Theory]
    [InlineData(true, 0, null)]
    [InlineData(null, null, null)]
    [InlineData(false, 2, "Desktop 3")]
    [InlineData(false, null, "another desktop")]
    public void Windows_on_other_desktops_name_their_desktop(bool? current, int? index, string? expected)
    {
        var sys = new FakeWindowSystem();
        var w = sys.Add(@"C:\Apps\editor.exe", "Editor", desktopIndex: index, isOnCurrentDesktop: current);
        Assert.Equal(expected, OpenWindowChoices.OtherDesktop(w));
    }

    private static AppChoice Open(string? desktop) =>
        new("window:" + desktop, new WorkspaceItem { Name = "Editor", Kind = ItemKind.App, App = new() { ExePath = @"D:\editor.exe" } },
            "", "", desktop);

    [Fact]
    public void An_app_open_only_on_another_desktop_says_where_not_Open_now()
    {
        var row = Assert.Single(EditorAppSearch.Combine(new([], [Open("Desktop 3")])));
        Assert.Equal("Open on Desktop 3", row.Detail);
    }

    [Fact]
    public void The_current_desktop_window_wins_over_one_on_another_desktop()
    {
        var row = Assert.Single(EditorAppSearch.Combine(new([], [Open(null), Open("Desktop 3")])));
        Assert.Equal("Open now", row.Detail);
        row = Assert.Single(EditorAppSearch.Combine(new([], [Open("Desktop 3"), Open(null)])));
        Assert.Equal("Open now", row.Detail);
    }
}
