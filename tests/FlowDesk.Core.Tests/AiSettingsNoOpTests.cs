using System.Text.Json;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class AiSettingsNoOpTests : IDisposable
{
    private readonly string folder = Path.Combine(@"D:\Workspace\_tmp\task-053", "no-op-" + Guid.NewGuid().ToString("N"));
    private static readonly AiActionCatalog Catalog = new([], [], [], []);
    private static AiActionDecision Setting(string id, string value) => Assert.Single(AiSafeActions.Parse(
        "{\"actions\":[{\"name\":\"set_setting\",\"setting\":" + JsonSerializer.Serialize(id) + ",\"value\":" + value + "}]}", Catalog));

    [Fact]
    public void Mixed_plan_drops_unchanged_preview_rows_writes_and_undo_entries()
    {
        var backend = new Backend();
        var journal = Path.Combine(folder, "undo.json");
        var tx = new AiSettingsTransaction(backend, journal);
        AiActionDecision[] decisions = [Setting("pointer_speed", "14"), Setting("accent_title_bars", "true")];
        var changes = tx.Prepare(decisions.Select(d => d.Action!));
        Assert.Equal("pointer_speed", Assert.Single(changes).Id);
        var preview = AiWindowsSettings.Preview(decisions, changes);
        Assert.Equal("Pointer speed: 10 → 14", Assert.Single(preview).Display);
        tx.Apply(changes);
        Assert.DoesNotContain("accent_title_bars", File.ReadAllText(journal));
        Assert.Equal(new[] { "pointer_speed" }, backend.Writes);
        tx.Undo();
        Assert.Equal(new[] { "pointer_speed", "pointer_speed" }, backend.Writes);
        Assert.Equal(10, backend.Read("pointer_speed"));
    }

    [Fact]
    public void Entire_no_op_has_no_rows_no_execution_and_no_undo_journal()
    {
        var backend = new Backend();
        var tx = new AiSettingsTransaction(backend, Path.Combine(folder, "undo.json"));
        AiActionDecision[] decisions = [Setting("accent_title_bars", "true")];
        var changes = tx.Prepare(decisions.Select(d => d.Action!));
        Assert.Empty(changes);
        Assert.Empty(AiWindowsSettings.Preview(decisions, changes));
        tx.Apply(changes);
        Assert.Empty(backend.Writes);
        Assert.False(tx.HasUndo);
        Assert.Throws<InvalidOperationException>(() => tx.Prepare([decisions[0].Action!, decisions[0].Action!]));
    }

    [Fact]
    public void Theme_preview_only_lists_the_half_that_changes_and_keeps_other_decisions()
    {
        var backend = new Backend();
        var tx = new AiSettingsTransaction(backend, Path.Combine(folder, "undo.json"));
        var theme = AiSafeActions.Validate("theme", "light", null, Catalog);
        var other = AiSafeActions.Validate("volume", "40", null, Catalog);
        var refused = AiSafeActions.Validate("bad", null, null, Catalog);
        var changes = tx.Prepare([theme.Action!]);
        Assert.Equal("app_theme", Assert.Single(changes).Id);
        var preview = AiWindowsSettings.Preview([theme, other, refused], changes);
        Assert.Equal("App theme: dark → light", preview[0].Display);
        Assert.Equal(other, preview[1]);
        Assert.Equal(refused, preview[2]);
    }

    private sealed class Backend : IAiWindowsSettingsBackend
    {
        public readonly Dictionary<string, int> Values = new() { ["pointer_speed"] = 10, ["accent_title_bars"] = 1, ["app_theme"] = 0, ["windows_theme"] = 1 };
        public readonly List<string> Writes = [];
        public int Read(string id) => Values[id];
        public void Apply(string id, int value) { Writes.Add(id); Values[id] = value; }
    }
    public void Dispose() { if (Directory.Exists(folder)) Directory.Delete(folder, true); }
}
