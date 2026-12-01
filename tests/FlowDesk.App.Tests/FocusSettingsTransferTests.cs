using System.Text;
using FlowDesk.App.Services;
using FlowDesk.Core.Model;
using FlowDesk.Core.Storage;

namespace FlowDesk.App.Tests;

public sealed class FocusSettingsTransferTests
{
    [Fact]
    public void Blocked_sites_survive_export_and_import_normalized()
    {
        var data = new FlowDeskData
        {
            Focus = new FocusSettings
            {
                DurationMinutes = 25,
                BlockedSites = ["https://www.YouTube.com/watch?x", "reddit.com", "reddit.com"],
            },
        };
        var export = SettingsTransfer.Export(data, new AppSettings(),
            new TransferSelection(Workspaces: false, Focus: true, Settings: false, CustomCommands: false, Palette: false), "1.4.4");

        var preview = SettingsTransfer.Parse(Encoding.UTF8.GetBytes(export));

        Assert.Null(preview.Error);
        Assert.NotNull(preview.Focus);
        Assert.Equal(["youtube.com", "reddit.com"], preview.Focus!.BlockedSites);
    }
}
