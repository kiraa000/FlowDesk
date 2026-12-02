using FlowDesk.App.ViewModels;
using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FlowDesk.App.Views;

public sealed partial class ContentSettingsPanel : UserControl
{
    private bool dialogOpen;
    private SettingsViewModel ViewModel => App.ViewModels.Settings;

    public ContentSettingsPanel()
    {
        InitializeComponent();
        // Self-contained initialization: the main Settings view model does not know about this panel.
        DataContext = ViewModel;
        ViewModel.LoadContentSettings();
    }

    private async void AddSnippet_Click(object sender, RoutedEventArgs e)
    {
        if (dialogOpen) return;
        dialogOpen = true;
        try { await EditSnippetAsync(null, sender as FrameworkElement); }
        catch (Exception) { App.ViewModels.ShowStatus("The snippet could not be added. Try again.", StatusKind.Warning); }
        finally { dialogOpen = false; }
    }

    private async void EditSnippet_Click(object sender, RoutedEventArgs e)
    {
        if (dialogOpen || sender is not Button { Tag: SnippetDefinition snippet }) return;
        dialogOpen = true;
        try { await EditSnippetAsync(snippet, sender as FrameworkElement); }
        catch (Exception) { App.ViewModels.ShowStatus("The snippet could not be edited. Try again.", StatusKind.Warning); }
        finally { dialogOpen = false; }
    }

    private async Task EditSnippetAsync(SnippetDefinition? existing, FrameworkElement? returnFocus)
    {
        await ShowSnippetEditorAsync(XamlRoot, existing);
        returnFocus?.Focus(FocusState.Programmatic);
    }

    internal static async Task ShowSnippetEditorAsync(XamlRoot root, SnippetDefinition? existing = null, string? initialName = null, string? initialText = null)
    {
        var model = App.ViewModels.Settings;
        var name = new TextBox { Header = "Name", PlaceholderText = "Signature", Text = existing?.Name ?? initialName ?? "" };
        AutomationProperties.SetName(name, "Snippet name");
        var keyword = new TextBox { Header = "Keyword", PlaceholderText = "e.g. sig", Text = existing?.Keyword ?? "" };
        AutomationProperties.SetName(keyword, "Snippet keyword");
        var text = new TextBox
        {
            Header = "Text", PlaceholderText = "Best regards,\nFlowDesk", Text = existing?.Text ?? initialText ?? "",
            AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, MinHeight = 120, MaxHeight = 280
        };
        AutomationProperties.SetName(text, "Snippet text");
        var help = Ui.Text("Use {date}, {time} and {clipboard} in the text. Each is filled in once when you paste.",
            "CaptionTextBlockStyle", secondary: true);
        var error = Ui.Text("", "CaptionTextBlockStyle");
        error.Foreground = (Brush)Application.Current.Resources["SystemFillColorCautionBrush"];
        AutomationProperties.SetLiveSetting(error, AutomationLiveSetting.Polite);
        var content = new StackPanel { Spacing = 12, MinWidth = 320, MaxWidth = 520 };
        content.Children.Add(name);
        content.Children.Add(keyword);
        content.Children.Add(text);
        content.Children.Add(help);
        content.Children.Add(error);
        var dialog = new ContentDialog
        {
            XamlRoot = root, Title = existing is null ? "Add snippet" : "Edit snippet", Content = content,
            PrimaryButtonText = "Save", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary
        };
        dialog.PrimaryButtonClick += (_, args) =>
        {
            var snippet = new SnippetDefinition(existing?.Id ?? Guid.NewGuid().ToString("N"),
                name.Text.Trim(), keyword.Text.Trim(), text.Text);
            if (model.SaveSnippet(snippet)) return;
            error.Text = model.SnippetsError;
            args.Cancel = true;
            if (string.IsNullOrWhiteSpace(name.Text)) name.Focus(FocusState.Programmatic);
            else if (string.IsNullOrWhiteSpace(keyword.Text)) keyword.Focus(FocusState.Programmatic);
            else text.Focus(FocusState.Programmatic);
        };
        dialog.Opened += (_, _) => name.Focus(FocusState.Programmatic);
        await dialog.ShowAsync();
    }

    private async void RemoveSnippet_Click(object sender, RoutedEventArgs e)
    {
        if (dialogOpen || sender is not Button { Tag: SnippetDefinition snippet }) return;
        dialogOpen = true;
        try
        {
            var dialog = new ContentDialog
            {
                XamlRoot = XamlRoot, Title = "Remove snippet?",
                Content = $"\"{snippet.Name}\" will no longer appear in the palette.",
                PrimaryButtonText = "Remove", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close
            };
            if (await dialog.ShowAsync() == ContentDialogResult.Primary) ViewModel.DeleteSnippet(snippet.Id);
        }
        catch (Exception) { App.ViewModels.ShowStatus("The snippet could not be removed. Try again.", StatusKind.Warning); }
        finally { dialogOpen = false; }
    }
}
