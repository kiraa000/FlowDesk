using FlowDesk.Core.Docking;
using FlowDesk.Core.Model;
using FlowDesk.Core.Placement;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

public sealed class DockingPlacementTests
{
    private static MonitorInfo M(string device, string stable, int x, int y, int w, int h,
        bool primary = false, string name = "", bool isInternal = false) =>
        new(device, new PixelRect(x, y, w, h), new PixelRect(x, y, w, h - 40), primary, 96, name, stable, isInternal);

    private static readonly MonitorInfo[] TwoMonitors =
    [
        M("\\\\.\\DISPLAY1", "mon-a", 0, 0, 1920, 1080, primary: true, name: "ROYAL V40"),
        M("\\\\.\\DISPLAY2", "mon-b", 1920, 0, 2560, 1440, name: "DELL U2720Q"),
    ];

    [Fact]
    public void SameMonitorsInDifferentPositionsMatch()
    {
        var before = MonitorSetSignature.From(TwoMonitors);
        var after = MonitorSetSignature.From(
        [
            M("\\\\.\\DISPLAY1", "mon-a", 1920, 0, 1920, 1080, primary: true, name: "ROYAL V40"),
            M("\\\\.\\DISPLAY2", "mon-b", 0, 0, 2560, 1440, name: "DELL U2720Q"),
        ]);

        Assert.True(before.Matches(after));
        Assert.Equal(before.MatchKey, after.MatchKey);
        Assert.NotEqual(before.DisplayText, after.DisplayText);
    }

    [Fact]
    public void AChangedResolutionStillMatchesAndOnlyTheDisplayTextDiffers()
    {
        var before = MonitorSetSignature.From([TwoMonitors[0]]);
        var after = MonitorSetSignature.From([M("\\\\.\\DISPLAY1", "mon-a", 0, 0, 1280, 720, primary: true, name: "ROYAL V40")]);

        Assert.True(before.Matches(after));
        Assert.Contains("ROYAL V40", after.DisplayText);
    }

    [Fact]
    public void RemovingOneMonitorBreaksTheMatch()
    {
        Assert.False(MonitorSetSignature.From(TwoMonitors).Matches(MonitorSetSignature.From([TwoMonitors[0]])));
        Assert.False(MonitorSetSignature.From([TwoMonitors[1]]).Matches(MonitorSetSignature.From(TwoMonitors)));
    }

    [Fact]
    public void MonitorOrderNeverChangesTheMatchKey()
    {
        var normal = MonitorSetSignature.From(TwoMonitors);
        var reversed = MonitorSetSignature.From([TwoMonitors[1], TwoMonitors[0]]);

        Assert.Equal(normal.MatchKey, reversed.MatchKey);
        Assert.True(normal.Matches(reversed));
    }

    [Fact]
    public void DisplayTextNamesTheCurrentSetAndUsesBuiltInForTheInternalPanel()
    {
        var set = MonitorSetSignature.From(
        [
            M("\\\\.\\DISPLAY1", "internal", 0, 0, 1920, 1080, true, isInternal: true),
            TwoMonitors[1],
        ]);

        Assert.Equal("2 monitors: Built-in display, DELL U2720Q", set.DisplayText);
        Assert.Equal("id:internal;id:mon-b", set.MatchKey);
    }

    [Fact]
    public void DuplicateFriendlyNamesAreNumbered()
    {
        var set = MonitorSetSignature.From(
        [
            M("\\\\.\\DISPLAY1", "a", 0, 0, 1920, 1080, name: "Panel"),
            M("\\\\.\\DISPLAY2", "b", 1920, 0, 1920, 1080, name: "Panel"),
        ]);

        Assert.Equal("2 monitors: Panel (1), Panel (2)", set.DisplayText);
    }

    [Theory]
    [InlineData(true, true, "k1", "k2", "w1", null, false, DockingDecision.Startup)]
    [InlineData(false, false, "k1", "k2", "w1", null, false, DockingDecision.Debouncing)]
    [InlineData(false, true, "k1", "k1", "w1", null, false, DockingDecision.NoChange)]
    [InlineData(false, true, null, null, "w1", null, false, DockingDecision.NoChange)]
    [InlineData(false, true, "k1", "k2", null, null, false, DockingDecision.NoWorkspace)]
    [InlineData(false, true, "k1", "k2", "w1", "w1", false, DockingDecision.AlreadyActive)]
    [InlineData(false, true, "k1", "k2", "w1", "w2", true, DockingDecision.StrictFocus)]
    public void TriggerDecisionTable(bool startup, bool stable, string? previous, string? current,
        string? workspace, string? active, bool strict, DockingDecision expected)
    {
        var actual = DockingDecisionRules.Decide(new DockingSituation(startup, stable, previous, current, workspace, active, strict));
        Assert.Equal(expected, actual);
    }

    [Fact]
    public void ADifferentSetWithAParkedWorkspaceOpens()
    {
        Assert.Equal(DockingDecision.Open, DockingDecisionRules.Decide(
            new DockingSituation(false, true, "k1", "k2", "w1", "w2", false)));
    }

    [Fact]
    public void GameModeSkipsTheOpenAndReportsItsOwnReason()
    {
        Assert.Equal(DockingDecision.GameMode, DockingDecisionRules.Decide(
            new DockingSituation(false, true, "k1", "k2", "w1", "w2", false, GameMode: true)));
    }

    [Fact]
    public void ClaimingASignatureMovesItFromTheOtherWorkspace()
    {
        var ownership = new Dictionary<string, string> { ["old"] = "same", ["other"] = "other-set" };

        var moved = DockingSignatureOwnership.Claim(ownership, "new", "same");

        Assert.Equal(new[] { "old" }, moved);
        Assert.Equal("same", ownership["new"]);
        Assert.Equal("new", DockingSignatureOwnership.OwnerOf(ownership, "same"));
        Assert.Null(DockingSignatureOwnership.OwnerOf(ownership, "same", exceptWorkspaceId: "new"));
        Assert.False(ownership.ContainsKey("old"));
        Assert.True(DockingSignatureOwnership.Release(ownership, "new"));
        Assert.False(DockingSignatureOwnership.Release(ownership, "new"));
    }

    [Fact]
    public void PruneDropsDeletedWorkspacesOnly()
    {
        var ownership = new Dictionary<string, string> { ["live"] = "a", ["gone"] = "b" };
        DockingSignatureOwnership.Prune(ownership, ["live"]);
        Assert.True(ownership.ContainsKey("live"));
        Assert.False(ownership.ContainsKey("gone"));
    }

    [Fact]
    public void ZonesUseTheWorkAreaIncludingNegativeOrigins()
    {
        var work = new PixelRect(-1920, -200, 1920, 1040);

        Assert.Equal(work, PlacementZones.Rect(PlacementZone.Full, work));
        Assert.Equal(new PixelRect(-960, -200, 960, 1040), PlacementZones.Rect(PlacementZone.RightHalf, work));
        Assert.Equal(new PixelRect(-1920, 320, 1920, 520), PlacementZones.Rect(PlacementZone.BottomHalf, work));
        Assert.Equal(new PixelRect(-1920, -200, 960, 520), PlacementZones.Rect(PlacementZone.TopLeftQuarter, work));
    }

    [Fact]
    public void ZonesRespectATaskbarShrunkWorkAreaAndOddWidths()
    {
        var work = new PixelRect(0, 0, 1921, 1041);

        var left = PlacementZones.Rect(PlacementZone.LeftThird, work);
        var center = PlacementZones.Rect(PlacementZone.CenterThird, work);
        var right = PlacementZones.Rect(PlacementZone.RightThird, work);
        Assert.Equal(work.X, left.X);
        Assert.Equal(left.Right, center.X);
        Assert.Equal(center.Right, right.X);
        Assert.Equal(work.Right, right.Right);
        Assert.Equal(work.Bottom, PlacementZones.Rect(PlacementZone.BottomHalf, work).Bottom);
    }

    [Fact]
    public void MonitorResolvePrefersStableIdThenUsesTheIndexOnlyWhenItStillExists()
    {
        var rule = new PlacementRule { MonitorId = "mon-b", MonitorIndex = 1 };
        Assert.Equal("mon-b", PlacementMonitor.Identity(PlacementMonitor.Resolve(rule, TwoMonitors)!));

        var missingId = new PlacementRule { MonitorId = "gone", MonitorIndex = 1 };
        Assert.Equal("\\\\.\\DISPLAY2", PlacementMonitor.Resolve(missingId, TwoMonitors)!.Device);

        missingId.MonitorIndex = 2;
        Assert.Null(PlacementMonitor.Resolve(missingId, TwoMonitors));
        Assert.Null(PlacementMonitor.Resolve(new PlacementRule { MonitorIndex = 0 }, []));
    }

    [Fact]
    public void MonitorLabelsIncludeTheNumberAndNameOrSayNotConnected()
    {
        Assert.Equal("Monitor 2 (DELL U2720Q)", PlacementMonitor.Label(new PlacementRule { MonitorId = "mon-b", MonitorIndex = 1 }, TwoMonitors));
        Assert.Equal("Monitor 1 (not connected)", PlacementMonitor.Label(new PlacementRule { MonitorIndex = 0 }, []));
    }

    private static PlacementWindowFacts Facts() => new(
        Handle: 1,
        ProcessId: 4242,
        AppKey: "exe:c:\\apps\\spotify.exe",
        Title: "Spotify",
        ClassName: "SpotifyMainWindow",
        IsVisible: true,
        IsChild: false,
        HasOwner: false,
        IsToolWindow: false,
        IsMinimized: false,
        IsDialog: false,
        ManagedByWorkspace: false,
        FocusBlocked: false,
        AlreadyPlaced: false);

    private static PlacementRule Rule() => new()
    {
        AppKey = "exe:c:\\apps\\spotify.exe",
        MonitorId = "mon-a",
        Zone = PlacementZone.RightHalf,
        Enabled = true,
    };

    [Theory]
    [InlineData("off", PlacementSkip.RuleOff)]
    [InlineData("mismatch", PlacementSkip.AppMismatch)]
    [InlineData("own", PlacementSkip.OwnProcess)]
    [InlineData("placed", PlacementSkip.AlreadyPlaced)]
    [InlineData("workspace", PlacementSkip.WorkspaceManaged)]
    [InlineData("focus", PlacementSkip.FocusBlocked)]
    [InlineData("hidden", PlacementSkip.NotVisible)]
    [InlineData("minimized", PlacementSkip.Minimized)]
    [InlineData("child", PlacementSkip.ChildWindow)]
    [InlineData("tool", PlacementSkip.ToolWindow)]
    [InlineData("owned", PlacementSkip.OwnedWindow)]
    [InlineData("dialog", PlacementSkip.Dialog)]
    [InlineData("untitled", PlacementSkip.NoTitle)]
    public void EligibilitySkipTable(string scenario, PlacementSkip expected)
    {
        var rule = Rule();
        var facts = Facts();
        facts = scenario switch
        {
            "off" => facts with { } ,
            "mismatch" => facts with { AppKey = "exe:other" },
            "own" => facts with { ProcessId = Environment.ProcessId },
            "placed" => facts with { AlreadyPlaced = true },
            "workspace" => facts with { ManagedByWorkspace = true },
            "focus" => facts with { FocusBlocked = true },
            "hidden" => facts with { IsVisible = false },
            "minimized" => facts with { IsMinimized = true },
            "child" => facts with { IsChild = true },
            "tool" => facts with { IsToolWindow = true },
            "owned" => facts with { HasOwner = true },
            "dialog" => facts with { IsDialog = true },
            "untitled" => facts with { Title = "" },
            _ => throw new ArgumentOutOfRangeException(nameof(scenario)),
        };
        if (scenario == "off") rule.Enabled = false;

        Assert.Equal(expected, PlacementEligibility.Check(rule, facts, TwoMonitors[0]));
    }

    [Fact]
    public void EligibilityAllowsAReadyWindowOnlyWhenTheMonitorResolves()
    {
        Assert.Equal(PlacementSkip.None, PlacementEligibility.Check(Rule(), Facts(), TwoMonitors[0]));
        Assert.Equal(PlacementSkip.NoMonitor, PlacementEligibility.Check(Rule(), Facts(), null));
    }

    [Fact]
    public void ApplyNowForcesAWorkspaceManagedWindowButTheAutomaticPathSkipsIt()
    {
        var managed = Facts() with { ManagedByWorkspace = true };

        Assert.Equal(PlacementSkip.WorkspaceManaged, PlacementEligibility.Check(Rule(), managed, TwoMonitors[0]));
        Assert.Equal(PlacementSkip.None, PlacementEligibility.Check(Rule(), managed, TwoMonitors[0], force: true));
    }

    [Fact]
    public void LedgerAppliesEachHandleOnceAndCanForgetAClosedWindow()
    {
        var ledger = new PlacementLedger();
        Assert.True(ledger.TryMark(7));
        Assert.False(ledger.TryMark(7));
        Assert.True(ledger.Contains(7));
        ledger.Forget(7);
        Assert.True(ledger.TryMark(7));
    }

    [Fact]
    public void PruningDeadHandlesLetsWindowsReuseTheSameHandle()
    {
        var ledger = new PlacementLedger();
        ledger.TryMark(7);
        ledger.Prune(handle => handle != 7);
        Assert.False(ledger.Contains(7));
        Assert.True(ledger.TryMark(7));
    }

    [Fact]
    public void LedgerStaysBoundedAndForgetsTheOldestHandlesFirst()
    {
        var ledger = new PlacementLedger();
        for (long handle = 1; handle <= PlacementLedger.MaxEntries + 10; handle++) Assert.True(ledger.TryMark(handle));
        Assert.True(ledger.Contains(PlacementLedger.MaxEntries + 10));
        Assert.False(ledger.Contains(1));
        Assert.True(ledger.TryMark(1));
    }
}
