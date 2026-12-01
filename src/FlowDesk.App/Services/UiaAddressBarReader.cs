using System.Runtime.InteropServices;
using FlowDesk.Core.Focus;

namespace FlowDesk.App.Services;

/// <summary>
/// Reads the active tab address of a browser window through UI Automation. The UI Automation client is
/// created and used on a worker thread; the caller waits at most 500 ms. A read that is still running keeps
/// the single-flight guard, so a hung browser never piles up threads or blocks the Focus timer.
/// The fallback scan walks the control tree and never enters a Document subtree (the web page itself).
/// </summary>
internal sealed class UiaAddressBarReader
{
    private const int TreeScopeDescendants = 4;
    private const int ControlTypePropertyId = 30003;
    private const int HasKeyboardFocusPropertyId = 30008;
    private const int AutomationIdPropertyId = 30011;
    private const int ValueValuePropertyId = 30045;
    private const int EditControlTypeId = 50004;
    private const int DocumentControlTypeId = 50030;
    private const int MaxTreeDepth = 12;
    private static readonly TimeSpan Timeout = TimeSpan.FromMilliseconds(500);
    private static readonly string[] AddressBarIds = ["addressEditBox", "urlbar-input", "urlbar"];

    private int busy;

    public BrowserTab Read(long windowHandle)
    {
        if (Interlocked.CompareExchange(ref busy, 1, 0) != 0) return default;
        try
        {
            var task = Task.Run(() => ReadCore(windowHandle));
            return task.Wait(Timeout) ? task.Result : new BrowserTab(null, false, BrowserReadStatus.Timeout);
        }
        catch (Exception ex) { return new BrowserTab(null, false, BrowserReadStatus.Error, ex.GetType().Name); }
    }

    private BrowserTab ReadCore(long windowHandle)
    {
        IUIAutomation? automation = null;
        IUIAutomationElement? root = null;
        try
        {
            var type = Type.GetTypeFromCLSID(new Guid("ff48dba4-60ef-4201-aa87-54103eef594e"));
            if (type is null) return default;
            automation = (IUIAutomation?)Activator.CreateInstance(type);
            if (automation is null) return default;
            automation.ElementFromHandle((nint)windowHandle, out root);
            if (root is null) return default;

            // Fast path: the known Chromium/Firefox omnibox automation ids.
            foreach (string id in AddressBarIds)
            {
                var found = Find(automation, root, AutomationIdPropertyId, id);
                try
                {
                    if (found is not { Length: > 0 }) continue;
                    var address = found.GetElement(0);
                    try
                    {
                        string? value = ValueOf(address);
                        bool editing = BoolOf(address, HasKeyboardFocusPropertyId);
                        if (value is { Length: > 0 } || editing) return new BrowserTab(value, editing);
                    }
                    finally { Release(address); }
                }
                finally { Release(found); }
            }

            // Fallback: toolbar edits only. A Document subtree is the page and is never entered, so a page
            // form field cannot be mistaken for the address bar and a big page is not walked.
            return ScanToolbar(automation, root);
        }
        catch (Exception ex) { return new BrowserTab(null, false, BrowserReadStatus.Error, ex.GetType().Name); }
        finally
        {
            Release(root);
            Release(automation);
            Volatile.Write(ref busy, 0);
        }
    }

    private static BrowserTab ScanToolbar(IUIAutomation automation, IUIAutomationElement root)
    {
        IUIAutomationTreeWalker? walker = null;
        try
        {
            // Control view matches what a person sees in the toolbar; starting there avoids raw-view noise.
            automation.get_ControlViewWalker(out walker);
            if (walker is null) return default;
            return Walk(walker, root, 0) ?? default;
        }
        catch (Exception) { return default; }
        finally { Release(walker); }
    }

    private static BrowserTab? Walk(IUIAutomationTreeWalker walker, IUIAutomationElement parent, int depth)
    {
        if (depth >= MaxTreeDepth) return null;
        IUIAutomationElement? child = null;
        walker.GetFirstChildElement(parent, out child);
        while (child is not null)
        {
            IUIAutomationElement? next = null;
            try
            {
                int controlType = IntOf(child, ControlTypePropertyId);
                if (controlType == EditControlTypeId)
                {
                    string? value = ValueOf(child);
                    if (value is not null && FocusSites.HostFromUrl(value) is not null)
                        return new BrowserTab(value, BoolOf(child, HasKeyboardFocusPropertyId));
                }
                else if (controlType != DocumentControlTypeId)
                {
                    if (Walk(walker, child, depth + 1) is { } nested) return nested;
                }
                walker.GetNextSiblingElement(child, out next);
            }
            finally { Release(child); }
            child = next;
        }
        Release(child);
        return null;
    }

    private static IUIAutomationElementArray? Find(IUIAutomation automation, IUIAutomationElement root, int propertyId, object value)
    {
        object? condition = null;
        try
        {
            automation.CreatePropertyCondition(propertyId, value, out condition);
            root.FindAll(TreeScopeDescendants, condition, out var found);
            return found;
        }
        catch (Exception) { return null; }
        finally { Release(condition); }
    }

    private static string? ValueOf(IUIAutomationElement? element)
    {
        if (element is null) return null;
        try
        {
            element.GetCurrentPropertyValue(ValueValuePropertyId, out object value);
            return value as string;
        }
        catch (Exception) { return null; }
    }

    private static int IntOf(IUIAutomationElement? element, int propertyId)
    {
        if (element is null) return -1;
        try
        {
            element.GetCurrentPropertyValue(propertyId, out object value);
            return value is int number ? number : -1;
        }
        catch (Exception) { return -1; }
    }

    private static bool BoolOf(IUIAutomationElement? element, int propertyId)
    {
        if (element is null) return false;
        try
        {
            element.GetCurrentPropertyValue(propertyId, out object value);
            return value is bool flag && flag;
        }
        catch (Exception) { return false; }
    }

    private static void Release(object? value)
    {
        // Only release references this code obtained. FinalReleaseComObject on a shared RCW would make
        // later calls through another reference return a disconnected object (or crash the runtime).
        if (value is null || !Marshal.IsComObject(value)) return;
        try { Marshal.ReleaseComObject(value); }
        catch (Exception) { /* a failed release must not fail the read */ }
    }
}
