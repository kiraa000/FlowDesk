using System.Diagnostics;
using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteRegistryTests
{
    [Theory]
    [InlineData("HKCU\\Software\\Vendor", "HKEY_CURRENT_USER\\Software\\Vendor")]
    [InlineData("hkcu\\software\\vendor", "HKEY_CURRENT_USER\\software\\vendor")]
    [InlineData("HKLM\\SOFTWARE\\Microsoft", "HKEY_LOCAL_MACHINE\\SOFTWARE\\Microsoft")]
    [InlineData("HKCR\\.txt", "HKEY_CLASSES_ROOT\\.txt")]
    [InlineData("HKU\\S-1-5-21", "HKEY_USERS\\S-1-5-21")]
    [InlineData("HKCC\\System", "HKEY_CURRENT_CONFIG\\System")]
    [InlineData("HKEY_CURRENT_USER\\Environment", "HKEY_CURRENT_USER\\Environment")]
    [InlineData("HKCU/Software/Vendor", "HKEY_CURRENT_USER\\Software\\Vendor")]
    [InlineData("HKEY_LOCAL_MACHINE", "HKEY_LOCAL_MACHINE")]
    public void CanonicalizesHiveAbbreviationsAndFullNames(string input, string expected)
    {
        Assert.True(RegistryKeyPath.TryParse(input, out var path, out string? error), error);
        Assert.Equal(expected, path!.Canonical);
    }

    [Theory]
    [InlineData("")]
    [InlineData("HKXX\\Software")]
    [InlineData("HKCU\\\\Software")]
    [InlineData("HKCU\\Software\\..\\Run")]
    [InlineData("HKCU\\Soft*")]
    [InlineData("HKCU\\Soft?")]
    [InlineData("\\HKCU\\Software")]
    public void RejectsUnsafePaths(string input)
    {
        Assert.False(RegistryKeyPath.TryParse(input, out _, out string? error));
        Assert.False(string.IsNullOrWhiteSpace(error));
    }

    [Fact] public void RejectsOverlongPaths() =>
        Assert.False(RegistryKeyPath.TryParse("HKCU\\" + new string('a', RegistryKeyPath.MaxLength), out _, out _));

    [Theory]
    [InlineData("HKCU\\Software\\Mic", "HKEY_CURRENT_USER\\Software", "Mic")]
    [InlineData("HKCU\\Software", "HKEY_CURRENT_USER", "Software")]
    [InlineData("HKCU", "HKEY_CURRENT_USER", "")]
    [InlineData("HKCU\\Software\\", "HKEY_CURRENT_USER\\Software", "")]
    public void SplitsTheParentKeyFromTheTypedPrefix(string input, string parent, string partial)
    {
        Assert.True(RegistryKeyPath.TryParse(input, out var path, out _));
        var (actualParent, actualPartial) = RegistryKeyPath.Split(path!);
        Assert.Equal(parent, actualParent.Canonical);
        Assert.Equal(partial, actualPartial);
    }

    [Fact] public void SourceIsCommandsOnlyAndNeedsTheRegPrefix()
    {
        var fake = new FakeRegistry();
        var source = new RegistryCommandSource(fake, fake, fake.CopyAsync);
        Assert.Equal(PaletteMode.Commands, source.Mode);
        Assert.Empty(source.Query("HKCU\\Software"));
        Assert.Empty(source.Query("regx HKCU\\Software"));
        Assert.Empty(source.Query("reg"));
        Assert.Empty(source.Query("reg HKCU\\Software", PaletteMode.Windows));
        Assert.NotEmpty(source.Query("REG HKCU\\Software\\Mic"));
        Assert.NotEmpty(source.Query("reg hkcu/software/mic"));
    }

    [Fact] public void InvalidPathNeverTouchesTheRegistry()
    {
        var fake = new FakeRegistry();
        var source = new RegistryCommandSource(fake, fake, fake.CopyAsync);
        var row = Assert.Single(source.Query("reg HKXX\\Software"));
        Assert.Equal(CommandKind.Help, row.Item.Kind);
        Assert.Empty(fake.Calls); Assert.Empty(fake.Opened); Assert.Empty(fake.Copied);
    }

    [Fact] public async Task CopyAndOpenAreExplicitActionsOnly()
    {
        var fake = new FakeRegistry { Names = ["Microsoft", "Micro"] };
        var source = new RegistryCommandSource(fake, fake, fake.CopyAsync);
        var rows = source.Query("reg HKCU\\Software\\Mic").ToArray();
        Assert.Equal(2, rows.Length);
        Assert.Empty(fake.Opened); Assert.Empty(fake.Copied);
        var row = rows.Single(r => r.Item.Title == "Microsoft");
        await row.Item.Actions.Single(a => a.Title == "Copy path").Run();
        Assert.Equal(new[] { "HKEY_CURRENT_USER\\Software\\Microsoft" }, fake.Copied);
        Assert.Empty(fake.Opened);
        await row.Item.Actions.Single(a => a.Title == "Open in Regedit").Run();
        Assert.Equal(new[] { "HKEY_CURRENT_USER\\Software\\Microsoft" }, fake.Opened);
    }

    [Fact] public void EnumeratesOnlyBoundedImmediateChildren()
    {
        var fake = new FakeRegistry { Names = Enumerable.Range(0, 25).Select(i => "Key" + i).ToArray() };
        var source = new RegistryCommandSource(fake, fake, fake.CopyAsync);
        var rows = source.Query("reg HKLM\\SOFTWARE\\").ToArray();
        Assert.Equal("SOFTWARE", rows[0].Item.Title);
        Assert.Equal(RegistryCommandSource.MaxResults + 1, rows.Length);
        var call = Assert.Single(fake.Calls);
        Assert.Equal("HKEY_LOCAL_MACHINE\\SOFTWARE", call.Parent.Canonical);
        Assert.Equal("", call.Partial);
        Assert.Equal(RegistryCommandSource.MaxResults, call.Limit);
    }

    [Fact] public async Task HiveAndTrailingSeparatorOfferTheCurrentKeyInAdditionToChildren()
    {
        var fake = new FakeRegistry { Names = ["Microsoft", "Micro"] };
        var source = new RegistryCommandSource(fake, fake, fake.CopyAsync);
        var hive = source.Query("reg HKCU").ToArray();
        var hiveRow = hive[0];
        Assert.Equal("HKEY_CURRENT_USER", hiveRow.Item.Title);
        Assert.Equal("Registry key · HKEY_CURRENT_USER", hiveRow.Item.Subtitle);
        Assert.Contains(hive, r => r.Item.Title == "Microsoft");
        Assert.Empty(fake.Opened); Assert.Empty(fake.Copied);
        var key = source.Query("reg HKCU\\Software\\").ToArray();
        var keyRow = key[0];
        Assert.Equal("Software", keyRow.Item.Title);
        Assert.Equal("Registry key · HKEY_CURRENT_USER\\Software", keyRow.Item.Subtitle);
        Assert.Contains(key, r => r.Item.Title == "Microsoft");
        await keyRow.Item.Actions.Single(a => a.Title == "Copy path").Run();
        Assert.Equal(new[] { "HKEY_CURRENT_USER\\Software" }, fake.Copied);
        Assert.Empty(fake.Opened);
        await hiveRow.Item.Actions.Single(a => a.Title == "Open in Regedit").Run();
        Assert.Equal(new[] { "HKEY_CURRENT_USER" }, fake.Opened);
    }

    [Fact] public void RegeditLastKeyUsesTheComputerRootAndRequiresCanonicalInput()
    {
        Assert.True(RegistryKeyPath.TryParseCanonical("HKEY_CURRENT_USER\\Software\\Vendor", out var path, out _));
        Assert.Equal("Computer\\HKEY_CURRENT_USER\\Software\\Vendor", path!.RegeditLastKey);
        Assert.False(RegistryKeyPath.TryParseCanonical("HKCU\\Software", out _, out _));
        Assert.False(RegistryKeyPath.TryParseCanonical("HKEY_CURRENT_USER\\Software\\", out _, out _));
        Assert.False(RegistryKeyPath.TryParseCanonical("HKEY_LOCAL_MACHINE\\Soft*", out _, out _));
    }

    [Fact] public async Task AsyncQueryKeepsColdEnumerationOffTheCallerAndDropsLateCancelledResults()
    {
        var slow = new SlowAsyncRegistry(TimeSpan.FromMilliseconds(250)) { Names = ["Microsoft", "Micro"] };
        var source = new RegistryCommandSource(slow, slow, slow.CopyAsync, asyncCatalog: slow);
        var watch = Stopwatch.StartNew();
        var pending = source.QueryAsync("reg HKCU\\Software\\", PaletteMode.Commands, CancellationToken.None);
        Assert.True(watch.Elapsed.TotalMilliseconds < 100, $"QueryAsync blocked for {watch.Elapsed.TotalMilliseconds:F1} ms");
        var rows = await pending;
        Assert.Equal("Software", rows[0].Item.Title);
        Assert.Contains(rows, r => r.Item.Title == "Microsoft");
        Assert.Equal(1, slow.AsyncCalls);
        var cts = new CancellationTokenSource();
        var cancelled = source.QueryAsync("reg HKLM\\SOFTWARE\\", PaletteMode.Commands, cts.Token);
        cts.Cancel();
        Assert.Empty(await cancelled);
    }

    [Fact] public async Task StreamingPublishesTheFastSyncBatchBeforeASlowAsyncRegistryBatch()
    {
        var slow = new SlowAsyncRegistry(TimeSpan.FromMilliseconds(250)) { Names = ["Microsoft"] };
        var registry = new RegistryCommandSource(slow, slow, slow.CopyAsync, asyncCatalog: slow);
        var fast = new CommandItem("action:fast", "Reg HKCU\\Software", "", CommandKind.Action, "\uE8A5", () => Task.CompletedTask);
        var sync = new CommandSearch([new SnapshotCommandSource("all", () => [fast])], new PaletteUsageStore("not-written.json"), (_, _) => { });
        var stream = new PaletteStreamingSearch(sync, [registry], (_, _) => { }, _ => Task.CompletedTask);
        var cts = new CancellationTokenSource();
        await using var enumerator = stream.QueryAsync("reg HKCU\\Software", PaletteMode.Commands, cts.Token).GetAsyncEnumerator();
        var watch = Stopwatch.StartNew();
        Assert.True(await enumerator.MoveNextAsync());
        Assert.True(watch.Elapsed.TotalMilliseconds < 100, $"first batch took {watch.Elapsed.TotalMilliseconds:F1} ms");
        Assert.Contains(enumerator.Current, m => m.Item.Id == "action:fast");
        cts.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(async () => await enumerator.MoveNextAsync());
    }

    [Fact] public void QueriesAreCachedAndStayUnderTheLocalBudget()
    {
        var fake = new FakeRegistry { Names = ["Microsoft", "Micro", "MicrosoftEdge"] };
        var now = new DateTimeOffset(2026, 11, 23, 0, 0, 0, TimeSpan.Zero);
        var source = new RegistryCommandSource(fake, fake, fake.CopyAsync, () => now);
        Assert.NotEmpty(source.Query("reg HKCU\\Software\\Mic"));
        var watch = Stopwatch.StartNew();
        for (int i = 0; i < 1000; i++) Assert.NotEmpty(source.Query("reg HKCU\\Software\\Mic"));
        watch.Stop();
        Assert.Single(fake.Calls);
        Assert.True(watch.Elapsed.TotalMilliseconds / 1000 < 50, $"average {watch.Elapsed.TotalMilliseconds / 1000:F3} ms per query");
    }

    private sealed class FakeRegistry : IRegistryCatalog, IRegistryLauncher
    {
        public List<(RegistryKeyPath Parent, string Partial, int Limit)> Calls { get; } = [];
        public List<string> Opened { get; } = [];
        public List<string> Copied { get; } = [];
        public IReadOnlyList<string> Names { get; set; } = ["Microsoft", "Micro"];
        public IReadOnlyList<string> FindChildKeys(RegistryKeyPath parent, string partial, int limit)
        {
            Calls.Add((parent, partial, limit));
            return Names.Take(limit).ToArray();
        }
        public Task OpenInRegeditAsync(string canonicalPath) { Opened.Add(canonicalPath); return Task.CompletedTask; }
        public Task CopyAsync(string text) { Copied.Add(text); return Task.CompletedTask; }
    }

    private sealed class SlowAsyncRegistry(TimeSpan delay) : IRegistryCatalog, IRegistryCatalogAsync, IRegistryLauncher
    {
        private int asyncCalls;
        public IReadOnlyList<string> Names { get; set; } = ["Microsoft", "Micro"];
        public List<string> Opened { get; } = [];
        public List<string> Copied { get; } = [];
        public int AsyncCalls => Volatile.Read(ref asyncCalls);
        public IReadOnlyList<string> FindChildKeys(RegistryKeyPath parent, string partial, int limit) => Names.Take(limit).ToArray();
        public async Task<IReadOnlyList<string>> FindChildKeysAsync(RegistryKeyPath parent, string partial, int limit, CancellationToken token)
        {
            Interlocked.Increment(ref asyncCalls);
            await Task.Delay(delay).ConfigureAwait(false); // deliberately ignores the token to simulate a native call
            return FindChildKeys(parent, partial, limit);
        }
        public Task OpenInRegeditAsync(string canonicalPath) { Opened.Add(canonicalPath); return Task.CompletedTask; }
        public Task CopyAsync(string text) { Copied.Add(text); return Task.CompletedTask; }
    }
}
