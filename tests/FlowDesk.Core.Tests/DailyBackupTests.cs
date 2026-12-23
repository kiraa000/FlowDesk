using FlowDesk.Core.Model;
using FlowDesk.Core.Storage;

namespace FlowDesk.Core.Tests;

public sealed class DailyBackupTests : IDisposable
{
    private readonly string folder = Path.Combine(TestPaths.Root, "tidy", "daily-" + Guid.NewGuid().ToString("N"));
    private readonly Clock clock = new();
    public DailyBackupTests() => Directory.CreateDirectory(folder);
    public void Dispose() { try { Directory.Delete(folder, true); } catch (IOException) { } }

    private string[] Backups() => Directory.Exists(Path.Combine(folder, "backups"))
        ? Directory.GetFiles(Path.Combine(folder, "backups")).Select(f => Path.GetFileName(f)!).Order().ToArray() : [];
    private static FlowDeskData Named(string name) => new() { Workspaces = [new Workspace { Name = name }] };

    [Fact]
    public async Task First_change_of_a_day_keeps_the_file_from_before_it()
    {
        await new JsonStore(folder, clock).SaveAsync(Named("yesterday"));
        clock.Now = clock.Now.AddDays(1);
        var store = new JsonStore(folder, clock);
        store.Load(out _);
        await store.SaveAsync(Named("morning"));
        await store.SaveAsync(Named("noon"));

        string kept = Assert.Single(Backups());
        Assert.Contains("yesterday", File.ReadAllText(Path.Combine(folder, "backups", kept)));
    }

    [Fact]
    public async Task Only_the_newest_seven_are_kept_and_other_files_are_left_alone()
    {
        Directory.CreateDirectory(Path.Combine(folder, "backups"));
        File.WriteAllText(Path.Combine(folder, "backups", "flowdesk-mine.json"), "keep me");
        var store = new JsonStore(folder, clock);
        for (int day = 0; day < 12; day++) { await store.SaveAsync(Named("day" + day)); clock.Now = clock.Now.AddDays(1); }

        Assert.Equal(DailyBackups.Keep + 1, Backups().Length);
        Assert.Contains("flowdesk-mine.json", Backups());
        Assert.Contains("flowdesk-2026-01-12.json", Backups());
        Assert.DoesNotContain("flowdesk-2026-01-05.json", Backups());
    }

    [Fact]
    public async Task A_damaged_file_never_becomes_a_backup()
    {
        var store = new JsonStore(folder, clock);
        File.WriteAllText(store.FilePath, "{ not json");
        store.Load(out _);
        await store.SaveAsync(Named("fresh"));
        Assert.Empty(Backups());
    }

    [Fact]
    public async Task A_backup_problem_does_not_block_the_save()
    {
        var store = new JsonStore(folder, clock);
        await store.SaveAsync(Named("one"));
        File.WriteAllText(Path.Combine(folder, "backups"), "a file where the folder should be");
        await store.SaveAsync(Named("two"));
        Assert.Contains("two", File.ReadAllText(store.FilePath));
    }

    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 12, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
        public override TimeZoneInfo LocalTimeZone => TimeZoneInfo.Utc;
    }
}
