using System.Xml.Linq;

namespace FlowDesk.App.Tests;

public sealed class AppPickerWiringTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void All_app_chooser_callers_use_the_shared_picker()
    {
        foreach (var path in new[] { new[] { "Views", "WorkspaceEditor.xaml.cs" },
                     new[] { "Views", "SettingsPage.xaml.cs" }, new[] { "ViewModels", "PageViewModels.cs" },
                     new[] { "ViewModels", "FocusViewModel.cs" } })
            Assert.Contains("Ui.PickAppsAsync(", Source(path));
        Assert.Contains("PickAppsAsync(multiple: true)", Source("ViewModels", "FocusViewModel.cs"));
        Assert.DoesNotContain("Browse for .exe", Source("Views", "FocusPage.xaml"));
        Assert.DoesNotContain("Browse for .exe", Source("Views", "WorkspaceDetailsPage.xaml"));
    }

    [Fact]
    public void Picker_uses_segmented_sources_search_icons_and_secondary_browse()
    {
        var doc = XDocument.Parse(Source("Views", "AppPicker.xaml"));
        Assert.DoesNotContain(doc.Descendants(), e => e.Name.LocalName == "ComboBox");
        Assert.Equal(new[] { "Installed", "Open now" }, doc.Descendants().Where(e => e.Name.LocalName == "SelectorBarItem").Select(e => (string?)e.Attribute("Text")));
        Assert.Contains(doc.Descendants(), e => e.Name.LocalName == "TextBox" && (string?)e.Attribute("AutomationProperties.Name") == "Find an app");
        Assert.Contains(doc.Descendants(), e => e.Name.LocalName == "HyperlinkButton" && (string?)e.Attribute("Content") == "Browse for a program…");
        XNamespace services = "using:FlowDesk.App.Services";
        var image = Assert.Single(doc.Descendants(), e => e.Name.LocalName == "Image");
        Assert.NotNull(image.Attribute(services + "IconSource.Path"));
        Assert.NotNull(image.Attribute(services + "IconSource.Aumid"));
        Assert.NotNull(image.Attribute(services + "IconSource.Fallback"));
    }

    [Fact]
    public void Source_switch_uses_stable_tags_and_initializes_the_selector_not_just_its_visual()
    {
        var view = Source("Views", "AppPicker.xaml.cs");
        Assert.Contains("Sources.SelectedItem = InstalledSource", view);
        Assert.Contains("string? source = sender.SelectedItem?.Tag as string;", view);
        Assert.Contains("if (active) await LoadAsync(source);", view);
        Assert.DoesNotContain("LoadAsync()", view);
        Assert.DoesNotContain("Sources.SelectedItem == Sources.Items", view);
        var doc = XDocument.Parse(Source("Views", "AppPicker.xaml"));
        var tabs = doc.Descendants().Where(e => e.Name.LocalName == "SelectorBarItem").ToArray();
        Assert.Equal(new[] { "installed", "open" }, tabs.Select(e => (string?)e.Attribute("Tag")));
        Assert.All(tabs, e => Assert.Null(e.Attribute("IsSelected")));
        Assert.Contains(doc.Descendants(), e => e.Name.LocalName == "SolidColorBrush" &&
            (string?)e.Attribute("Color") == "{ThemeResource TextFillColorPrimary}");
    }

    [Fact]
    public void Load_decision_only_uses_the_source_captured_at_event_entry_before_any_ui_callbacks()
    {
        var view = Source("Views", "AppPicker.xaml.cs");
        string handler = view.Split("private async void SourceChanged", StringSplitOptions.None)[1]
            .Split("private async Task LoadAsync", StringSplitOptions.None)[0];
        Assert.True(handler.IndexOf("sender.SelectedItem", StringComparison.Ordinal) <
            handler.IndexOf("await LoadAsync(source)", StringComparison.Ordinal));
        string loader = view.Split("private async Task LoadAsync(string? source)", StringSplitOptions.None)[1]
            .Split("private void TraceSource", StringSplitOptions.None)[0];
        Assert.Contains("AppPickerSources.LoadAsync(source, PaletteShellIndex.InstalledAppsAsync, openNow)", loader);
        Assert.DoesNotContain("SelectedItem", loader);
        Assert.DoesNotContain("Sources.", loader.Replace("AppPickerSources.", "", StringComparison.Ordinal));
        Assert.Contains("TraceSource(\"selection\", source);", handler);
        Assert.Contains("FLOWDESK_PICKER_DIAGNOSTICS_LOG", view);
        var doc = XDocument.Parse(Source("Views", "AppPicker.xaml"));
        Assert.Equal("SourceChanged", (string?)Assert.Single(doc.Descendants(), e => e.Name.LocalName == "SelectorBar").Attribute("SelectionChanged"));
    }

    [Fact]
    public void Picker_loads_off_thread_and_guards_late_results_and_focuses_search()
    {
        var view = Source("Views", "AppPicker.xaml.cs");
        Assert.Contains("current != generation", view);
        Assert.Contains("Unloaded +=", view);
        Assert.Contains("VirtualKey.Down", view); Assert.Contains("VirtualKey.Enter", view);
        Assert.Contains("No apps found", view); Assert.Contains("Apps could not be loaded", view);
        var service = Source("Services", "UserInteraction.cs");
        Assert.Contains("dialog.Opened += (_, _) => picker.FocusSearch()", service);
        Assert.Contains("Task.Run<IReadOnlyList<AppChoice>>", service);
        Assert.Contains("ShellLauncher.StableApp(item.App!)", Source("Services", "OpenWindowAppChoices.cs"));
    }

    [Fact]
    public void Down_in_multiple_mode_focuses_the_list_without_replacing_the_selection()
    {
        var view = Source("Views", "AppPicker.xaml.cs");
        Assert.Contains("AppPickerKeys.DownSelection(multiple, Apps.Items.Count)", view);
        Assert.Contains("if (index >= 0) Apps.SelectedIndex = index;", view);
        Assert.Contains("FocusFirstApp();", view);
        Assert.Contains("Apps.ContainerFromIndex(0) is Control container", view);
    }

    [Fact]
    public void One_content_dialog_per_root_and_click_handlers_do_not_escape()
    {
        var guard = Source("Services", "DialogGuard.cs");
        Assert.Contains("GetOpenPopupsForXamlRoot", guard);
        Assert.Contains("is ContentDialog", guard);
        var service = Source("Services", "UserInteraction.cs");
        Assert.Contains("DialogGuard.IsOpen(root.XamlRoot)", service);
        Assert.Contains("if (!TryBeginDialog())", service);
        Assert.Contains("new CrashLog().TryWrite(CrashSource.UiThread, ex)", service);
        Assert.Contains("new CrashLog().TryWrite(CrashSource.UiThread, ex)", Source("Views", "WorkspaceEditor.xaml.cs"));
    }

    [Fact]
    public void Custom_editor_closes_before_picker_and_preserves_unsaved_form()
    {
        var source = Source("Views", "SettingsPage.xaml.cs");
        Assert.Contains("editor.PickAppRequested += () => { pickApp = true; dialog.Hide(); }", source);
        Assert.Contains("await dialog.ShowAsync();", source);
        Assert.Contains("editor.SetApp(app)", source);
        Assert.Contains("while (pickApp)", source);
    }
}
