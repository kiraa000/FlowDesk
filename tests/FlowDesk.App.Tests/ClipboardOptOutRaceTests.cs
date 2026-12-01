using System.Reflection;
using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

/// <summary>
/// Deterministic regression for the opt-out tombstone: rapid opt-out then opt-in must purge the old
/// history before the newer epoch is accepted, and queued stale saves must never resurrect it.
/// DPAPI writes stay inside one disposable folder under TestPaths.Root.
/// </summary>
public sealed class ClipboardOptOutRaceTests
{
    private static readonly string Root = Path.Combine(TestPaths.Root, "036b-tests");
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 10, 0, 0, TimeSpan.FromHours(2));
    private const string HistorySentinel = "OPT-OUT-RACE-OLD-HISTORY-036B";
    private const string FreshSentinel = "OPT-OUT-RACE-FRESH-TEXT-036B";

    private static string NewFolder()
    {
        Directory.CreateDirectory(Root);
        string folder = Path.Combine(Root, "race-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string StorePath(string folder) => Path.Combine(folder, "clipboard-history.dpapi");

    private static void Cleanup(string folder)
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static object Gate(EncryptedClipboardStore store) =>
        typeof(EncryptedClipboardStore)
            .GetField("gate", BindingFlags.Instance | BindingFlags.NonPublic)?.GetValue(store)
        ?? throw new InvalidOperationException("EncryptedClipboardStore.gate was not found.");

    [Fact]
    public async Task RapidOptOutThenOptInCannotSkipTheOldEpochPurge()
    {
        string folder = NewFolder();
        try
        {
            var store = new EncryptedClipboardStore(folder);
            await store.ConfigureAsync(true);
            await store.SaveAsync([new ClipboardEntry(1, HistorySentinel, Now)]);
            Assert.True(File.Exists(StorePath(folder)));

            object gate = Gate(store);
            Task<ClipboardEntry[]> off, on;
            bool held = false;
            Monitor.Enter(gate, ref held);
            try
            {
                // The test thread owns the gate reentrantly, so both background workers are queued
                // and unable to reach either the purge or the epoch check until the gate is released.
                off = store.ConfigureAsync(false);
                on = store.ConfigureAsync(true);
                Assert.False(on.IsCompleted);
            }
            finally
            {
                if (held) Monitor.Exit(gate);
            }

            Assert.Empty(await off);
            ClipboardEntry[] enabled = await on;
            Assert.Empty(enabled);
            Assert.False(File.Exists(StorePath(folder)));
            Assert.False(File.Exists(StorePath(folder) + ".tmp"));
            Assert.Empty(await new EncryptedClipboardStore(folder).ConfigureAsync(true));
        }
        finally { Cleanup(folder); }
    }

    [Fact]
    public async Task QueuedStaleSavesAndRapidTogglingDoNotResurrectHistoryAndAFreshSaveWins()
    {
        string folder = NewFolder();
        try
        {
            var store = new EncryptedClipboardStore(folder);
            await store.ConfigureAsync(true);
            await store.SaveAsync([new ClipboardEntry(1, HistorySentinel, Now)]);

            Task staleFirst = store.SaveAsync([new ClipboardEntry(2, HistorySentinel + "-1", Now)]);
            Task staleSecond = store.SaveAsync([new ClipboardEntry(3, HistorySentinel + "-2", Now)]);
            Task<ClipboardEntry[]> off = store.ConfigureAsync(false);
            Task<ClipboardEntry[]> on = store.ConfigureAsync(true);
            await Task.WhenAll(staleFirst, staleSecond, off, on);

            Assert.False(File.Exists(StorePath(folder)));
            Assert.False(File.Exists(StorePath(folder) + ".tmp"));
            Assert.Empty(await new EncryptedClipboardStore(folder).ConfigureAsync(true));

            await store.SaveAsync([new ClipboardEntry(4, FreshSentinel, Now.AddSeconds(1))]);
            ClipboardEntry[] reloaded = await new EncryptedClipboardStore(folder).ConfigureAsync(true);
            Assert.Equal(FreshSentinel, Assert.Single(reloaded).Text);
            Assert.DoesNotContain(HistorySentinel, reloaded[0].Text, StringComparison.Ordinal);
        }
        finally { Cleanup(folder); }
    }
}

/// <summary>Source-level guards; these never call native UI, clipboard or hooks.</summary>
public sealed class ClipboardOptOutRaceSourceTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void OptOutTombstoneIsProcessedBeforeTheEpochCheckAndBeforeAnyNewWrite()
    {
        string source = Source("Services", "EncryptedClipboardStore.cs");

        int purgeOnRead = source.IndexOf(
            "PurgeIfPending(); // opt-out cannot be skipped by a rapid opt-in with a newer epoch", StringComparison.Ordinal);
        int epochCheck = source.IndexOf("if (epoch != expected) return [];", StringComparison.Ordinal);
        int purgeOnSave = source.IndexOf("PurgeIfPending();", epochCheck, StringComparison.Ordinal);
        int write = source.IndexOf("File.WriteAllBytes(path + \".tmp\", encrypted);", StringComparison.Ordinal);

        Assert.True(purgeOnRead >= 0 && epochCheck > purgeOnRead);
        Assert.True(purgeOnSave > epochCheck && write > purgeOnSave);
        Assert.Contains("if (!enabled || expected != epoch || version != revision) return;", source);
    }

    [Fact]
    public void ExpansionSuffixValidationRequiresACollapsedSelectionAndAnExactSuffix()
    {
        string source = Source("Services", "ExpansionTarget.cs");

        Assert.Contains("if (expectedSuffix is not null && !HasSuffix(element, expectedSuffix)) return null;", source);
        Assert.Contains("Marshal.ThrowExceptionForHR(range.CompareEndpoints(0, range, 1, out int distance));", source);
        Assert.Contains("if (distance != 0) return false; // a selection must never be replaced by simulated backspace", source);
        Assert.Contains("if (moved != -suffix.Length) return false;", source);
        Assert.Contains("return string.Equals(text, suffix, StringComparison.OrdinalIgnoreCase);", source);
    }

    [Fact]
    public void FinalRuntimeAllowsAndTimeGuardsProtectInjection()
    {
        string source = Source("Services", "SnippetExpansionService.cs");

        Assert.Contains("if (replacement.Length > 16000 || target != ExpansionTarget.Read(keyword + \" \") || Buffer.Reader.TryPeek(out _) ||", source);
        Assert.Contains("key.Epoch != Buffer.Epoch || !Volatile.Read(ref enabled) || RuntimeAllows?.Invoke() == false ||", source);
        Assert.Contains("Environment.TickCount64 - key.Time > 250 || ModifiersDown()) continue;", source);
        Assert.Contains("Inject(keyword.Length + 1, replacement + \" \");", source);
    }
}
