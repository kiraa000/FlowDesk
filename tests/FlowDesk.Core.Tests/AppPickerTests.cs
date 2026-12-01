using FlowDesk.Core.Apps;
using FlowDesk.Core.Model;
using FlowDesk.Core.Palette;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

public sealed class AppPickerTests
{
    private static AppChoice Choice(string name) => new(name, new() { Name = name, Kind = ItemKind.App, App = new() { ExePath = @"D:\Apps\" + name + ".exe" } });
    private static WindowInfo Window(string exe, string? aumid = null) => new()
    { Handle = 1, ProcessId = 1, Title = "", ClassName = "", NormalRect = default, Show = WindowShow.Normal, ExePath = exe, Aumid = aumid };

    [Fact]
    public void Shortcut_maps_target_arguments_working_directory_and_icon()
    {
        var choice = Assert.Single(AppCatalog.Build([new("Editor", @"D:\Apps\editor.exe", "--profile Work", @"D:\Work", IconPath: @"D:\Start\Editor.lnk")]));
        Assert.Equal(@"D:\Apps\editor.exe", choice.Item.App!.ExePath);
        Assert.Equal("--profile Work", choice.Item.App.Arguments);
        Assert.Equal(@"D:\Work", choice.Item.App.WorkingDirectory);
        Assert.Equal(@"D:\Start\Editor.lnk", choice.IconPath);
        Assert.False(choice.Item.ReopenLastTabs);
        Assert.Null(choice.Item.Window);
    }

    [Fact]
    public void Packaged_app_uses_aumid_not_inaccessible_executable()
    {
        var app = Assert.Single(AppCatalog.Build([new("Store app", @"D:\WindowsApps\version\app.exe", "ignored", Aumid: "Family_abc!App")])).Item;
        Assert.Equal("Family_abc!App", app.App!.Aumid);
        Assert.Empty(app.App.ExePath); Assert.Null(app.App.Arguments);
        Assert.Equal(100, WindowMatcher.Score(Window("ApplicationFrameHost.exe", "family_abc!app"), MatchSpec.For(app)));
        Assert.Equal(0, WindowMatcher.Score(Window("", "Other!App"), MatchSpec.For(app)));
    }

    [Theory]
    [InlineData("Uninstall Editor", @"D:\Apps\editor.exe")]
    [InlineData("Editor", @"D:\Apps\unins000.exe")]
    [InlineData("Editor help", @"D:\Apps\editor.exe")]
    [InlineData("Readme", @"D:\Apps\editor.exe")]
    [InlineData("Editor website", @"D:\Apps\editor.exe")]
    [InlineData("Editor", "https://example.com")]
    [InlineData("Editor", @"D:\Docs\help.pdf")]
    public void Support_and_non_program_shortcuts_are_omitted(string name, string target) =>
        Assert.Empty(AppCatalog.Build([new(name, target)]));

    [Fact]
    public void Duplicates_use_target_and_arguments_and_sort_by_name()
    {
        var apps = AppCatalog.Build([new("Zed", @"D:\Apps\zed.exe"), new("Alpha", @"D:\Apps\alpha.exe", "--one"),
            new("Alpha copy", @"d:\apps\ALPHA.exe", "--one"), new("Alpha work", @"D:\Apps\alpha.exe", "--two")]);
        Assert.Equal(new[] { "Alpha", "Alpha work", "Zed" }, apps.Select(a => a.Name));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void Discord_start_menu_duplicate_with_same_name_and_target_is_one_entry_without_arguments(bool argumentsFirst)
    {
        var plain = new AppShortcut("Discord", @"C:\Users\me\AppData\Local\Discord\Discord.exe");
        var wrapped = new AppShortcut("Discord", @"C:\Users\me\AppData\Local\Discord\Discord.exe", "--processStart Discord.exe");
        var app = Assert.Single(AppCatalog.Build(argumentsFirst ? [wrapped, plain] : [plain, wrapped]));
        Assert.Null(app.Item.App!.Arguments);
        Assert.Equal(@"C:\Users\me\AppData\Local\Discord\Discord.exe", app.Item.App.ExePath);
    }

    [Fact]
    public void Same_name_and_target_with_two_argument_sets_keeps_the_first_entry()
    {
        var apps = AppCatalog.Build([new("Discord", @"C:\Discord\Discord.exe", "--one"),
            new("Discord", @"C:\Discord\Discord.exe", "--two")]);
        Assert.Equal("--one", Assert.Single(apps).Item.App!.Arguments);
    }

    [Fact]
    public void Source_interface_is_inert_and_testable() => Assert.Single(AppCatalog.Read(new FakeSource()));
    private sealed class FakeSource : IInstalledAppSource
    { public IReadOnlyList<AppShortcut> Read() => [new("Editor", @"D:\Apps\editor.exe")]; }

    [Fact]
    public void Search_matches_all_words_case_insensitively_and_drops_hidden_selection()
    {
        var state = new AppPickerState(true); var code = Choice("Visual Studio Code");
        state.SetChoices([code, Choice("Notepad")]); state.Select([code]);
        state.Search("CODE visual"); Assert.Single(state.Visible); Assert.Single(state.Selected);
        state.Search("missing"); Assert.Empty(state.Visible); Assert.Empty(state.Selected);
    }

    [Fact]
    public void Single_selection_limits_results_and_source_switch_clears_selection()
    {
        var state = new AppPickerState(false); var choices = new[] { Choice("One"), Choice("Two") };
        state.SetChoices(choices); state.Select(choices); Assert.Single(state.Selected);
        state.SetChoices([Choice("Three")]); Assert.Empty(state.Selected);
    }

    [Fact]
    public void Switching_lists_both_ways_reapplies_current_search_and_never_falls_back_when_empty()
    {
        var state = new AppPickerState(false);
        var installed = new[] { Choice("Installed Editor"), Choice("Installed Browser") };
        var open = new[] { Choice("Open Editor"), Choice("Open Terminal") };
        state.Search("editor");
        state.SetChoices(installed);
        Assert.Equal("Installed Editor", Assert.Single(state.Visible).Name);
        state.SetChoices(open);
        Assert.Equal("Open Editor", Assert.Single(state.Visible).Name);
        state.Search("terminal");
        Assert.Equal("Open Terminal", Assert.Single(state.Visible).Name);
        state.SetChoices(installed);
        Assert.Empty(state.Visible);
        state.Search("");
        Assert.Equal(2, state.Visible.Count);
        state.SetChoices([]);
        Assert.Empty(state.Visible);
    }

    [Theory]
    [InlineData(false, 3, 0)]
    [InlineData(true, 3, AppPickerKeys.NoSelection)]
    [InlineData(false, 0, AppPickerKeys.NoSelection)]
    [InlineData(true, 0, AppPickerKeys.NoSelection)]
    public void Down_from_search_selects_a_row_only_in_single_mode(bool multiple, int count, int expected) =>
        Assert.Equal(expected, AppPickerKeys.DownSelection(multiple, count));

    [Fact]
    public void Multiple_selection_returns_independent_new_workspace_items()
    {
        var state = new AppPickerState(true); var choices = new[] { Choice("One"), Choice("Two") };
        state.SetChoices(choices); state.Select(choices); Assert.Equal(2, state.Selected.Count);
        var first = choices[0].CreateItem(); var second = choices[0].CreateItem();
        Assert.NotEqual(first.Id, second.Id); first.App!.Arguments = "edited";
        Assert.Null(second.App!.Arguments); Assert.Null(choices[0].Item.App!.Arguments);
    }

    [Fact]
    public void Case_sensitive_arguments_remain_distinct_in_single_selection()
    {
        var choices = AppCatalog.Build([new("Work", @"D:\Apps\editor.exe", "--profile Work"),
            new("Other", @"D:\Apps\editor.exe", "--profile work")]);
        Assert.Equal(2, choices.Count);
        var state = new AppPickerState(false); state.SetChoices(choices); state.Select([choices[0]]);
        Assert.Equal(choices[0].Id, Assert.Single(state.Selected).Id);
    }

    [Fact]
    public void Versioned_shortcut_is_saved_in_stable_squirrel_form_and_matches_real_window()
    {
        string root = Path.Combine(Path.GetTempPath(), "picker-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(root);
        try
        {
            string update = Path.Combine(root, "Update.exe"); File.WriteAllText(update, "");
            string versioned = Path.Combine(root, @"app-1.2.3\Discord.exe");
            var app = Assert.Single(AppCatalog.Build([new("Discord", versioned, "--test")])).Item;
            Assert.Equal(update, app.App!.ExePath);
            Assert.Equal("--processStart \"Discord.exe\" --process-start-args \"--test\"", app.App.Arguments);
            Assert.Equal("discord", ShellLauncher.WindowExeName(app.App));
            Assert.True(WindowMatcher.Score(Window(Path.Combine(root, @"app-9.0.0\Discord.exe")), MatchSpec.For(app)) >= WindowMatcher.Threshold);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Existing_squirrel_shortcut_arguments_are_not_wrapped_again()
    {
        var app = Assert.Single(AppCatalog.Build([new("Slack", @"D:\Slack\Update.exe", "--processStart slack.exe")])).Item.App!;
        Assert.Equal("--processStart slack.exe", app.Arguments); Assert.Equal("slack", ShellLauncher.WindowExeName(app));
    }

    [Fact]
    public void Packaged_custom_command_builds_safe_shell_activation_and_rejects_elevation()
    {
        var command = new CustomCommandDefinition("id", "Store app", "storeapp", CustomTargetKind.Program, "shell:AppsFolder\\Family_abc!App");
        Assert.Null(CustomCommandRules.Validate(command, [], _ => false));
        var plan = CustomCommandRules.Build(command, "");
        Assert.Equal("explorer.exe", plan.Target); Assert.Equal("\"shell:AppsFolder\\Family_abc!App\"", plan.Arguments);
        Assert.NotNull(CustomCommandRules.Validate(command with { RunAsAdmin = true }, []));
        Assert.NotNull(CustomCommandRules.Validate(command with { Arguments = "--something" }, []));
        Assert.NotNull(CustomCommandRules.Validate(command with { Target = command.Target + "\" --evil" }, []));
    }
}
