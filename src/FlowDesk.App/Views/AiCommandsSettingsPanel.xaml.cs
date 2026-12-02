using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;

namespace FlowDesk.App.Views;

public sealed partial class AiCommandsSettingsPanel : UserControl
{
    private bool editing;
    private ViewModels.SettingsViewModel Model => App.ViewModels.Settings;
    public AiCommandsSettingsPanel()
    {
        InitializeComponent(); DataContext = Model;
        Loaded += (_, _) => Model.LoadAiCommands();
    }
    private async void Add_Click(object sender, RoutedEventArgs e) => await EditAsync(null);
    private async void Edit_Click(object sender, RoutedEventArgs e)
    { if (sender is MenuFlyoutItem { Tag: AiCommandDefinition command }) await EditAsync(command); }
    private void Up_Click(object sender, RoutedEventArgs e)
    { if (sender is MenuFlyoutItem { Tag: AiCommandDefinition command }) Model.MoveAiCommand(command.Id, -1); }
    private void Down_Click(object sender, RoutedEventArgs e)
    { if (sender is MenuFlyoutItem { Tag: AiCommandDefinition command }) Model.MoveAiCommand(command.Id, 1); }
    private async void Delete_Click(object sender, RoutedEventArgs e)
    {
        if (editing || sender is not MenuFlyoutItem { Tag: AiCommandDefinition command }) return;
        editing = true;
        try
        {
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Delete AI command?", Content = command.Name,
                PrimaryButtonText = "Delete", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) Model.DeleteAiCommand(command.Id);
        }
        catch (Exception) { App.ViewModels.ShowStatus("The command could not be deleted. Try again."); }
        finally { editing = false; }
    }
    private async Task EditAsync(AiCommandDefinition? existing)
    {
        if (editing) return;
        editing = true;
        try
        {
            var name = new TextBox { Header = "Name", MaxLength = AiCommandRules.MaxName, Text = existing?.Name ?? "" };
            var prompt = new TextBox { Header = "Prompt", MaxLength = AiCommandRules.MaxPrompt, Text = existing?.Prompt ?? "",
                AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, MaxHeight = 240 };
            var keyword = new TextBox { Header = "Keyword (optional)", MaxLength = AiCommandRules.MaxKeyword, Text = existing?.Keyword ?? "" };
            var input = new ComboBox { Header = "Input", ItemsSource = new[] { "Selected text", "Clipboard", "Typed text only" }, SelectedIndex = (int)(existing?.Input ?? AiCommandInput.SelectedText) };
            var result = new ComboBox { Header = "Result", ItemsSource = new[] { "Show answer", "Replace selection", "Copy" }, SelectedIndex = (int)(existing?.Result ?? AiCommandResult.ShowAnswer) };
            var help = Ui.Text("Use {selection}, {clipboard} or {query}. Input must match the placeholder. {query} is text after the name or keyword.", "CaptionTextBlockStyle", secondary: true);
            var error = Ui.Text("", "CaptionTextBlockStyle");
            AutomationProperties.SetLiveSetting(error, Microsoft.UI.Xaml.Automation.Peers.AutomationLiveSetting.Polite);
            var form = new StackPanel { Spacing = 12, MinWidth = 320, MaxWidth = 520 };
            foreach (var field in new FrameworkElement[] { name, prompt, input, result, keyword, help, error }) form.Children.Add(field);
            foreach (var field in new FrameworkElement[] { name, prompt, input, result, keyword }) AutomationProperties.SetName(field, "AI command " + (field is TextBox box ? box.Header : ((ComboBox)field).Header));
            var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = existing is null ? "Add AI command" : "Edit AI command",
                Content = new ScrollViewer { Content = form, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, MaxHeight = 560 },
                PrimaryButtonText = "Save", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary };
            dialog.PrimaryButtonClick += (_, args) =>
            {
                string? message = Model.SaveAiCommand(new(existing?.Id ?? Guid.NewGuid().ToString("N"), name.Text.Trim(), prompt.Text,
                    (AiCommandInput)input.SelectedIndex, (AiCommandResult)result.SelectedIndex, keyword.Text.Trim()));
                if (message is null) return;
                error.Text = message; args.Cancel = true;
            };
            dialog.Opened += (_, _) => name.Focus(FocusState.Programmatic);
            await dialog.ShowAsync();
        }
        catch (Exception) { App.ViewModels.ShowStatus("The command could not be edited. Try again."); }
        finally { editing = false; }
    }
}
