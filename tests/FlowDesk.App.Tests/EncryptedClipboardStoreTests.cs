using System.Text;
using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public sealed class EncryptedClipboardStoreTests
{
    private static readonly string Root = Path.Combine(TestPaths.Root, "036b-tests");
    private static readonly DateTimeOffset Now = new(2026, 11, 23, 9, 30, 0, TimeSpan.FromHours(2));
    private const string Sentinel = "SENTINEL-NOT-REAL-PLAINTEXT-036B";

    private static string NewFolder()
    {
        Directory.CreateDirectory(Root);
        string folder = Path.Combine(Root, "store-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static string StorePath(string folder) => Path.Combine(folder, "clipboard-history.dpapi");

    private static void Cleanup(string folder)
    {
        try { Directory.Delete(folder, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }

    private static bool Contains(byte[] haystack, byte[] needle) => haystack.AsSpan().IndexOf(needle) >= 0;

    [Fact]
    public async Task EncryptedRoundtripKeepsContentAndLeavesNoPlaintextOnDisk()
    {
        string folder = NewFolder();
        try
        {
            var store = new EncryptedClipboardStore(folder);
            Assert.Empty(await store.ConfigureAsync(true));

            var entries = new[]
            {
                new ClipboardEntry(1, Sentinel, Now, Pinned: true),
                new ClipboardEntry(2, "", Now, Kind: ClipboardContentKind.Image, Image: [1, 2, 3])
            };
            await store.SaveAsync(entries);

            byte[] raw = File.ReadAllBytes(StorePath(folder));
            Assert.NotEmpty(raw);
            Assert.False(Contains(raw, Encoding.UTF8.GetBytes(Sentinel)));
            Assert.False(Contains(raw, Encoding.Unicode.GetBytes(Sentinel)));

            var loaded = await new EncryptedClipboardStore(folder).ConfigureAsync(true);
            Assert.Equal(entries.Length, loaded.Length);
            Assert.Equal(Sentinel, loaded[0].Text);
            Assert.True(loaded[0].Pinned);
            Assert.Equal(Now, loaded[0].CapturedAt);
            Assert.Equal(new byte[] { 1, 2, 3 }, loaded[1].Image!);
        }
        finally { Cleanup(folder); }
    }

    [Fact]
    public async Task CorruptMalformedOversizeAndNullPayloadsFailClosed()
    {
        string folder = NewFolder();
        try
        {
            var store = new EncryptedClipboardStore(folder);
            await store.ConfigureAsync(true);
            await store.SaveAsync([new ClipboardEntry(1, Sentinel, Now)]);

            byte[] raw = File.ReadAllBytes(StorePath(folder));
            raw[^1] ^= 0xFF;
            File.WriteAllBytes(StorePath(folder), raw);
            Assert.Empty(await new EncryptedClipboardStore(folder).ConfigureAsync(true));

            File.WriteAllBytes(StorePath(folder), Encoding.UTF8.GetBytes("not-a-dpapi-blob"));
            Assert.Empty(await new EncryptedClipboardStore(folder).ConfigureAsync(true));

            using (var stream = new FileStream(StorePath(folder), FileMode.Create, FileAccess.Write))
                stream.SetLength(24L * 1024 * 1024 + 1);
            Assert.Empty(await new EncryptedClipboardStore(folder).ConfigureAsync(true));

            await store.SaveAsync(null!);
            Assert.Empty(await new EncryptedClipboardStore(folder).ConfigureAsync(true));
        }
        finally { Cleanup(folder); }
    }

    [Fact]
    public async Task OptOutDeletesTheEncryptedFileAndTemporaryFile()
    {
        string folder = NewFolder();
        try
        {
            var store = new EncryptedClipboardStore(folder);
            await store.ConfigureAsync(true);
            await store.SaveAsync([new ClipboardEntry(1, Sentinel, Now)]);
            File.WriteAllBytes(StorePath(folder) + ".tmp", [9, 9, 9]);
            Assert.True(File.Exists(StorePath(folder)));
            Assert.True(File.Exists(StorePath(folder) + ".tmp"));

            await store.ConfigureAsync(false);

            Assert.False(File.Exists(StorePath(folder)));
            Assert.False(File.Exists(StorePath(folder) + ".tmp"));
            Assert.Empty(await new EncryptedClipboardStore(folder).ConfigureAsync(true));
        }
        finally { Cleanup(folder); }
    }

    [Fact]
    public async Task QueuedSavesCannotResurrectHistoryAfterOptOut()
    {
        string folder = NewFolder();
        try
        {
            var store = new EncryptedClipboardStore(folder);
            await store.ConfigureAsync(true);
            var entries = Enumerable.Range(0, 200)
                .Select(i => new ClipboardEntry(i, $"queued-{i}", Now)).ToArray();

            Task save = store.SaveAsync(entries);
            Task disable = store.ConfigureAsync(false);
            await Task.WhenAll(save, disable);

            Assert.False(File.Exists(StorePath(folder)));
            Assert.False(File.Exists(StorePath(folder) + ".tmp"));
            Assert.Empty(await new EncryptedClipboardStore(folder).ConfigureAsync(true));
        }
        finally { Cleanup(folder); }
    }

    [Fact]
    public async Task TheLatestQueuedSaveWins()
    {
        string folder = NewFolder();
        try
        {
            var store = new EncryptedClipboardStore(folder);
            await store.ConfigureAsync(true);

            Task first = store.SaveAsync([new ClipboardEntry(1, "first", Now)]);
            Task second = store.SaveAsync([new ClipboardEntry(2, "second", Now.AddSeconds(1))]);
            await Task.WhenAll(first, second);

            var loaded = await new EncryptedClipboardStore(folder).ConfigureAsync(true);
            Assert.Single(loaded);
            Assert.Equal("second", loaded[0].Text);
        }
        finally { Cleanup(folder); }
    }
}

// Source-level guards; these never call native UI, clipboard or hooks.
public sealed class EncryptedClipboardStoreSourceContractTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void ExpansionTargetFailsClosedOnPasswordAndUnknownAccessibility()
    {
        string source = Source("Services", "ExpansionTarget.cs");

        Assert.Contains("GetCurrentPropertyValue(30019", source);
        Assert.Contains("FlowDesk.Core.Palette.TextExpansionSafety.AllowsTarget(false, false, password as bool?, focused as bool?,", source);
        Assert.Contains("control is int type && type == 50004, true, true)) return null;", source);
        Assert.Contains("if ((GetWindowLongPtrW(info.Focus, -16).ToInt64() & 0x20) != 0) return null;", source);
        Assert.Contains("if (!GetGUIThreadInfo(thread, ref info) || info.Flags != 0 || info.Focus == 0 || info.Caret == 0) return null;", source);
        Assert.Contains("Marshal.ThrowExceptionForHR(automation.GetFocusedElement(out element));", source);
        Assert.Contains("Marshal.ThrowExceptionForHR(element.GetCurrentPropertyValue(30019, out object password));", source);
        Assert.Contains("catch (Exception) { return null; }", source);
        Assert.Contains("if (id.Length == 0 || GetForegroundWindow() != window) return null;", source);
        Assert.Contains("Marshal.ReleaseComObject(element)", source);
        Assert.Contains("Marshal.ReleaseComObject(automation)", source);
        Assert.DoesNotContain("password is true", source);
    }

    [Fact]
    public void ElevatedAndUnknownTargetsAreBlockedForExpansionAndPaste()
    {
        string paste = Source("Services", "ClipboardPaste.cs");
        Assert.Contains("if (handle == 0) return true;", paste);
        Assert.Contains("if (!OpenProcessToken(handle, 8, out nint token)) return true;", paste);
        Assert.Contains("return !GetTokenInformation(token, 20, out int elevated, 4, out _) || elevated != 0;", paste);
        Assert.Contains("ElevatedOrUnknown(process), true, false)) return false;", paste);
        Assert.Contains("ElevatedOrUnknown(process), CommandPaletteWindow.Foreground == target, ModifiersDown())) return false;", paste);

        string target = Source("Services", "ExpansionTarget.cs");
        Assert.Contains("if (window == 0 || process == 0 || process == Environment.ProcessId || ClipboardPaste.ElevatedOrUnknown(process)) return null;", target);
    }

    [Fact]
    public void KeyboardHookOnlyBuffersAndSuppressesGameSessionAndInjectedKeys()
    {
        string host = Source("Services", "HotkeyHost.cs");
        Assert.Contains("Volatile.Read(ref _textExpansion)?.Buffer((int)info.VirtualKey, down, expansionModifiers.Shift,", host);
        Assert.Contains("(info.Flags & 0x10) != 0 || _gameMode || _sessionBlocked || _actions.IsPaused ||", host);
        Assert.Contains("expansionModifiers.Control || expansionModifiers.Alt || expansionModifiers.Win || Volatile.Read(ref _stopping) != 0);", host);
        Assert.Contains("internal void SetTextExpansion(FlowDesk.Core.Palette.TextExpansionBuffer? buffer) => Volatile.Write(ref _textExpansion, buffer);", host);
        Assert.Contains("GameModeRules.PassHooks(_gameMode, _paletteWindowsKey)", host);
        Assert.Contains("if (_gameMode && !GameModeRules.Retained(binding.Id)) return;", host);
        Assert.Contains("if (reason is 2 or 4 or 6 or 7) { _sessionBlocked = true;", host);
        Assert.Contains("_sessionBlocked = false;", host);

        int start = host.IndexOf("private nint KeyboardHookProc", StringComparison.Ordinal);
        int end = host.IndexOf("private FlowDesk.Core.Palette.TextExpansionBuffer? _textExpansion", start, StringComparison.Ordinal);
        Assert.True(start >= 0 && end > start);
        string callback = host[start..end];
        Assert.DoesNotContain("SnippetExpander.Expand", callback);
        Assert.DoesNotContain("ClipboardTextReader.ReadExplicit", callback);
        Assert.DoesNotContain("ExpansionTarget.Read", callback);
        Assert.DoesNotContain("SnippetRules", callback);
        Assert.DoesNotContain("Buffer.Reset", callback);
        Assert.DoesNotContain("Inject(", callback);
    }

    [Fact]
    public void StoreUsesDpapiCurrentUserAndAtomicReplacement()
    {
        string source = Source("Services", "EncryptedClipboardStore.cs");
        Assert.Contains("CryptProtectData", source);
        Assert.Contains("CryptUnprotectData", source);
        Assert.DoesNotContain("CRYPTPROTECT_LOCAL_MACHINE", source);
        Assert.DoesNotContain("LocalMachine", source);
        Assert.Contains("File.Move(path + \".tmp\", path, overwrite: true);", source);
        Assert.Contains("if (!enabled || expected != epoch || version != revision) return;", source);
        Assert.Contains("CryptographicOperations.ZeroMemory(plain);", source);
    }

    [Fact]
    public void SnippetReaderDoesAllDecodingOffTheHookThread()
    {
        string service = Source("Services", "SnippetExpansionService.cs");
        Assert.Contains("public SnippetExpansionService() => _ = Task.Run(ReadAsync);", service);

        int configure = service.IndexOf("public void Configure(bool value", StringComparison.Ordinal);
        int read = service.IndexOf("private async Task ReadAsync()", configure, StringComparison.Ordinal);
        Assert.True(configure >= 0 && read > configure);
        string configured = service[configure..read];
        Assert.Contains("Buffer.Reset();", configured);
        Assert.Contains("Take(SnippetRules.MaxSnippets)", configured);
        Assert.DoesNotContain("SnippetExpander.Expand", configured);
        Assert.DoesNotContain("ClipboardTextReader.ReadExplicit", configured);
        Assert.DoesNotContain("ExpansionTarget.Read", configured);
        Assert.DoesNotContain("Inject(", configured);

        int modifiers = service.IndexOf("private static bool ModifiersDown()", read, StringComparison.Ordinal);
        Assert.True(modifiers > read);
        string reader = service[read..modifiers];
        Assert.Contains("await foreach (var key in Buffer.Reader.ReadAllAsync(stopped.Token))", reader);
        Assert.Contains("ExpansionTarget.Read()", reader);
        Assert.Contains("SnippetExpander.Expand(", reader);
        Assert.Contains("ClipboardTextReader.ReadForExpansion()", reader);
        Assert.Contains("Inject(keyword.Length + 1", reader);
        Assert.Contains("if (Buffer.Reader.TryPeek(out _)", reader);
        Assert.Contains("catch (Exception) { Volatile.Write(ref enabled, false); Buffer.Reset(); }", reader);

        int constructor = service.IndexOf("public SnippetExpansionService()", StringComparison.Ordinal);
        string beforeConfigure = service[constructor..configure];
        Assert.DoesNotContain("SnippetExpander.Expand", beforeConfigure);
        Assert.DoesNotContain("ClipboardTextReader.ReadExplicit", beforeConfigure);
        Assert.DoesNotContain("ExpansionTarget.Read", beforeConfigure);
    }
}
