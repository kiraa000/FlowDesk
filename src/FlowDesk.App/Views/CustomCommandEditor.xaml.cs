using FlowDesk.Core.Model;
using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Automation;

namespace FlowDesk.App.Views;

public sealed partial class CustomCommandEditor : UserControl
{
    private readonly string id;
    private readonly IReadOnlyList<CustomCommandDefinition> others;
    public event Action? PickAppRequested;
    public void SetApp(WorkspaceItem item)
    {
        if (item.App is not { } app) return;
        TargetBox.Text = !string.IsNullOrEmpty(app.Aumid) ? "shell:AppsFolder\\" + app.Aumid : app.ExePath;
        ArgumentsBox.Text = app.Arguments ?? "";
        if (!string.IsNullOrEmpty(app.Aumid)) AdminBox.IsChecked = false;
        if (string.IsNullOrWhiteSpace(CommandNameBox.Text)) CommandNameBox.Text = item.Name;
        IconBox.Text = !string.IsNullOrEmpty(app.Aumid) ? TargetBox.Text : app.ExePath;
    }
    public CustomCommandEditor(CustomCommandDefinition? existing, IReadOnlyList<CustomCommandDefinition> others)
    {
        this.others = others; id = existing?.Id ?? Guid.NewGuid().ToString("N");
        InitializeComponent();
        CommandNameBox.Text = existing?.Name ?? ""; KeywordsBox.Text = existing?.Keywords ?? "";
        KindBox.SelectedIndex = (int)(existing?.Kind ?? CustomTargetKind.Url);
        TargetBox.Text = existing?.Target ?? ""; ArgumentsBox.Text = existing?.Arguments ?? "";
        AdminBox.IsChecked = existing?.RunAsAdmin ?? false; IconBox.Text = existing?.Icon ?? "";
        foreach (var box in new[] { CommandNameBox, KeywordsBox, TargetBox, ArgumentsBox, IconBox }) box.TextChanged += (_, _) => Validate();
        KindBox.SelectionChanged += (_, _) => { UpdateBrowseTarget(); Validate(); };
        AdminBox.Checked += (_, _) => Validate(); AdminBox.Unchecked += (_, _) => Validate();
        UpdateBrowseTarget();
    }
    public CustomCommandDefinition Value => new(id, CommandNameBox.Text.Trim(), KeywordsBox.Text.Trim(),
        (CustomTargetKind)KindBox.SelectedIndex, TargetBox.Text.Trim(), ArgumentsBox.Text, AdminBox.IsChecked == true, IconBox.Text.Trim());
    public bool Validate()
    {
        ValidationText.Text = CustomCommandRules.Validate(Value, others) ?? "";
        return ValidationText.Text.Length == 0;
    }
    public void ShowError(string error) => ValidationText.Text = error;
    private void UpdateBrowseTarget()
    {
        BrowseTargetButton.Content = (CustomTargetKind)KindBox.SelectedIndex == CustomTargetKind.Program ? "Choose app…" : "Browse…";
        AutomationProperties.SetName(BrowseTargetButton,
            (CustomTargetKind)KindBox.SelectedIndex == CustomTargetKind.Program ? "Choose an app" : "Browse for target");
        BrowseTargetButton.Visibility =
        (CustomTargetKind)KindBox.SelectedIndex is CustomTargetKind.File or CustomTargetKind.Folder or CustomTargetKind.Program
            ? Visibility.Visible : Visibility.Collapsed;
    }
    private async void BrowseTarget_Click(object sender, RoutedEventArgs e)
    {
        var kind = (CustomTargetKind)KindBox.SelectedIndex;
        if (kind is not (CustomTargetKind.File or CustomTargetKind.Folder or CustomTargetKind.Program)) return;
        if (kind == CustomTargetKind.Program) { PickAppRequested?.Invoke(); return; }
        try
        {
            string? path = await App.ViewModels.Ui.PickPathAsync(kind == CustomTargetKind.Folder ? ItemKind.Folder : ItemKind.File);
            if (string.IsNullOrEmpty(path)) return;
            TargetBox.Text = path;
            TargetBox.Focus(FocusState.Programmatic);
        }
        catch (Exception ex) { ShowError("The picker could not open: " + ex.Message); }
    }
    private async void BrowseIcon_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string? path = await App.ViewModels.Ui.PickPathAsync(ItemKind.File);
            if (string.IsNullOrEmpty(path)) return;
            IconBox.Text = path;
            IconBox.Focus(FocusState.Programmatic);
        }
        catch (Exception ex) { ShowError("The picker could not open: " + ex.Message); }
    }
}
