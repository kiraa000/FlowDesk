using FlowDesk.Core.Model;
using FlowDesk.Core.Palette;
using System.Text.Json;

namespace FlowDesk.Core.Tests;

public sealed class AiFocusActionsTests
{
    private static AiActionCatalog Catalog => new(["Editor", "Browser"], [], [], []);
    [Theory]
    [InlineData("[\"Editor\"]", true)]
    [InlineData("[\"Editor\",\"Browser\"]", true)]
    [InlineData("[]", false)]
    [InlineData("[\"Editor\",\"Editor\"]", false)]
    [InlineData("[\"Unknown\"]", false)]
    [InlineData("[null]", false)]
    [InlineData("\"Editor\"", false)]
    public void ParseAndRevalidateTemporaryBlocks(string names, bool allowed)
    {
        var decision = Assert.Single(AiSafeActions.Parse("{\"actions\":[{\"name\":\"start_focus\",\"value\":25,\"mode\":\"normal\",\"blocked_apps\":" + names + "}]}", Catalog));
        Assert.Equal(allowed, decision.Allowed);
        if (!allowed) return;
        Assert.True(AiSafeActions.IsValid(decision.Action!, Catalog));
        Assert.False(AiSafeActions.IsValid(decision.Action!, Catalog with { Apps = [] }));
        Assert.Contains("this session", decision.Display);
    }
    [Fact]
    public void SessionSettingsAreIndependentAndNeverChangeSavedRules()
    {
        var old = new FocusAppRule { Name = "Old", ExeName = "old" };
        var rule = new FocusAppRule { Name = "Editor", ExeName = "editor" };
        var saved = new FocusSettings { Strictness = FocusStrictness.Strict, DurationMinutes = 90, BlockAllExceptAllowed = true,
            Blocked = [old], Allowed = [rule], BlockedSites = ["example.org"], BreakAfterSession = true };
        var session = AiFocusActions.SessionSettings(saved, 25, [rule]);
        Assert.Equal(FocusStrictness.Normal, session.Strictness);
        Assert.False(session.BlockAllExceptAllowed);
        Assert.Empty(session.Allowed);
        Assert.Equal("Editor", Assert.Single(session.Blocked).Name);
        Assert.NotSame(rule, session.Blocked[0]);
        session.Blocked[0].Name = "changed"; session.BlockedSites.Clear();
        Assert.Equal("Editor", rule.Name);
        Assert.Single(saved.BlockedSites);
        Assert.Same(old, Assert.Single(saved.Blocked));
        Assert.Equal(90, saved.DurationMinutes);
        Assert.True(saved.BlockAllExceptAllowed);
    }
    [Fact]
    public void ResolutionRequiresOneFreshCatalogueIdentity()
    {
        CommandItem Item(string name, FocusAppRule? rule) => new("test", name, "", CommandKind.App, "", () => Task.CompletedTask, FocusApp: rule);
        var item = Item("Editor", new() { ExeName = "editor" });
        Assert.Equal("editor", Assert.Single(AiFocusActions.Resolve(["Editor"], [item])!).ExeName);
        Assert.Null(AiFocusActions.Resolve(["Editor"], [item, item]));
        Assert.Null(AiFocusActions.Resolve(["Editor"], [Item("Editor", null)]));
        Assert.Null(AiFocusActions.Resolve(["Editor"], []));
        Assert.False(AiFocusActions.ValidNames(Enumerable.Range(0, 11).Select(i => "App" + i).ToArray(), Catalog));
    }
    [Fact]
    public void FocusToolCallsAcceptOptionalBlocksAndRejectOtherFields()
    {
        string args = "{\"value\":25,\"mode\":\"normal\",\"blocked_apps\":[\"Editor\"]}";
        string Envelope(string arguments) => JsonSerializer.Serialize(new { choices = new[] { new { message = new { tool_calls = new[] { new { type = "function", function = new { name = "start_focus", arguments } } } } } } });
        Assert.True(Assert.Single(AiSafeActions.Parse(Envelope(args), Catalog)).Allowed);
        Assert.False(Assert.Single(AiSafeActions.Parse(Envelope(args.Replace("25", "500")), Catalog)).Allowed);
        Assert.False(Assert.Single(AiSafeActions.Parse(Envelope(args.Replace("\"value\":25", "\"command\":25")), Catalog)).Allowed);
    }
}
