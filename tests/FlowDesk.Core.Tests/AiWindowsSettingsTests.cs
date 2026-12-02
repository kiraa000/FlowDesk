using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiWindowsSettingsTests : IDisposable
{
    private readonly string folder = Path.Combine(TestPaths.Root, "TASK-048", Guid.NewGuid().ToString("N"));
    private static readonly AiActionCatalog Catalog = new([], [], [], []);
    private string Journal => Path.Combine(folder, "undo.json");
    private static AiActionDecision Parse(string id, string json) => Assert.Single(AiSafeActions.Parse(
        "{\"actions\":[{\"name\":\"set_setting\",\"setting\":" + JsonSerializer.Serialize(id) + ",\"value\":" + json + "}]}", Catalog));

    [Theory]
    [InlineData("pointer_speed", "14")]
    [InlineData("scroll_lines", "100")]
    [InlineData("double_click_ms", "5000")]
    [InlineData("mouse_trails", "0")]
    [InlineData("keyboard_delay", "3")]
    [InlineData("keyboard_rate", "31")]
    [InlineData("client_animations", "false")]
    public void TypedSettingsAreAcceptedAndRevalidated(string id, string value)
    {
        var d = Parse(id, value);
        Assert.True(d.Allowed);
        Assert.True(AiSafeActions.IsValid(d.Action!, Catalog));
        Assert.Equal(id, d.Action!.Setting);
    }

    [Theory]
    [InlineData("pointer_speed", "0")]
    [InlineData("pointer_speed", "21")]
    [InlineData("pointer_speed", "14.5")]
    [InlineData("pointer_speed", "\"14\"")]
    [InlineData("pointer_speed", "true")]
    [InlineData("pointer_speed", "null")]
    [InlineData("pointer_speed", "{}")]
    [InlineData("pointer_speed", "[]")]
    [InlineData("pointer_speed", "\"14; powershell evil\"")]
    [InlineData("client_animations", "1")]
    [InlineData("client_animations", "\"on\"")]
    [InlineData("scroll_lines", "101")]
    [InlineData("keyboard_delay", "4")]
    [InlineData("keyboard_rate", "-1")]
    [InlineData("double_click_ms", "5001")]
    [InlineData("mouse_trails", "8")]
    [InlineData("HKCU\\Desktop", "1")]
    [InlineData("swap_buttons", "true")]
    public void UnknownOutOfRangeWrongTypesAndInjectionAreRefused(string id, string value)
    {
        var d = Parse(id, value);
        Assert.False(d.Allowed);
        Assert.NotNull(d.Error);
    }

    [Fact]
    public void ExtraFieldsDuplicateKeysAndTooManyActionsAreRefused()
    {
        foreach (string item in new[] {
            "{\"name\":\"set_setting\",\"setting\":\"pointer_speed\",\"value\":14,\"path\":\"evil\"}",
            "{\"name\":\"set_setting\",\"setting\":\"pointer_speed\",\"value\":14,\"mode\":\"normal\"}",
            "{\"name\":\"set_setting\",\"setting\":\"pointer_speed\",\"value\":14,\"value\":15}",
            "{\"name\":\"volume\",\"setting\":\"pointer_speed\",\"value\":14}" })
            Assert.False(Assert.Single(AiSafeActions.Parse("{\"actions\":[" + item + "]}", Catalog)).Allowed);
        string valid = "{\"name\":\"set_setting\",\"setting\":\"pointer_speed\",\"value\":14}";
        Assert.False(Assert.Single(AiSafeActions.Parse("{\"actions\":[" + string.Join(',', Enumerable.Repeat(valid, 9)) + "]}", Catalog)).Allowed);
    }

    [Fact]
    public void ProviderToolEnvelopesKeepSettingTypes()
    {
        string args = "{\"setting\":\"pointer_speed\",\"value\":14}";
        string openai = "{\"choices\":[{\"message\":{\"tool_calls\":[{\"type\":\"function\",\"function\":{\"name\":\"set_setting\",\"arguments\":" + JsonSerializer.Serialize(args) + "}}]}}]}";
        string anthropic = "{\"content\":[{\"type\":\"tool_use\",\"name\":\"set_setting\",\"input\":" + args + "}]}";
        Assert.True(Assert.Single(AiSafeActions.Parse(openai, Catalog)).Allowed);
        Assert.True(Assert.Single(AiSafeActions.Parse(anthropic, Catalog)).Allowed);
    }

    [Fact]
    public void EveryEntryRoundTripsThroughFakeAndRestartUndo()
    {
        var backend = new Fake();
        var tx = new AiSettingsTransaction(backend, Journal);
        foreach (var s in AiWindowsSettings.All)
        {
            string value = s.Choices is not null ? JsonSerializer.Serialize(s.Choices[^1]) : s.Colour ? "\"#112233\"" : s.Boolean ? "true" : s.Max.ToString();
            var changes = tx.Prepare([Parse(s.Id, value).Action!]);
            Assert.False(tx.HasUndo);
            backend.BeforeWrite = () => Assert.True(File.Exists(Journal));
            tx.Apply(changes);
            Assert.True(tx.HasUndo);
            foreach (var c in changes) Assert.Equal(c.After, backend.Read(c.Id));
            new AiSettingsTransaction(backend, Journal).Undo();
            foreach (var c in changes) Assert.Equal(c.Before, backend.Read(c.Id));
            Assert.False(tx.HasUndo);
        }
    }

    [Fact]
    public void Mouse_trails_one_is_applied_as_off_instead_of_rolling_back()
    {
        var backend = new Fake();
        var tx = new AiSettingsTransaction(backend, Journal);
        // Windows reads 1 back as 0, so a request for 1 must become the 0 (off) write.
        Assert.Empty(tx.Prepare([Parse("mouse_trails", "1").Action!]));
        backend.Values["mouse_trails"] = 4;
        var off = Assert.Single(tx.Prepare([Parse("mouse_trails", "1").Action!]));
        Assert.Equal(4, off.Before);
        Assert.Equal(0, off.After);
        backend.Values["mouse_trails"] = 0;
        Assert.Equal(3, Assert.Single(tx.Prepare([Parse("mouse_trails", "3").Action!])).After);
    }

    [Fact]
    public void StalePreviewRefusesWithoutWritingJournalOrSettings()
    {
        var backend = new Fake(); var tx = new AiSettingsTransaction(backend, Journal);
        var changes = tx.Prepare([Parse("pointer_speed", "14").Action!]);
        backend.Values["pointer_speed"] = 12;
        Assert.Throws<InvalidOperationException>(() => tx.Apply(changes));
        Assert.Equal(0, backend.Writes); Assert.False(tx.HasUndo);
    }

    [Fact]
    public void LaterPlanJoinsTheSavedBatchAndUndoRestoresTheFirstState()
    {
        var backend = new Fake(); var tx = new AiSettingsTransaction(backend, Journal);
        tx.Apply(tx.Prepare([Parse("pointer_speed", "14").Action!]));
        tx.Apply(tx.Prepare([Parse("pointer_speed", "18").Action!, Parse("keyboard_rate", "10").Action!]));
        Assert.Equal(18, backend.Read("pointer_speed")); Assert.Equal(10, backend.Read("keyboard_rate"));
        var saved = JsonSerializer.Deserialize<AiSettingChange[]>(File.ReadAllText(Journal))!;
        Assert.Equal(1, saved.Single(c => c.Id == "pointer_speed").Before); // first snapshot kept
        new AiSettingsTransaction(backend, Journal).Undo();
        Assert.Equal(1, backend.Read("pointer_speed")); Assert.Equal(0, backend.Read("keyboard_rate")); Assert.False(tx.HasUndo);
    }

    [Fact]
    public void FailedLaterPlanPutsTheEarlierBatchBack()
    {
        var backend = new Fake(); var tx = new AiSettingsTransaction(backend, Journal);
        tx.Apply(tx.Prepare([Parse("pointer_speed", "14").Action!]));
        string earlier = File.ReadAllText(Journal);
        backend.FailId = "keyboard_rate";
        Assert.Throws<InvalidOperationException>(() => tx.Apply(tx.Prepare([Parse("keyboard_rate", "10").Action!])));
        Assert.Equal(earlier, File.ReadAllText(Journal));
        backend.FailId = null; tx.Undo(); Assert.Equal(1, backend.Read("pointer_speed")); Assert.False(tx.HasUndo);
    }

    [Fact]
    public void VerifiedRollbackLeavesNoJournalSoTheNextPlanCanRun()
    {
        var backend = new Fake { FailId = "keyboard_rate" }; var tx = new AiSettingsTransaction(backend, Journal);
        var changes = tx.Prepare([Parse("pointer_speed", "14").Action!, Parse("keyboard_rate", "10").Action!]);
        Assert.Throws<InvalidOperationException>(() => tx.Apply(changes));
        Assert.Equal(1, backend.Read("pointer_speed")); Assert.False(tx.HasUndo);
        backend.FailId = null;
        tx.Apply(tx.Prepare([Parse("keyboard_rate", "10").Action!]));
        Assert.Equal(10, backend.Read("keyboard_rate"));
        tx.Undo(); Assert.Equal(0, backend.Read("keyboard_rate")); Assert.False(tx.HasUndo);
    }

    [Fact]
    public void UnverifiedRollbackKeepsRecoverableJournal()
    {
        var backend = new Fake { FailId = "keyboard_rate" }; var tx = new AiSettingsTransaction(backend, Journal);
        var changes = tx.Prepare([Parse("pointer_speed", "14").Action!, Parse("keyboard_rate", "10").Action!]);
        backend.Locked = "pointer_speed"; // pointer_speed writes once, then refuses its restore
        Assert.Throws<InvalidOperationException>(() => tx.Apply(changes));
        Assert.Equal(14, backend.Read("pointer_speed")); Assert.True(tx.HasUndo);
        Assert.Throws<InvalidOperationException>(tx.Undo); Assert.True(tx.HasUndo);
        backend.Locked = null; tx.Undo(); Assert.False(tx.HasUndo); Assert.Equal(1, backend.Read("pointer_speed"));
    }

    [Fact]
    public void InvalidJournalNeverCallsBackend()
    {
        Directory.CreateDirectory(folder);
        File.WriteAllText(Journal, "[{\"Id\":\"arbitrary_registry\",\"Before\":1,\"After\":2}]");
        var backend = new Fake();
        Assert.Throws<InvalidOperationException>(new AiSettingsTransaction(backend, Journal).Undo);
        Assert.Equal(0, backend.Writes); Assert.True(File.Exists(Journal));
    }

    [Fact]
    public void UnrepresentablePreviousValueAndDuplicatesAreRefused()
    {
        var backend = new Fake(); var tx = new AiSettingsTransaction(backend, Journal);
        backend.Values["scroll_lines"] = -1;
        Assert.Throws<InvalidOperationException>(() => tx.Prepare([Parse("scroll_lines", "3").Action!]));
        var action = Parse("pointer_speed", "14").Action!;
        Assert.Throws<InvalidOperationException>(() => tx.Prepare([action, action]));
        Assert.Equal(0, backend.Writes);
    }

    [Fact]
    public void CatalogueBoundariesAndPromptAreConsistent()
    {
        foreach (var s in AiWindowsSettings.All)
        {
            Assert.True(s.AcceptsStored(s.Min)); Assert.True(s.AcceptsStored(s.Max));
            Assert.False(s.AcceptsStored(s.Min - 1)); Assert.False(s.AcceptsStored(s.Max + 1));
            Assert.Contains(s.Id, AiWindowsSettings.Prompt);
        }
        Assert.Contains("\"pointer_speed\":10", AiSafeActions.Prompt("faster", Catalog with { CurrentSettings = new Dictionary<string, int> { ["pointer_speed"] = 10 } }));
    }
    private sealed class Fake : IAiWindowsSettingsBackend
    {
        public Dictionary<string, int> Values { get; } = AiWindowsSettings.All.ToDictionary(s => s.Id, s => s.Min);
        public int Writes;
        public Action? BeforeWrite;
        public string? FailId, Locked;
        private readonly HashSet<string> written = [];
        public int Read(string id) => Values[id];
        public void Apply(string id, int value)
        {
            BeforeWrite?.Invoke();
            if (id == FailId) throw new InvalidOperationException("Fake failure");
            if (id == Locked && !written.Add(id)) throw new InvalidOperationException("Fake locked");
            Writes++; Values[id] = value;
        }
    }
    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}
