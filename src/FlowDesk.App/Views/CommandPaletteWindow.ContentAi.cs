using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;

namespace FlowDesk.App.Views;

/// <summary>A palette-sized preview. <see cref="Enter"/> is the only way forward and only a fresh
/// explicit Enter invokes it; Esc closes without running anything.</summary>
internal sealed record PaletteContentPreview(string Title, string Status, string Body, string Hint, Func<Task>? Enter,
    string? Swatch = null, string? Language = null, Func<string, Task>? SubmitLanguage = null, bool KeepVisibleOnDeactivation = false);

internal sealed partial class CommandPaletteWindow
{
    private PaletteContentPreview? contentPreview;
    private TextBox? contentPreviewLanguageBox;
    private long contentPreviewVersion;
    private long contentPreviewFocusVersion;
    private string announcedPreviewTitle = "";
    private string announcedPreviewStatus = "";
    private bool contentPreviewRunning;
    public Action? ContentPreviewClosed { get; set; }
    public Func<string, Task<bool>>? HandleAiSafeRequest { get; set; }

    public long ShowContentPreview(PaletteContentPreview preview)
    {
        if (!IsOpen) return 0;
        long version = ++contentPreviewVersion;
        ClosePreview?.Invoke(); CancelConfirmation(); CloseActions();
        query?.Cancel(); generation++;
        contentPreviewRunning = false;
        contentPreview = preview;
        announcedPreviewTitle = "";
        announcedPreviewStatus = "";
        resultsCurrent = true;
        answer.Close();
        RenderAnswer();
        SchedulePreviewFocus(version);
        return version;
    }

    public void UpdateContentPreview(long version, PaletteContentPreview preview)
    {
        if (!IsOpen || version != contentPreviewVersion || contentPreview is null) return;
        bool focusLanguage = contentPreview.Language is null && preview.Language is not null;
        contentPreview = preview;
        RenderAnswer();
        if (focusLanguage) SchedulePreviewFocus(version);
    }

    public bool IsContentPreview(long version) => IsOpen && version == contentPreviewVersion && contentPreview is not null;

    /// <summary>Inline validation update that keeps the language box and its typed text intact.</summary>
    public void SetContentPreviewStatus(long version, string status)
    {
        if (!IsOpen || version != contentPreviewVersion || contentPreview is null) return;
        contentPreview = contentPreview with { Status = status };
        AnswerStatus.Text = status;
        SetAccessibleName(AnswerStatus, status);
        AnswerStatus.Visibility = status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AnnouncePreviewStatus(status);
    }

    public void CloseContentPreview()
    {
        if (contentPreview is null) return;
        ClearContentPreview(notifyClosed: true);
        if (IsOpen)
        {
            RenderAnswer();
            UpdateHint();
            ResizeForResults(Results.Items.Count);
            SearchBox.Focus(FocusState.Programmatic);
        }
    }

    private void ClearContentPreview(bool notifyClosed)
    {
        if (contentPreview is null) return;
        contentPreview = null;
        CancelAiFindRequest();
        contentPreviewLanguageBox = null;
        contentPreviewVersion++;
        contentPreviewFocusVersion++;
        announcedPreviewTitle = "";
        announcedPreviewStatus = "";
        if (notifyClosed) ContentPreviewClosed?.Invoke();
    }

    /// <summary>Focus the preview once after it first appears; a newer preview or a lost foreground wins.</summary>
    private void SchedulePreviewFocus(long version)
    {
        long focusVersion = ++contentPreviewFocusVersion;
        DispatcherQueue.TryEnqueue(() =>
        {
            if (!IsOpen || version != contentPreviewVersion || focusVersion != contentPreviewFocusVersion ||
                contentPreview is null || GetForegroundWindow() != hwnd) return;
            (contentPreviewLanguageBox is { } languageBox ? (FrameworkElement)languageBox : AnswerBody)
                .Focus(FocusState.Programmatic);
        });
    }

    private void AnnouncePreviewTitle(string title)
    {
        if (announcedPreviewTitle == title) return;
        announcedPreviewTitle = title;
        if (title.Length == 0 || !AnswerQuestion.IsLoaded) return;
        AutomationProperties.SetLiveSetting(AnswerQuestion, AutomationLiveSetting.Polite);
        FrameworkElementAutomationPeer.CreatePeerForElement(AnswerQuestion)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    private void AnnouncePreviewStatus(string status)
    {
        if (announcedPreviewStatus == status) return;
        announcedPreviewStatus = status;
        if (status.Length == 0 || !AnswerStatus.IsLoaded) return;
        FrameworkElementAutomationPeer.CreatePeerForElement(AnswerStatus)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
    }

    /// <summary>The typed language updates the heading/hint immediately; it is only validated on Enter.</summary>
    private void PreviewLanguageChanged(string value)
    {
        if (contentPreview is not { Language: not null } preview) return;
        string language = (value ?? "").Trim();
        string subject = preview.Title.Contains("selection", StringComparison.OrdinalIgnoreCase) && !preview.Title.Contains("Clipboard", StringComparison.Ordinal) ? "selection" : "clipboard";
        AnswerQuestion.Text = "Translate " + subject + " to " + (language.Length == 0 ? "…" : language);
        KeyboardHint.Text = preview.SubmitLanguage is null ? preview.Hint
            : language.Length == 0 ? "Enter · Choose a language   Esc · Cancel"
            : "Enter · Send to " + language + "   Esc · Cancel";
    }

    /// <summary>Called at the top of RenderAnswer; returns true when the preview owns the answer pane.</summary>
    private bool RenderContentPreview()
    {
        if (contentPreview is null) return false;
        if (!IsOpen)
        {
            contentPreview = null;
            contentPreviewLanguageBox = null;
            contentPreviewVersion++;
            contentPreviewFocusVersion++;
            announcedPreviewTitle = "";
            announcedPreviewStatus = "";
            ContentPreviewClosed?.Invoke();
            return false;
        }
        var preview = contentPreview;
        AnswerPane.Visibility = Visibility.Visible;
        AnswerThread.Visibility = Visibility.Collapsed;
        NewQuestionButton.Visibility = Visibility.Collapsed;
        AnswerBody.Visibility = Visibility.Visible;
        Results.Visibility = Visibility.Collapsed;
        SearchBox.IsReadOnly = true;
        AnswerQuestion.Text = preview.Title;
        AnswerStatus.Text = preview.Status;
        SetAccessibleName(AnswerStatus, preview.Status);
        AnswerStatus.Visibility = preview.Status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
        AnswerPane.RowSpacing = 0;
        AnswerQuestion.Margin = new Thickness(0, 0, 0, 8);
        AnswerStatus.Margin = new Thickness(0, 8, 0, 0);
        AnnouncePreviewTitle(preview.Title);
        AnnouncePreviewStatus(preview.Status);
        contentPreviewLanguageBox = null;
        AnswerBody.Blocks.Clear();
        if (preview.Language is { } language)
        {
            var languageBox = new TextBox
            {
                Text = language, Header = "Translate to", MaxLength = 80, MinWidth = 220
            };
            AutomationProperties.SetName(languageBox, "Language to translate to");
            AutomationProperties.SetHelpText(languageBox, "Type a language, then press Enter to send. Nothing has been sent yet.");
            languageBox.TextChanged += (_, _) => PreviewLanguageChanged(languageBox.Text);
            var languageLine = new Paragraph();
            languageLine.Inlines.Add(new InlineUIContainer { Child = languageBox });
            AnswerBody.Blocks.Add(languageLine);
            contentPreviewLanguageBox = languageBox;
        }
        if (preview.Swatch is { } swatch && ColorConverter.TryParse(swatch, out var colour, out _))
        {
            var line = new Paragraph();
            line.Inlines.Add(new Run
            {
                Text = "■  ",
                Foreground = new SolidColorBrush(Microsoft.UI.ColorHelper.FromArgb(colour.A, colour.R, colour.G, colour.B))
            });
            line.Inlines.Add(new Run { Text = swatch });
            AnswerBody.Blocks.Add(line);
        }
        var bodyText = new Paragraph();
        bool firstLine = true;
        foreach (string line in preview.Body.Split('\n'))
        {
            if (!firstLine) bodyText.Inlines.Add(new LineBreak());
            bodyText.Inlines.Add(new Run { Text = line });
            firstLine = false;
        }
        AnswerBody.Blocks.Add(bodyText);
        AnswerScroll.ChangeView(null, 0, null, true);
        KeyboardHint.Text = preview.Hint;
        StatusText.Text = "Preview";
        PrefixHint.Visibility = Visibility.Collapsed;
        ActionsButton.IsEnabled = false;
        HelpButton.Visibility = Visibility.Collapsed;
        ResizeForAnswer();
        return true;
    }

    private bool HandleContentPreviewKey(KeyRoutedEventArgs e, bool ctrl)
    {
        if (contentPreview is null || panel is not null) return false;
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown) CloseContentPreview();
            return true;
        }
        if (ctrl && e.Key == VirtualKey.K)
        {
            // There is no action list for a preview; never fall through to the old result rows.
            e.Handled = true;
            return true;
        }
        bool plainEnter = !ctrl && (GetKeyState(0x10) & 0x8000) == 0 && (GetKeyState(0x12) & 0x8000) == 0;
        if (e.Key == VirtualKey.Enter && plainEnter && FocusManager.GetFocusedElement(Root.XamlRoot) is not Button)
        {
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown) AfterKey(RunContentPreviewAsync);
            return true;
        }
        return true;
    }

    private async Task RunContentPreviewAsync()
    {
        var preview = contentPreview;
        long version = contentPreviewVersion;
        if (preview is null || contentPreviewRunning) return;
        Func<Task>? run = preview.SubmitLanguage is { } submitLanguage
            ? () => submitLanguage(contentPreviewLanguageBox?.Text ?? preview.Language ?? "")
            : preview.Enter;
        if (run is null) return;
        contentPreviewRunning = true;
        try
        {
            // The same executor gates every path; only a fresh plain Enter can reach it.
            var action = new PaletteAction("Run plan", run, "\uE768", "Enter",
                KeepsPaletteOpen: true, RequiresEnter: true);
            var item = new CommandItem("preview:run", "Run plan", "", CommandKind.Ai, "\uE768", run,
                NamedActions: [action]);
            var outcome = await executor.InvokeAsync(item, 0, PaletteInvocation.Enter, _ => { }, _ => { });
            if (outcome == PaletteExecution.Invalid && contentPreviewVersion == version)
                SetContentPreviewStatus(version, "Press Enter again to run this plan.");
        }
        catch (Exception)
        {
            // Static status only; provider and clipboard errors must not reach a log with their body.
            SetContentPreviewStatus(version, "That action could not run. Try again.");
        }
        finally { contentPreviewRunning = false; }
    }
}
