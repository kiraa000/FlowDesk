namespace FlowDesk.Core.Hotkeys;

/// <summary>One row of the palette shortcut sheet (Alt+Shift+K or "keys").</summary>
public sealed record ShortcutSheetRow(string Id, string Title, string Shortcut, string Group, bool Enabled);

/// <summary>One logical row of the Hotkeys page: bindings that share a group and label.</summary>
public sealed record ShortcutBindingRow(string Id, string Label, string Description, string Group, IReadOnlyList<HotkeyBinding> Bindings);

/// <summary>Builds the shortcut sheet from the effective (rebound) bindings. Rows follow the Hotkeys page
/// group order; turned-off shortcuts stay listed (marked Off) so the sheet shows what exists. Bindings that
/// share a label and group (Alt+W and Alt+Up) merge into one row, "Alt+W or Alt+Up".</summary>
public static class ShortcutSheet
{
    public static IReadOnlyList<ShortcutSheetRow> Rows(IReadOnlyList<HotkeyBinding> bindings, Func<string, bool> enabled, string? filter = null)
    {
        var rows = new List<ShortcutSheetRow>();
        foreach (var group in BindingRows(bindings))
        {
            bool on = group.Bindings.Any(b => enabled(b.Id));
            string keys = string.Join(" or ", group.Bindings.Where(b => enabled(b.Id) || !on).Select(b => b.Shortcut).Distinct(StringComparer.Ordinal));
            var row = new ShortcutSheetRow(group.Id, group.Label, keys, group.Group, on);
            if (Matches(row, filter)) rows.Add(row);
        }
        // Enabled rows first, keeping the group order inside each half.
        return rows.Where(r => r.Enabled).Concat(rows.Where(r => !r.Enabled)).ToArray();
    }

    /// <summary>
    /// Bindings grouped by the label they share inside their group. Both the shortcut sheet and the
    /// Hotkeys page use this, so a pair such as Alt+Shift+W / Alt+Shift+Up stays one visual row.
    /// </summary>
    public static IReadOnlyList<ShortcutBindingRow> BindingRows(IReadOnlyList<HotkeyBinding> bindings)
    {
        var rows = new List<ShortcutBindingRow>();
        foreach (var info in ShortcutPresentation.Groups)
        {
            var inGroup = bindings.Where(b => ShortcutPresentation.Group(b) == info.Group);
            foreach (var same in inGroup.GroupBy(b => b.Label, StringComparer.Ordinal))
            {
                var list = same.ToArray();
                rows.Add(new(list[0].Id, list[0].Label, list[0].Description, info.Title, list));
            }
        }
        return rows;
    }

    private static bool Matches(ShortcutSheetRow row, string? filter)
    {
        if (string.IsNullOrWhiteSpace(filter)) return true;
        foreach (string word in filter.Split(' ', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            if (!row.Title.Contains(word, StringComparison.OrdinalIgnoreCase) &&
                !row.Shortcut.Contains(word, StringComparison.OrdinalIgnoreCase) &&
                !row.Group.Contains(word, StringComparison.OrdinalIgnoreCase)) return false;
        }
        return true;
    }
}
