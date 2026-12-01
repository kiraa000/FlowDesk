using FlowDesk.Core.Apps;
using FlowDesk.Core.Model;

namespace FlowDesk.Core.Tests;

public sealed class EditorAppSearchTests
{
    private static AppChoice Choice(string name, string exe = @"D:\Apps\app.exe", string detail = "") =>
        new("id:" + name + exe + detail, new WorkspaceItem { Name = name, Kind = ItemKind.App,
            App = new() { ExePath = exe } }, "", detail);

    [Fact]
    public void Open_window_replaces_its_installed_shortcut_in_one_marked_row()
    {
        var rows = EditorAppSearch.Combine(new(
            [Choice("Editor", @"D:\Apps\editor.exe")],
            [Choice("Editor", @"D:\Apps\editor.exe", "Desktop 1 · report")]));
        var row = Assert.Single(rows);
        Assert.True(row.IsOpen);
        Assert.Equal("Open now", row.Detail);
    }

    [Fact]
    public void Installed_and_open_only_apps_share_one_list_with_open_first()
    {
        var rows = EditorAppSearch.Combine(new(
            [Choice("Installed")],
            [Choice("Open only", @"D:\Apps\open.exe", "Desktop 1 · window")]));
        Assert.Equal(["Open only", "Installed"], rows.Select(r => r.Name));
        Assert.Equal(["Open now", ""], rows.Select(r => r.Detail));
        Assert.Equal([true, false], rows.Select(r => r.IsOpen));
    }

    [Fact]
    public void Different_shortcut_names_stay_distinct_even_for_the_same_executable()
    {
        var rows = EditorAppSearch.Combine(new(
            [Choice("Alpha"), Choice("Alpha work")], []));
        Assert.Equal(2, rows.Count);
    }

    [Fact]
    public void Search_is_word_based_case_insensitive_and_ranks_name_prefix_first()
    {
        var rows = EditorAppSearch.Combine(new(
            [Choice("Visual Studio Code"), Choice("Code"), Choice("Decode")], []));
        Assert.Equal(["Code", "Visual Studio Code", "Decode"],
            EditorAppSearch.Rank(rows, "code").Select(r => r.Name));
        Assert.Empty(EditorAppSearch.Rank(rows, "missing"));
        Assert.Equal(3, EditorAppSearch.Rank(rows, "CO").Count);
    }

    [Fact]
    public void Empty_search_keeps_open_windows_first_then_names()
    {
        var rows = EditorAppSearch.Combine(new(
            [Choice("Zed"), Choice("Alpha")],
            [Choice("Open", @"D:\Apps\open.exe")]));
        Assert.Equal(["Open", "Alpha", "Zed"], EditorAppSearch.Rank(rows, "  ").Select(r => r.Name));
    }

    [Fact]
    public void Find_returns_choices_by_their_own_id()
    {
        var open = Choice("Open", @"D:\Apps\open.exe");
        var search = new EditorAppSearch();
        search.SetSources(new([Choice("Installed")], [open]));
        Assert.Equal(open.Id, search.Find(open.Id)?.Id);
        Assert.Null(search.Find("missing"));
    }
}
