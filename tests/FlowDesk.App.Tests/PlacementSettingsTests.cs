using System.Text;
using System.Text.Json;
using FlowDesk.App.Services;
using FlowDesk.Core.Placement;

namespace FlowDesk.App.Tests;

public sealed class PlacementSettingsTests
{
    [Fact]
    public void OlderSettingsLoadWithoutPlacementRulesOrMonitorSignatures()
    {
        var settings = AppSettings.FromJson("""{ "Theme": "Dark" }""");
        Assert.Empty(settings.PlacementRules);
        Assert.Empty(settings.WorkspaceMonitorSignatures);

        var direct = JsonSerializer.Deserialize<AppSettings>("""{ "Theme": "Light" }""")!;
        Assert.Empty(direct.PlacementRules);
        Assert.Empty(direct.WorkspaceMonitorSignatures);
    }

    [Fact]
    public void PlacementRulesAndMonitorSignaturesRoundTrip()
    {
        var settings = new AppSettings
        {
            PlacementRules =
            [
                new PlacementRule
                {
                    AppKey = "exe:c:\\apps\\spotify.exe", ExePath = @"C:\Apps\Spotify.exe",
                    DisplayName = "Spotify", MonitorId = "mon-b", MonitorIndex = 1,
                    Zone = PlacementZone.RightHalf, Enabled = true,
                },
            ],
            WorkspaceMonitorSignatures = new Dictionary<string, string> { ["work"] = "id:a;id:b" },
        };

        var roundTrip = AppSettings.FromJson(settings.ToJson());

        var rule = Assert.Single(roundTrip.PlacementRules);
        Assert.Equal("Spotify", rule.DisplayName);
        Assert.Equal(PlacementZone.RightHalf, rule.Zone);
        Assert.Equal("mon-b", rule.MonitorId);
        Assert.Equal("id:a;id:b", roundTrip.WorkspaceMonitorSignatures["work"]);
    }

    [Fact]
    public void DamagedRulesAreDroppedAndMissingListsBecomeEmpty()
    {
        var settings = AppSettings.FromJson("""
            {
              "PlacementRules": [
                { "AppKey": "exe:ok", "DisplayName": "Good", "Zone": "RightHalf", "MonitorIndex": 1 },
                { "AppKey": "  ", "DisplayName": "No app", "Zone": "Full" },
                { "AppKey": "exe:zone", "DisplayName": "Bad zone", "Zone": 99 }
              ],
              "WorkspaceMonitorSignatures": null
            }
            """);

        Assert.Single(settings.PlacementRules);
        Assert.Equal("exe:ok", settings.PlacementRules[0].AppKey);
        Assert.Empty(settings.WorkspaceMonitorSignatures);
    }

    [Fact]
    public void PlacementRulesTravelWithSettingsExports()
    {
        var source = new AppSettings
        {
            PlacementRules =
            [
                new PlacementRule { AppKey = "exe:c:\\apps\\notes.exe", DisplayName = "Notes",
                    MonitorId = "mon-a", MonitorIndex = 0, Zone = PlacementZone.LeftThird },
            ],
        };
        var exported = Encoding.UTF8.GetString(Encoding.UTF8.GetBytes(
            SettingsTransfer.Export(new(), source, new(), "test")));
        Assert.Contains("PlacementRules", exported, StringComparison.Ordinal);

        var preview = SettingsTransfer.Parse(Encoding.UTF8.GetBytes(exported));
        Assert.Null(preview.Error);
        var plan = SettingsTransfer.Merge(new(), new AppSettings(), preview, new());

        var rule = Assert.Single(plan.Settings.PlacementRules);
        Assert.Equal("exe:c:\\apps\\notes.exe", rule.AppKey);
        Assert.Equal(PlacementZone.LeftThird, rule.Zone);
    }

    [Fact]
    public void AnInvalidImportedRuleRejectsTheSettingsSection()
    {
        var source = new AppSettings
        {
            PlacementRules = [new PlacementRule { AppKey = "exe:ok", DisplayName = "Good", Zone = PlacementZone.Full }],
        };
        string exported = SettingsTransfer.Export(new(), source, new(), "test");
        string damaged = exported.Replace("\"AppKey\": \"exe:ok\"", "\"AppKey\": \" \"", StringComparison.Ordinal);

        var preview = SettingsTransfer.Parse(Encoding.UTF8.GetBytes(damaged));

        Assert.NotNull(Assert.Single(preview.Sections, section => section.Id == "settings").Error);
    }
}
