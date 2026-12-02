using System.Reflection;
using System.Runtime.InteropServices;
using FlowDesk.App.Services;

namespace FlowDesk.App.Tests;

public sealed class SelectionCaptureStructureTests
{
    private static string Source(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Services", name));
    private static string ViewSource(string name) => File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "AppSources", "Views", name));
    [Fact] public void SelectionReadUsesOnlyBoundedNoncollapsedRangesOnWorker()
    {
        string source = Source("UiaSelectionReader.cs");
        Assert.Contains("Task.Run", source);
        Assert.Contains("Interlocked.CompareExchange", source);
        Assert.Contains("Volatile.Write(ref busy, 0)", source);
        Assert.Contains("ElementFromHandle(gui.Focus", source);
        Assert.Contains("GetAncestor(gui.Focus, 2) != target.Window", source);
        Assert.Contains("target.FocusWindow", source); // saved focus is used while the palette is foreground
        Assert.Contains("password is not bool isPassword", source);
        Assert.Contains("textPattern.GetSelection(out ranges)", source);
        Assert.Contains("CompareEndpoints(0, range, 1", source);
        Assert.Contains("if (distance == 0)", source);
        Assert.Contains("GetText(AiTextSubmission.MaxCharacters + 1", source);
        Assert.Contains("MoveEndpointByUnit", source);
        Assert.DoesNotContain("GetText(-1", source);
        Assert.DoesNotContain("30045", source); // ValueValue is the entire value, not the selection.
        Assert.DoesNotContain("GetClipboardData", source);
        Assert.DoesNotContain("SetForegroundWindow", source);
    }
    [Fact] public void ReplaceSelectionAlwaysReachesAVisibleCopyFallback()
    {
        string source = Source("CommandPaletteService.Selection.cs");
        Assert.Contains("SelectionTextRules.Same", source);
        Assert.Contains("SelectionStage.ReplaceReadFailed", source);
        Assert.Contains("SelectionStage.ReplaceSelectionChanged", source);
        Assert.Contains("SelectionStage.PasteRejected", source);
        Assert.Contains("SelectionStage.CopyFallback", source);
        Assert.Contains("clipboard.Copy(text)", source);
        Assert.Contains("The answer was copied instead.", source);
        Assert.Contains("could not be replaced or copied", source);
    }
    [Fact] public void StructureTestKeepsTheFocusTransactionContract()
    {
        string source = Source("CommandPaletteService.Selection.cs");
        Assert.Contains("SelectionPreviewTransaction.CaptureAsync", source);
        Assert.Contains("RestoreSelectionForegroundAsync", source);
        Assert.Contains("SelectionStage.CaptureStart", source);
        Assert.Contains("could not regain keyboard focus", source);
        string window = ViewSource("CommandPaletteWindow.Selection.cs");
        Assert.Contains("RequestForegroundWithInputAttachment", window);
        Assert.Contains("GetForegroundWindow() == hwnd", window);
        Assert.Contains("SelectionStage.ForegroundRestored", window);
        Assert.Contains("SelectionStage.ForegroundFailed", window);
    }
    [Fact] public void PasteAndReplaceShareTheThreeMarkerWriteBeforeText()
    {
        string write = Source("ClipboardHistoryService.cs");
        int start = write.IndexOf("public void Copy(string text)", StringComparison.Ordinal);
        int end = write.IndexOf("private static void SetPrivacyMarker", start, StringComparison.Ordinal);
        string copy = write[start..end];
        int text = copy.IndexOf("SetClipboardData(13, value)", StringComparison.Ordinal);
        foreach (string marker in new[] { "SetPrivacyMarker(exclude, 1)", "SetPrivacyMarker(history, 0)", "SetPrivacyMarker(cloud, 0)" })
        {
            int at = copy.IndexOf(marker, StringComparison.Ordinal);
            Assert.True(at >= 0 && at < text);
        }
        Assert.Contains("try { history.Copy(text); }", Source("SelectionCapture.cs"));
        Assert.Contains("Selection.PasteAsync(target, text", Source("CommandPaletteService.Selection.cs"));
        Assert.Contains("Selection.PasteAsync(target, text", Source("CommandPaletteService.AnswerActions.cs"));
    }
    [Fact] public void SelectionInteropKeepsSdkSlotsAndTranslatedHresults()
    {
        static string[] Members(Type type) => type.GetMethods(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly).Select(m => m.Name).ToArray();
        Assert.Equal(new[] { "RangeFromPoint", "RangeFromChild", "GetSelection" }, Members(typeof(ISelectionTextPattern)));
        Assert.Equal(new[] { "get_Length", "GetElement" }, Members(typeof(ISelectionTextRangeArray)));
        Assert.Equal(new[] { "Clone", "Compare", "CompareEndpoints", "ExpandToEnclosingUnit", "FindAttribute", "FindText",
            "GetAttributeValue", "GetBoundingRectangles", "GetEnclosingElement", "GetText", "Move", "MoveEndpointByUnit" }, Members(typeof(ISelectionTextRange)));
        Assert.Null(typeof(ISelectionTextRangeArray).GetProperty("Length")!.GetMethod!.GetCustomAttribute<PreserveSigAttribute>());
        Assert.Null(typeof(ISelectionTextRange).GetMethod("GetText")!.GetCustomAttribute<PreserveSigAttribute>());
    }
}
