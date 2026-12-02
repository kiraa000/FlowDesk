using System.Text.RegularExpressions;
using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

/// <summary>
/// Source-level guards for the privacy/robustness fixes. They only read the copied AppSources:
/// no real clipboard read, native call, hook or desktop window is touched.
/// </summary>
public sealed class PalettePrivacyHardeningTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    private static string Slice(string source, string startMarker, string endMarker)
    {
        int start = source.IndexOf(startMarker, StringComparison.Ordinal);
        Assert.True(start >= 0, "missing start marker: " + startMarker);
        int end = source.IndexOf(endMarker, start + startMarker.Length, StringComparison.Ordinal);
        Assert.True(end > start, "missing end marker: " + endMarker);
        return source[start..end];
    }

    [Fact]
    public void OversizedSnippetExpansionInThePaletteReportsItsOwnMessage()
    {
        string sources = Source("Services", "PaletteV3Sources.cs");
        string run = Slice(sources, "Func<Task> Run(bool pasteMode)", "var actions");
        Assert.Contains("catch (InvalidOperationException ex) { notify?.Invoke(ex.Message); return Task.CompletedTask; }", run);
        Assert.Contains("message => notify(message)", Source("Services", "CommandPaletteService.Content.cs"));
    }

    [Fact]
    public void EveryFlowDeskClipboardWriteSetsTheExclusionMarkerFirst()
    {
        string service = Source("Services", "ClipboardHistoryService.cs").Replace("\r\n", "\n");
        foreach (string method in new[] { "public void Copy(string text)", "public void CopyFile(string path)" })
        {
            string body = Slice(service, method, "\n    }\n");
            string markerCall = method == "public void Copy(string text)" ? "SetPrivacyMarker(exclude, 1)" : "SetClipboardData(exclude, marker)";
            int marker = body.IndexOf(markerCall, StringComparison.Ordinal);
            int empty = body.IndexOf("EmptyClipboard()", StringComparison.Ordinal);
            Assert.True(marker > empty && empty >= 0, method + " must empty the clipboard, then set the exclusion marker");
        }
        string helper = Slice(service, "private static void SetPrivacyMarker", "public void CopyEntry");
        Assert.Contains("Marshal.WriteInt32(pointer, flag)", helper);
        Assert.Contains("if (SetClipboardData(format, marker) == 0) throw", helper);
        int fileMarker = service.IndexOf("SetClipboardData(exclude, marker)", service.IndexOf("public void CopyFile", StringComparison.Ordinal), StringComparison.Ordinal);
        int fileData = service.IndexOf("SetClipboardData(15, value)", service.IndexOf("public void CopyFile", StringComparison.Ordinal), StringComparison.Ordinal);
        Assert.True(fileMarker >= 0 && fileMarker < fileData, "CopyFile sets the exclusion marker before CF_HDROP");
    }

    [Fact]
    public void ExplicitReadIsUngatedButAutomaticExpansionHonoursPrivacyBeforeAndAfterRendering()
    {
        string reader = Source("Services", "ClipboardTextReader.cs");

        Assert.Contains("public static string ReadExplicit() => ReadCore(respectPrivacy: false);", reader);
        Assert.Contains("public static string ReadForExpansion() => ReadCore(respectPrivacy: true);", reader);

        // All three markers plus the failure flag feed one shared fail-closed decision.
        Assert.Contains("ExcludeClipboardContentFromMonitorProcessing", reader);
        Assert.Contains("CanIncludeInClipboardHistory", reader);
        Assert.Contains("CanUploadToCloudClipboard", reader);
        Assert.Contains("ClipboardPrivacyReader.Read(", reader);
        Assert.Contains("AllowsCapture(selfWrite: false)", reader);

        // The automatic path checks once before reading and again after delayed rendering.
        Assert.Equal(2, Regex.Matches(reader, @"respectPrivacy && !AllowsAutomaticRead\(\)").Count);
        int first = reader.IndexOf("if (respectPrivacy && !AllowsAutomaticRead()) return \"\";", StringComparison.Ordinal);
        int textHandle = reader.IndexOf("GetClipboardData(13)", StringComparison.Ordinal);
        int second = reader.IndexOf("if (respectPrivacy && !AllowsAutomaticRead()) return \"\";",
            first + 1, StringComparison.Ordinal);
        Assert.True(first >= 0 && textHandle > first && second > textHandle);
    }

    [Fact]
    public void AutomaticClipboardReadsShareOneFailClosedMarkerReader()
    {
        string reader = Source("Services", "ClipboardTextReader.cs");
        string capture = Source("Services", "ClipboardHistoryService.cs");
        string helper = Source("Services", "ClipboardPrivacyReader.cs");

        // Both call sites go through the one helper; neither keeps its own marker loop.
        Assert.Contains("ClipboardPrivacyReader.Read(", reader);
        Assert.Contains("ClipboardPrivacyReader.Read(", capture);
        Assert.DoesNotContain("uint? Flag(", reader);
        Assert.DoesNotContain("uint? ReadFlag(", capture);

        // The helper owns the marker read and the fail-closed decision.
        Assert.Contains("new ClipboardPrivacy(", helper);
        Assert.Contains("IsClipboardFormatAvailable(exclude)", helper);
        Assert.Contains("Flag(history)", helper);
        Assert.Contains("Flag(cloud)", helper);
        Assert.Contains("ClipboardPrivacyReader.Read(exclude, history, cloud)", capture);
    }

    [Fact]
    public void PaletteSnippetClipboardPlaceholderUsesThePrivacyRespectingRead()
    {
        string sources = Source("Services", "PaletteV3Sources.cs");
        string run = Slice(sources, "Func<Task> Run(bool pasteMode)", "var actions = new List<PaletteAction>");

        // A snippet that expands {clipboard} must not read marked clipboard content, even on paste.
        Assert.Contains("ClipboardTextReader.ReadForSnippet()", run);
        Assert.DoesNotContain("ClipboardTextReader.ReadExplicit", run);
    }

    [Fact]
    public void ExpansionReadsUseTheSnippetBoundSoClipboardTextIsNotReplacedWithSpaces()
    {
        // The AI preview needs an explicit over-limit value at 24,000; {clipboard} expansion is bounded at 32,000.
        Assert.Equal(AiTextSubmission.MaxCharacters, ClipboardTextReader.MaxCharacters(automatic: false));
        Assert.Equal(SnippetExpander.MaxExpandedLength, ClipboardTextReader.MaxCharacters(automatic: true));

        string reader = Source("Services", "ClipboardTextReader.cs");
        Assert.Contains("int limit = MaxCharacters(respectPrivacy);", reader);
        Assert.Contains("new string('x', limit + 1)", reader);
    }

    [Fact]
    public void OversizedExpansionNotifiesOnceAndKeepsExpansionEnabled()
    {
        string service = Source("Services", "SnippetExpansionService.cs");
        string read = Slice(service, "private async Task ReadAsync()", "private static bool ModifiersDown()");

        int expand = read.IndexOf("SnippetExpander.Expand(", StringComparison.Ordinal);
        int oversize = read.IndexOf("catch (InvalidOperationException ex)", StringComparison.Ordinal);
        Assert.True(expand >= 0 && oversize > expand);
        Assert.Contains("Notify?.Invoke(ex.Message)", read[oversize..]);
        Assert.Contains("sequence.Reset(); continue;", read[oversize..]);

        // Only an unexpected failure fails closed; one oversized expansion leaves the feature on.
        Assert.Single(Regex.Matches(read, @"Volatile\.Write\(ref enabled, false\)"));
        Assert.DoesNotContain("catch (InvalidOperationException) { Volatile.Write(ref enabled, false)", read);

        string clipboard = Source("Services", "CommandPaletteService.ClipboardV3.cs");
        Assert.Contains("Notify =", clipboard);
    }

    [Fact]
    public void KeyboardHookOnlyQueuesKeysAndNeverReadsClipboardText()
    {
        string host = Source("Services", "HotkeyHost.cs");
        string callback = Slice(host,
            "private nint KeyboardHookProc", "private FlowDesk.Core.Palette.TextExpansionBuffer? _textExpansion");

        Assert.Contains("_textExpansion)?.Buffer(", callback);
        Assert.DoesNotContain("ClipboardTextReader", callback);
        Assert.DoesNotContain("ReadForExpansion", callback);
        Assert.DoesNotContain("ReadExplicit", callback);
        Assert.DoesNotContain("SnippetExpander.Expand", callback);
        Assert.DoesNotContain("ExpansionTarget.Read", callback);

        string snippet = Source("Services", "SnippetExpansionService.cs");
        Assert.Contains("ClipboardTextReader.ReadForExpansion()", snippet);
        Assert.DoesNotContain("ClipboardTextReader.ReadExplicit", snippet);
    }

    [Fact]
    public void OversizedSnippetExpansionIsSkippedLocallyWithoutDisablingSnippets()
    {
        string service = Source("Services", "SnippetExpansionService.cs");
        string read = Slice(service, "private async Task ReadAsync()", "private static bool ModifiersDown()");

        int expand = read.IndexOf("SnippetExpander.Expand(", StringComparison.Ordinal);
        int oversize = read.IndexOf("catch (InvalidOperationException ex)", StringComparison.Ordinal);
        Assert.True(expand >= 0 && oversize > expand);

        // Only the outer unexpected failure fails closed; oversized content skips one expansion.
        Assert.Single(Regex.Matches(read, @"Volatile\.Write\(ref enabled, false\)"));
        Assert.Contains("catch (Exception) { Volatile.Write(ref enabled, false); Buffer.Reset(); }", read);
        Assert.DoesNotContain("catch (InvalidOperationException) { Volatile.Write(ref enabled, false)", read);

        // A refused SendInput skips one expansion with a notice; it never reaches the fail-closed catch.
        int inject = read.IndexOf("Inject(keyword.Length + 1", StringComparison.Ordinal);
        int injectCatch = read.IndexOf("catch (InjectionFailedException) { Notify?.Invoke(InjectionFailedException.Text); }", StringComparison.Ordinal);
        Assert.True(inject >= 0 && injectCatch > inject, "injection failure must be caught right after Inject");
        Assert.Contains("throw new InjectionFailedException();", service);
        Assert.DoesNotContain("Text expansion is unavailable.", service);
    }

    [Fact]
    public void VolumeFailuresReturnFalseAndNeverEscapeNativeExceptions()
    {
        string audio = Source("Services", "AudioOutputService.cs");
        string change = Slice(audio, "internal async Task<bool> ChangeVolumeAsync(string value)",
            "private static bool AccessMute");

        Assert.Contains("catch (Exception) { return false; }", change);
        Assert.Contains("SetMasterVolumeLevelScalar", change);
        // Native COM failures and bad input both settle as a static false, never a logged body.
        Assert.DoesNotContain("log(ex)", change);
        Assert.DoesNotContain("throw", change);
    }

    [Fact]
    public void PreviewGuardCancelsTheQueryWithoutRebuildingTheLanguageBox()
    {
        string guard = Source("Views", "CommandPaletteWindow.PreviewGuard.cs");

        Assert.Contains("if (contentPreview is null) return;", guard);
        Assert.Contains("query?.Cancel();", guard);
        Assert.Contains("KeyboardHint.Text = contentPreview.Hint;", guard);
        Assert.Contains("if (contentPreviewLanguageBox is { } language) PreviewLanguageChanged(language.Text);", guard);
        // Rebuilding the answer would clear the language TextBox and its unsent draft.
        Assert.DoesNotContain("RefreshResults(", guard);
        Assert.DoesNotContain("RenderAnswer(", guard);
        Assert.DoesNotContain("ShowContentPreview(", guard);
        Assert.DoesNotContain("Blocks.Clear(", guard);

        string contentAi = Source("Views", "CommandPaletteWindow.ContentAi.cs");
        string changed = Slice(contentAi, "private void PreviewLanguageChanged(string value)",
            "private bool RenderContentPreview()");
        Assert.DoesNotContain("RenderAnswer(", changed);
        Assert.DoesNotContain("AnswerBody.Blocks", changed);
    }

    [Fact]
    public void PreviewGuardAndRefreshCallbacksAreWiredAndUnwiredWithTheService()
    {
        string service = Source("Services", "CommandPaletteService.ClipboardV3.cs");

        string init = Slice(service, "private void InitializeClipboardV3()", "private void ConfigureExpansion()");
        Assert.Contains("window.BeforeQuery += window.SuppressQueryDuringContentPreview;", init);
        Assert.Contains("window.ContentPreviewClosed += RefreshAfterContentPreview;", init);

        string dispose = Slice(service, "private void DisposeClipboardV3()",
            "private Task<IReadOnlyList<CommandMatch>> QueryClipboardV3");
        Assert.Contains("window.BeforeQuery -= window.SuppressQueryDuringContentPreview;", dispose);
        Assert.Contains("window.ContentPreviewClosed -= RefreshAfterContentPreview;", dispose);

        // The content service owns a second handler and clears it again on dispose.
        string content = Source("Services", "CommandPaletteService.Content.cs");
        Assert.Contains("window.ContentPreviewClosed = OnContentPreviewClosed;", content);
        Assert.Contains("window.ContentPreviewClosed = null;", content);
    }
}
