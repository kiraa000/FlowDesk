using FlowDesk.Core.Model;
using FlowDesk.Core.Storage;

namespace FlowDesk.Core.Tests;

public sealed class WorkspaceLimitTests : IDisposable
{
    private readonly string folder = Path.Combine(@"D:\Workspace\_tmp\task-055", "limits-" + Guid.NewGuid().ToString("N"));
    public WorkspaceLimitTests() => Directory.CreateDirectory(folder);
    public void Dispose() => Directory.Delete(folder, true);

    [Fact]
    public void Load_clamps_huge_zone_and_desktop_plan_indexes()
    {
        var store = new JsonStore(folder);
        File.WriteAllText(store.FilePath, """
            {"Workspaces":[{"Name":"W","Items":[{"Name":"A","Window":{"Zone":
              {"DesktopIndex":1000,"MonitorStableId":"A","Preset":"Halves","ZoneIndex":1}}}],
              "Desktops":[{"Index":1000,"Monitors":[]}]}]}
            """);
        var data = store.Load(out var recovered);
        Assert.Null(recovered);
        var workspace = Assert.Single(data.Workspaces);
        var item = Assert.Single(workspace.Items);
        Assert.Equal(WorkspaceLimits.MaxDesktopIndex, item.Window!.Zone!.DesktopIndex);
        Assert.Equal(WorkspaceLimits.MaxDesktopIndex, workspace.Desktops[0].Index);
    }

    [Fact]
    public void Unknown_zone_preset_is_dropped_instead_of_breaking_the_load()
    {
        var store = new JsonStore(folder);
        File.WriteAllText(store.FilePath, """
            {"Workspaces":[{"Items":[{"Name":"A","Window":{"Zone":{"DesktopIndex":0,
              "MonitorStableId":"A","Preset":99,"ZoneIndex":1}}}]}]}
            """);
        var data = store.Load(out _);
        Assert.Null(data.Workspaces[0].Items[0].Window!.Zone);
    }
}
