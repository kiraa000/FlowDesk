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
        SharePcSwitch.IsOn = draft.SharePcInfo;
        SearchWebSwitch.IsOn = draft.SearchWeb;
        SaveConversationsSwitch.IsOn = draft.SaveConversations;
        UpdateSearchWebVisibility();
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
        nameof(AiProviderKind.OpenCodeGo) => AiProviderKind.OpenCodeGo,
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
        ShowDraft(); UpdateSearchWebVisibility(); KeyBox.Password = ""; ErrorText.Text = "";
        RefreshKeyStatus();
    }
    // The card exists only for providers with a hosted web search (the caption names the limits).
    private void UpdateSearchWebVisibility() =>
        SearchWebGroup.Visibility = AiRules.OffersWebSearch(ProviderFor(ProviderBox.SelectedItem) ?? draft.Provider)
            ? Visibility.Visible : Visibility.Collapsed;
    private AiOptions Options => draft with
    {
        Model = ModelBox.Text.Trim(),
        BaseUrl = draft.Provider == AiProviderKind.OpenAICompatible ? EndpointBox.Text.Trim() : draft.BaseUrl,
        ShowFallback = FallbackSwitch.IsOn,
        SharePcInfo = SharePcSwitch.IsOn,
        SearchWeb = SearchWebSwitch.IsOn,
        SaveConversations = SaveConversationsSwitch.IsOn
    };
    private void Persist(AiOptions options)
    {
        draft = options; App.ViewModels.Services.Settings.Ai = options; App.ViewModels.Services.Changed(); App.ViewModels.Settings.NotifyAiSettingsChanged();
    }
    private void SharePc_Toggled(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        // Privacy takes effect immediately, without saving unrelated in-progress provider edits.
        var saved = App.ViewModels.Services.Settings.Ai ?? new();
        App.ViewModels.Services.Settings.Ai = saved with { SharePcInfo = SharePcSwitch.IsOn };
        draft = draft with { SharePcInfo = SharePcSwitch.IsOn };
        App.ViewModels.Services.Changed(); App.ViewModels.Settings.NotifyAiSettingsChanged();
    }
    private void SearchWeb_Toggled(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        // Takes effect immediately, without saving unrelated in-progress provider edits.
        var saved = App.ViewModels.Services.Settings.Ai ?? new();
        App.ViewModels.Services.Settings.Ai = saved with { SearchWeb = SearchWebSwitch.IsOn };
        draft = draft with { SearchWeb = SearchWebSwitch.IsOn };
        App.ViewModels.Services.Changed(); App.ViewModels.Settings.NotifyAiSettingsChanged();
    }
    private void SaveConversations_Toggled(object sender, RoutedEventArgs e)
    {
        if (loading) return;
        var saved = App.ViewModels.Services.Settings.Ai ?? new();
        App.ViewModels.Services.Settings.Ai = saved with { SaveConversations = SaveConversationsSwitch.IsOn };
        draft = draft with { SaveConversations = SaveConversationsSwitch.IsOn };
        App.ViewModels.Services.Changed(); App.ViewModels.Settings.NotifyAiSettingsChanged();
    }
    private async void ClearConversations_Click(object sender, RoutedEventArgs e)
    {
        var dialog = new ContentDialog { XamlRoot = XamlRoot, Title = "Clear all AI conversations?", Content = "This deletes saved chats on this PC. It cannot be undone.", PrimaryButtonText = "Clear all", CloseButtonText = "Cancel", DefaultButton = ContentDialogButton.Close };
        try
        {
            if (await dialog.ShowAsync() != ContentDialogResult.Primary) return;
            if (App.ViewModels.Settings.ClearAiConversations is not { } clear) { ErrorText.Text = "Conversation history is unavailable. Try again after restarting FlowDesk."; return; }
            await clear(); ErrorText.Text = "Saved conversations cleared.";
        }
        catch (Exception) { ErrorText.Text = "Conversation history could not be cleared. Try again."; }
    }
    private void OpenMachineNotes_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            string path = Path.Combine(App.ViewModels.Services.Store.Folder, "machine.md");
            if (!File.Exists(path)) { ErrorText.Text = "PC information could not be saved. Restart FlowDesk to try again."; return; }
            using var process = System.Diagnostics.Process.Start(new System.Diagnostics.ProcessStartInfo(path) { UseShellExecute = true });
        }
        catch (Exception) { ErrorText.Text = "The notes file could not be opened. Choose an app for Markdown files in Windows Settings."; }
    }
    private bool SaveOptions()
    {
        var options = Options;
        if (AiRules.Validate(options) is { } error) { ErrorText.Text = error; return false; }
        Persist(options); ErrorText.Text = ""; return true;
    }
    private bool SaveTypedKey(AiOptions options)
    {
        if (AiKeyRules.TypedKey(KeyBox.Password) is not { } typed) return true;
        try { credentials.Save(options.Provider, typed); KeyBox.Password = ""; return true; }
        catch (AiAnswerException ex) { KeyBox.Password = ""; ErrorText.Text = ex.Message; return false; }
        catch (Exception) { KeyBox.Password = ""; ErrorText.Text = "The key could not be saved. Check it and try again."; return false; }
    }
    private void Apply_Click(object sender, RoutedEventArgs e)
    {
        if (busy) return;
        var options = Options;
        if (AiRules.Validate(options) is { } error) { ErrorText.Text = error; return; }
        // Save AI settings stores a typed key too, so the separate key Save button is not needed.
        if (!SaveTypedKey(options)) return;
        Persist(options); ErrorText.Text = ""; RefreshKeyStatus();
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
        string? saved;
        try { saved = credentials.Read(Options.Provider); }
        catch (Exception) { ErrorText.Text = "The saved key could not be read. Save it again in AI settings."; return; }
        var choice = AiKeyRules.Choose(KeyBox.Password, saved, Options);
        if (!choice.IsUsable) { ErrorText.Text = choice.Message!; return; }
        busy = true; RemoveButton.IsEnabled = ApplyButton.IsEnabled = TestButton.IsEnabled = false;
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
            await foreach (var _ in new PaletteAiProvider(Options, credentials, apiKeyOverride: choice.Key).StreamAsync("Reply with OK.", test.Token)) { }
            ErrorText.Text = "Connection succeeded.";
        }
        catch (OperationCanceledException) { ErrorText.Text = "Test cancelled or timed out."; }
        catch (AiAnswerException ex) { ErrorText.Text = ex.Message; }
        catch (Exception) { ErrorText.Text = "The provider could not be reached. Check AI settings."; }
        finally
        {
            test.Dispose(); test = null; busy = false;
            RemoveButton.IsEnabled = ApplyButton.IsEnabled = TestButton.IsEnabled = ProviderBox.IsEnabled = ModelBox.IsEnabled = EndpointBox.IsEnabled = true;
            EndpointBox.IsReadOnly = draft.Provider != AiProviderKind.OpenAICompatible; RefreshKeyStatus();
        }
    }
}
