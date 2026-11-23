using FlowDesk.App.Services;
using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FlowDesk.App.Views;

public sealed partial class AiSettingsPanel : UserControl
{
    private readonly IAiCredentialStore credentials = new AiCredentialStore();
    private AiOptions draft = new();
    private bool loading = true, busy;
    private CancellationTokenSource? test;
    public AiSettingsPanel()
    {
        InitializeComponent();
        draft = App.ViewModels.Services.Settings.Ai ?? new();
        loading = true;
        SelectProvider(draft.Provider); ShowDraft();
        FallbackSwitch.IsOn = draft.ShowFallback;
        loading = false;
        ProviderBox.SelectionChanged += Provider_SelectionChanged;
        RefreshKeyStatus();
        Unloaded += (_, _) => test?.Cancel();
    }
    // Tags map explicitly to providers; saved enum order and ComboBox order stay independent.
    private static AiProviderKind? ProviderFor(object? item) => ((item as ComboBoxItem)?.Tag as string) switch
    {
        nameof(AiProviderKind.Anthropic) => AiProviderKind.Anthropic,
        nameof(AiProviderKind.OpenAICompatible) => AiProviderKind.OpenAICompatible,
        nameof(AiProviderKind.OpenRouter) => AiProviderKind.OpenRouter,
        nameof(AiProviderKind.DeepSeek) => AiProviderKind.DeepSeek,
        _ => null
    };
    private void SelectProvider(AiProviderKind provider)
    {
        foreach (object item in ProviderBox.Items)
            if (ProviderFor(item) == provider) { ProviderBox.SelectedItem = item; return; }
        ProviderBox.SelectedItem = ProviderBox.Items[0];
    }
    private void ShowDraft()
    {
        ModelBox.Text = draft.Model;
        EndpointBox.Text = draft.Provider == AiProviderKind.OpenAICompatible ? draft.BaseUrl : AiRules.BaseUrl(draft);
        EndpointBox.IsReadOnly = draft.Provider != AiProviderKind.OpenAICompatible;
    }
    private void Provider_SelectionChanged(object sender, SelectionChangedEventArgs e)
    {
        if (loading || ProviderFor(ProviderBox.SelectedItem) is not { } provider || provider == draft.Provider) return;
        // Keep the visible edits for the provider being left, then show the new provider's remembered model.
        draft = draft with { Model = ModelBox.Text.Trim() };
        if (draft.Provider == AiProviderKind.OpenAICompatible) draft = draft with { BaseUrl = EndpointBox.Text.Trim() };
        draft = draft with { Provider = provider };
        ShowDraft(); KeyBox.Password = ""; ErrorText.Text = "";
        RefreshKeyStatus();
    }
    private AiOptions Options => draft with
    {
        Model = ModelBox.Text.Trim(),
        BaseUrl = draft.Provider == AiProviderKind.OpenAICompatible ? EndpointBox.Text.Trim() : draft.BaseUrl,
        ShowFallback = FallbackSwitch.IsOn
    };
    private bool SaveOptions()
    {
        var options = Options;
        if (AiRules.Validate(options) is { } error) { ErrorText.Text = error; return false; }
        draft = options; App.ViewModels.Services.Settings.Ai = options; App.ViewModels.Services.Changed(); App.ViewModels.Settings.NotifyAiSettingsChanged(); ErrorText.Text = ""; return true;
    }
    private void Apply_Click(object sender, RoutedEventArgs e) { if (!busy && SaveOptions()) RefreshKeyStatus(); }
    private void Save_Click(object sender, RoutedEventArgs e)
    {
        if (busy || AiRules.Validate(Options) is { }) { ErrorText.Text = AiRules.Validate(Options) ?? "Wait for the test to finish."; return; }
        try { credentials.Save(Options.Provider, KeyBox.Password.Trim()); KeyBox.Password = ""; SaveOptions(); RefreshKeyStatus(); }
        catch (Exception) { KeyBox.Password = ""; ErrorText.Text = "The key could not be saved. Check it and try again."; }
    }
    private void Remove_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        try { credentials.Remove(Options.Provider); KeyBox.Password = ""; SaveOptions(); App.ViewModels.Settings.NotifyAiSettingsChanged(); RefreshKeyStatus(); }
        catch (Exception) { ErrorText.Text = "The saved key could not be removed. Try again."; }
    }
    private void RefreshKeyStatus()
    {
        try
        {
            string? key = credentials.Read(Options.Provider);
            KeyStatus.Text = string.IsNullOrEmpty(key) ? AiRules.AllowsEmptyKey(Options) ? "Local endpoint · A key is optional" : "No key saved · AI answers are off" : "Key saved · …" + key[^Math.Min(4, key.Length)..];
        }
        catch (Exception) { KeyStatus.Text = "The saved key could not be read."; }
    }
    private async void Test_Click(object sender, RoutedEventArgs e)
    {
        if (busy || !SaveOptions()) return;
        busy = true; SaveButton.IsEnabled = RemoveButton.IsEnabled = ApplyButton.IsEnabled = TestButton.IsEnabled = false;
        ProviderBox.IsEnabled = ModelBox.IsEnabled = EndpointBox.IsEnabled = false;
        ErrorText.Text = "Testing only when you press Enter to confirm…";
        test = new();
        try
        {
            // A separate confirmation preserves the privacy promise: even Settings Test needs Enter.
            var confirm = new ContentDialog { XamlRoot = XamlRoot, Title = "Test AI provider", Content = "Press Enter on Send test to send a short test question to your selected provider.",
                PrimaryButtonText = "Send test", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Primary };
            bool enter = false;
            confirm.PreviewKeyDown += (_, args) => { if (args.Key == Windows.System.VirtualKey.Enter && !args.KeyStatus.WasKeyDown) enter = true; };
            confirm.PrimaryButtonClick += (_, args) => { if (!enter) args.Cancel = true; enter = false; };
            if (await confirm.ShowAsync() != ContentDialogResult.Primary) return;
            ErrorText.Text = "Testing…";
            await foreach (var _ in new PaletteAiProvider(Options, credentials).StreamAsync("Reply with OK.", test.Token)) { }
            ErrorText.Text = "Connection succeeded.";
        }
        catch (OperationCanceledException) { ErrorText.Text = "Test cancelled or timed out."; }
        catch (AiAnswerException ex) { ErrorText.Text = ex.Message; }
        catch (Exception) { ErrorText.Text = "The provider could not be reached. Check AI settings."; }
        finally
        {
            test.Dispose(); test = null; busy = false;
            SaveButton.IsEnabled = RemoveButton.IsEnabled = ApplyButton.IsEnabled = TestButton.IsEnabled = ProviderBox.IsEnabled = ModelBox.IsEnabled = EndpointBox.IsEnabled = true;
            EndpointBox.IsReadOnly = draft.Provider != AiProviderKind.OpenAICompatible; RefreshKeyStatus();
        }
    }
}
