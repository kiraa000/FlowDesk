using System.Reflection;
using System.Runtime.InteropServices;
using FlowDesk.App.Services;

namespace FlowDesk.App.Tests;

// Structural checks for the UI Automation/input seams; a real browser is required for behaviour.
public sealed class FocusSiteReaderTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void Fallback_walk_skips_document_subtrees_and_reports_address_focus()
    {
        var code = Source("Services", "UiaAddressBarReader.cs");
        Assert.Contains("DocumentControlTypeId = 50030", code);
        Assert.Contains("controlType != DocumentControlTypeId", code);
        Assert.Contains("HasKeyboardFocusPropertyId = 30008", code);
        Assert.Contains("get_ControlViewWalker", code);
        Assert.Contains("BoolOf(child, HasKeyboardFocusPropertyId)", code);
        Assert.Contains("MaxTreeDepth = 12", code);
    }

    [Fact]
    public void Uia_interop_members_follow_the_sdk_vtable_order()
    {
        Assert.Equal([
            "CompareElements", "CompareRuntimeIds", "GetRootElement", "ElementFromHandle", "ElementFromPoint",
            "GetFocusedElement", "GetRootElementBuildCache", "ElementFromHandleBuildCache",
            "ElementFromPointBuildCache", "GetFocusedElementBuildCache", "CreateTreeWalker", "get_ControlViewWalker",
            "get_ContentViewWalker", "get_RawViewWalker", "get_RawViewCondition", "get_ControlViewCondition",
            "get_ContentViewCondition", "CreateCacheRequest", "CreateTrueCondition", "CreateFalseCondition",
            "CreatePropertyCondition",
        ], Members(typeof(IUIAutomation)));
        Assert.Equal([
            "SetFocus", "GetRuntimeId", "FindFirst", "FindAll", "FindFirstBuildCache", "FindAllBuildCache",
            "BuildUpdatedCache", "GetCurrentPropertyValue",
            "GetCurrentPropertyValueEx", "GetCachedPropertyValue", "GetCachedPropertyValueEx",
            "GetCurrentPatternAs", "GetCachedPatternAs", "GetCurrentPattern",
        ], Members(typeof(IUIAutomationElement)));
        Assert.Equal([
            "GetParentElement", "GetFirstChildElement", "GetLastChildElement", "GetNextSiblingElement",
            "GetPreviousSiblingElement", "NormalizeElement",
        ], Members(typeof(IUIAutomationTreeWalker)));
        Assert.Equal(["get_Length", "GetElement"], Members(typeof(IUIAutomationElementArray)));

        // A [PreserveSig] getter would return the HRESULT instead of writing the length through the retval
        // pointer, which is exactly the kind of stack corruption that crashed the live build.
        var length = typeof(IUIAutomationElementArray).GetProperty("Length")!.GetMethod!;
        Assert.Null(length.GetCustomAttribute<PreserveSigAttribute>());
    }

    private static string[] Members(Type type) => type
        .GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.DeclaredOnly)
        .Select(method => method.Name).ToArray();

    [Fact]
    public void Held_modifiers_are_checked_and_send_uses_sendinput()
    {
        var input = Source("Services", "FocusSiteAccess.cs");
        Assert.Contains("CanSendCloseTab", input);
        Assert.Contains("GetAsyncKeyState", input);
        Assert.Contains("SendInput", input);
        Assert.DoesNotContain("keybd_event", input);
    }
}
