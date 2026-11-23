namespace FlowDesk.App.Views;

internal sealed partial class CommandPaletteWindow
{
    // Normal answers own an AiAnswerSession and suppress RefreshResults via answer.Visible.
    // Confirmation previews deliberately do not start that session. Apply the same query lease
    // boundary here so clipboard/index notifications cannot resize or overwrite a reviewed plan.
    public void SuppressQueryDuringContentPreview()
    {
        if (contentPreview is null) return;
        query?.Cancel();
        // Do not rebuild the body: a translation language TextBox may contain an unsent draft.
        KeyboardHint.Text = contentPreview.Hint;
        StatusText.Text = "Preview";
        ActionsButton.IsEnabled = false;
        HelpButton.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        PrefixHint.Visibility = Microsoft.UI.Xaml.Visibility.Collapsed;
        if (contentPreviewLanguageBox is { } language) PreviewLanguageChanged(language.Text);
    }
}
