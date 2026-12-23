using FlowDesk.Core.Palette;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Documents;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.System;
using Windows.Foundation;

namespace FlowDesk.App.Views;

internal sealed partial class CommandPaletteWindow
{
    private readonly AiAnswerSession answer = new();
    private readonly PaletteAnswerScrollPolicy answerScroll = new();
    private double? answerScrollRequestOffset;
    private long answerScrollRequestAt;
    private IAiAnswerProvider? threadProvider;
    private bool answerWasVisible;
    private long answerFocusVersion;
    private long answerLoadVersion;
    private readonly DispatcherTimer answerRenderTimer = new() { Interval = TimeSpan.FromMilliseconds(40) };
    public Func<string, Task>? CopyAnswerText { get; set; }
    public Func<string, Task>? AskAgain { get; set; }
    public Func<Task>? OpenAiChat { get; set; }
    private void QueueAnswerRender()
    {
        if (!answer.Streaming || !answer.Visible || !answerWasVisible) { answerRenderTimer.Stop(); RenderAnswer(); }
        else if (!answerRenderTimer.IsEnabled) answerRenderTimer.Start();
    }
    public async Task ShowAnswerAsync(IAiAnswerProvider provider, string question, string? displayQuestion = null)
    {
        if (!IsOpen) return;
        if (attachments.Count > 0 && provider is PaletteAiProvider configured && AiAttachments.Validate(attachments, configured.Options) is { } attachmentError)
        { SetStatus(attachmentError); return; }
        ReplaceSelectionAnswer = null;
        CopyCompletedAnswer = false;
        if (localContentPreview) answer.Close();
        localContentPreview = false;
        if (contentPreview is not null) ClearContentPreview(notifyClosed: true);
        // "do: …"/"actions …"/"safe actions …" in AI mode become a reviewed action plan, never a text answer.
        if (attachments.Count == 0 && HandleAiSafeRequest is { } handler && await handler(question)) return;
        threadProvider = provider;
        answerFocusVersion++;
        answerScroll.SubmissionStarted();
        ClosePreview?.Invoke(); CancelConfirmation(); CloseActions(); query?.Cancel(); generation++;
        var submitted = attachments.ToArray();
        ClearAttachments();
        _ = LoadAnswerAsync(provider is PaletteAiProvider live ? live.WithAttachments(submitted) : provider, question, AiAttachments.Note(submitted), displayQuestion);
        // the launcher execution gate must not wait for network I/O
    }
    private async Task LoadAnswerAsync(IAiAnswerProvider provider, string question, string attachmentNote = "", string? displayQuestion = null)
    {
        long expected = ++answerLoadVersion;
        try
        {
            // A provider web search gets the 120 s budget; every other answer keeps 60 s.
            TimeSpan? limit = provider is PaletteAiProvider { UsesWebSearch: true } ? TimeSpan.FromSeconds(120) : null;
            Task pending = answer.AskAsync(provider, question, limit, attachmentNote, displayQuestion ?? "");
            if (!localContentPreview) { SearchBox.Text = ""; SearchBox.Focus(FocusState.Programmatic); }
            await pending;
            if (expected == answerLoadVersion && answer.Visible && !answer.Streaming && answer.Status.Length == 0)
                await SaveFinishedConversationAsync(provider);
            if (expected == answerLoadVersion && CopyCompletedAnswer && IsOpen && answer.Visible && answer.Answer.Length > 0 && answer.Status.Length == 0)
            {
                CopyCompletedAnswer = false;
                await CopyAnswerAsync();
            }
        }
        catch (Exception) { if (IsOpen) SetStatus("The answer could not be displayed. Press Esc to return."); }
    }
    private bool HandleAnswerKey(KeyRoutedEventArgs e, bool ctrl)
    {
        if (snippetEditorOpen) return true; // The dialog owns Enter/Esc and its editable fields.
        if (contentPreview is not null) return HandleContentPreviewKey(e, ctrl);
        if (!answer.Visible || panel is not null || (ctrl && e.Key == VirtualKey.K)) return false;
        if (!localContentPreview && ctrl && e.Key == VirtualKey.N)
        { e.Handled = true; NewQuestion_Click(this, new RoutedEventArgs()); return true; }
        if (e.Key == VirtualKey.Escape)
        {
            e.Handled = true;
            if (answer.Streaming) answer.Cancel(); else ReturnFromAnswer();
        }
        else if (e.Key == VirtualKey.Enter && (localContentPreview
            ? FocusManager.GetFocusedElement(Root.XamlRoot) is not Button
            : ReferenceEquals(FocusManager.GetFocusedElement(Root.XamlRoot), SearchBox)))
        {
            e.Handled = true;
            if (!e.KeyStatus.WasKeyDown && !answer.Streaming && !ctrl && (GetKeyState(0x10) & 0x8000) == 0 && (GetKeyState(0x12) & 0x8000) == 0)
            {
                if (localContentPreview && answer.Answer.Length > 0) AfterKey(CopyAnswerAsync);
                else if (string.IsNullOrWhiteSpace(SearchBox.Text) && ReplaceSelectionAnswer is { } replace && answer.Answer.Length > 0 && answer.Status.Length == 0)
                {
                    string text = answer.Answer;
                    AfterKey(() => replace(text));
                }
                else if (threadProvider is { } provider && !string.IsNullOrWhiteSpace(SearchBox.Text))
                    _ = ShowAnswerAsync(provider, SearchBox.Text.Trim());
            }
        }
        // Do not navigate the hidden result list. Native text selection/copy still gets unhandled keys.
        return true;
    }
    private void ReturnFromAnswer()
    {
        answerFocusVersion++;
        localContentPreview = false;
        threadProvider = null;
        ResetConversationIdentity();
        answer.Close(); SearchBox.IsReadOnly = false;
        SearchBox.PlaceholderText = PalettePrefixes.All.FirstOrDefault(p => p.Mode == Mode)?.Placeholder ?? "Search workspaces, apps, actions…";
        SearchBox.Focus(FocusState.Programmatic); RefreshResults();
    }
    private void NewQuestion_Click(object sender, RoutedEventArgs e)
    {
        ClearAttachments();
        ReturnFromAnswer(); SetMode(PaletteMode.Ai);
    }
    private async Task CopyAnswerAsync()
    {
        if (answer.Answer.Length == 0) return;
        answerFocusVersion++;
        if (CopyAnswerText is not null) await CopyAnswerText(answer.Answer);
        if (IsOpen && answer.Visible && GetForegroundWindow() == hwnd) SearchBox.Focus(FocusState.Programmatic);
    }
    private void Answer_CharacterReceived(UIElement sender, CharacterReceivedRoutedEventArgs e)
    {
        if (!IsOpen || !answer.Visible || panel is not null) return;
        if (!localContentPreview) return; // native editable composer owns conversation typing
        bool ctrl = (GetKeyState(0x11) & 0x8000) != 0, alt = (GetKeyState(0x12) & 0x8000) != 0;
        bool altGr = ctrl && (GetKeyState(0xA5) & 0x8000) != 0;
        if (!PaletteAnswerInput.StartsSearch(e.Character, ctrl, alt, altGr)) return;
        answerFocusVersion++;
        e.Handled = true;
        string text = e.Character.ToString();
        answer.Close(); // cancels streaming and restores the editable search before assigning text
        bool same = SearchBox.Text == text;
        SearchBox.Text = text; SearchBox.SelectionStart = text.Length; SearchBox.SelectionLength = 0;
        SearchBox.Focus(FocusState.Programmatic);
        if (same) RefreshResults();
    }
    private PaletteResultRow AnswerActions()
    {
        if (localContentPreview)
        {
            // A local clipboard preview is not an AI answer: only copying the shown text is safe.
            var copyPreview = new PaletteAction("Copy preview", CopyAnswerAsync, "\uE8C8", "Enter", KeepsPaletteOpen: true);
            return new(new(new("ai:answer", "Clipboard preview", "", CommandKind.Ai, "\uE8A5", copyPreview.Run,
                NamedActions: [copyPreview], RecordUsage: false), 1, []));
        }
        var actions = new List<PaletteAction>
        {
            new("Copy answer", CopyAnswerAsync, "\uE8C8", KeepsPaletteOpen: true),
            new("Ask again", () => AskAgain?.Invoke(answer.Question) ?? Task.CompletedTask, "\uE72C", KeepsPaletteOpen: true, RequiresEnter: true),
            new("Open in browser chat", () => OpenAiChat?.Invoke() ?? Task.CompletedTask, "\uE774", KeepsPaletteOpen: true),
            new("Copy question", () => CopyAnswerText?.Invoke(answer.ShownQuestion) ?? Task.CompletedTask, "\uE8C8", KeepsPaletteOpen: true)
        };
        if (ReplaceSelectionAnswer is { } replace && !answer.Streaming && answer.Answer.Length > 0 && answer.Status.Length == 0)
            actions.Insert(0, new("Replace selection", () => replace(answer.Answer), "\uE77F", "Enter", KeepsPaletteOpen: true));
        actions.Add(new("Ask a follow-up", () => { SearchBox.Focus(FocusState.Programmatic); return Task.CompletedTask; }, "\uE8F2", KeepsPaletteOpen: true));
        actions.AddRange(ExtendedAnswerActions());
        return new(new(new("ai:answer", "AI answer", "", CommandKind.Ai, "\uE945", actions[0].Run, NamedActions: actions, RecordUsage: false), 1, []));
    }
    private void RenderAnswer()
    {
        RenderAttachments();
        RenderAnswerActionButtons();
        if (!answer.Visible) ClearAnswerThread();
        if (RenderContentPreview()) return;
        bool visible = answer.Visible;
        AnswerPane.Visibility = visible && panel is null ? Visibility.Visible : Visibility.Collapsed;
        Results.Visibility = visible && panel is null ? Visibility.Collapsed : Visibility.Visible;
        SearchBox.IsReadOnly = visible && localContentPreview;
        NewQuestionButton.Visibility = visible && !localContentPreview ? Visibility.Visible : Visibility.Collapsed;
        AnswerThread.Visibility = visible && !localContentPreview ? Visibility.Visible : Visibility.Collapsed;
        AnswerBody.Visibility = localContentPreview ? Visibility.Visible : Visibility.Collapsed;
        if (visible && !localContentPreview) SearchBox.PlaceholderText = "Ask a follow-up…";
        if (visible && panel is null)
        {
            // First question: follow only while the reader is near the end (today's behaviour).
            // A follow-up: pin its own top across streamed chunks (ApplyAnswerPin).
            int completedTurns = answer.Turns.Count;
            PaletteAnswerScrollPlan firstScroll = completedTurns == 0
                ? answerScroll.Step(0, 0, AnswerScroll.ScrollableHeight, AnswerScroll.VerticalOffset,
                    AnswerScroll.ScrollableHeight - AnswerScroll.VerticalOffset < 24)
                : PaletteAnswerScrollPlan.None;
            AnswerQuestion.Text = localContentPreview ? answer.Question : "Conversation";
            if (AnswerStatus.Text != answer.Status)
            {
                AnswerStatus.Text = answer.Status; SetAccessibleName(AnswerStatus, answer.Status);
                FrameworkElementAutomationPeer.CreatePeerForElement(AnswerStatus)?.RaiseAutomationEvent(AutomationEvents.LiveRegionChanged);
            }
            AnswerStatus.Visibility = answer.Status.Length == 0 ? Visibility.Collapsed : Visibility.Visible;
            AnswerPane.RowSpacing = 0;
            AnswerQuestion.Margin = new Thickness(0, 0, 128, 8);
            AnswerStatus.Margin = new Thickness(0, 8, 0, 0);
            AnswerBody.Blocks.Clear();
            if (!localContentPreview) RenderThread();
            foreach (var block in localContentPreview ? AiMarkdown.Parse(answer.Answer) : [])
            {
                var paragraph = new Paragraph();
                // WinUI Paragraph has no margin: one blank body line separates semantic blocks.
                if (AnswerBody.Blocks.Count > 0) paragraph.Inlines.Add(new LineBreak());
                foreach (var span in block.Spans)
                {
                    var run = new Run { Text = span.Text };
                    if (span.Code) run.FontFamily = new FontFamily("Cascadia Mono");
                    if (span.Bold) run.FontWeight = Microsoft.UI.Text.FontWeights.SemiBold;
                    if (span.Italic) run.FontStyle = Windows.UI.Text.FontStyle.Italic;
                    paragraph.Inlines.Add(run);
                }
                AnswerBody.Blocks.Add(paragraph);
            }
            ResizeForAnswer();
            if (completedTurns > 0) DispatcherQueue.TryEnqueue(() => ApplyAnswerPin(completedTurns));
            else if (firstScroll.Action == PaletteAnswerScrollAction.FollowEnd)
                DispatcherQueue.TryEnqueue(() => { if (answer.Visible && panel is null) ScrollAnswerTo(AnswerScroll.ScrollableHeight); });
        }
        if (visible != answerWasVisible && IsOpen)
        {
            if (!visible) ResizeForResults(Results.Items.Count);
            if (visible)
            {
                long scheduledFocus = answerFocusVersion;
                DispatcherQueue.TryEnqueue(() => { if (scheduledFocus == answerFocusVersion && IsOpen && answer.Visible && panel is null && GetForegroundWindow() == hwnd) { if (localContentPreview) AnswerBody.Focus(FocusState.Programmatic); else SearchBox.Focus(FocusState.Programmatic); } });
            }
        }
        answerWasVisible = visible; UpdateHint();
    }
    /// <summary>After layout, moves the view to the new turn's top. While the reply is too short to
    /// reach the top it stops at the end, then pins the top once there is room and never moves again.</summary>
    private void ApplyAnswerPin(int turnIndex)
    {
        if (!answer.Visible || panel is not null || localContentPreview) return;
        if (answerScroll.Pin is PaletteAnswerScrollPin.Reached or PaletteAnswerScrollPin.Cancelled) return;
        if (turnIndex < 0 || turnIndex >= AnswerThread.Children.Count) return;
        if (AnswerThread.Children[turnIndex] is not FrameworkElement turn || AnswerScroll.Content is not UIElement content) return;
        Root.UpdateLayout();
        double turnTop = turn.TransformToVisual(content).TransformPoint(new Windows.Foundation.Point(0, 0)).Y;
        PaletteAnswerScrollPlan plan = answerScroll.Step(turnIndex, turnTop,
            AnswerScroll.ScrollableHeight, AnswerScroll.VerticalOffset,
            AnswerScroll.ScrollableHeight - AnswerScroll.VerticalOffset < 24);
        if (plan.Action == PaletteAnswerScrollAction.Change) ScrollAnswerTo(plan.Offset);
    }
    /// <summary>A programmatic answer scroll: remembered so a ViewChanged it causes is not mistaken for a reader scroll.</summary>
    private void ScrollAnswerTo(double offset)
    {
        answerScrollRequestOffset = offset;
        answerScrollRequestAt = Environment.TickCount64;
        AnswerScroll.ChangeView(null, offset, null, true);
    }
    private void AnswerScroll_ViewChanged(object? sender, ScrollViewerViewChangedEventArgs e)
    {
        if (answerScrollRequestOffset is { } requested)
        {
            double landing = Math.Clamp(requested, 0, AnswerScroll.ScrollableHeight);
            if (Environment.TickCount64 - answerScrollRequestAt <= 250 && Math.Abs(AnswerScroll.VerticalOffset - landing) <= 2)
            {
                if (!e.IsIntermediate) answerScrollRequestOffset = null;
                return;
            }
            if (e.IsIntermediate) return;
            answerScrollRequestOffset = null;
        }
        if (!e.IsIntermediate) answerScroll.ReaderScrolled();
    }
    private void ResizeForAnswer()
    {
        if (!IsOpen) return;
        double width = Math.Max(1, (Root.ActualWidth > 0 ? Root.ActualWidth : 640) - 26 - AnswerPane.Padding.Left - AnswerPane.Padding.Right);
        var available = new Size(width, double.PositiveInfinity);
        AnswerQuestion.Measure(available); AnswerBody.Measure(available); AnswerThread.Measure(available); NewQuestionButton.Measure(available);
        AnswerActionButtons.Measure(available);
        if (AnswerStatus.Visibility == Visibility.Visible) AnswerStatus.Measure(available);
        static double ContentHeight(FrameworkElement element) => Math.Max(0, element.DesiredSize.Height - element.Margin.Top - element.Margin.Bottom);
        ResizeForHeight(PaletteAnswerLayout.Height(Math.Max(ContentHeight(AnswerQuestion), ContentHeight(NewQuestionButton)), ContentHeight(AnswerBody) + ContentHeight(AnswerThread),
            (AnswerStatus.Visibility == Visibility.Visible ? ContentHeight(AnswerStatus) : 0) +
            (AnswerActionButtons.Visibility == Visibility.Visible ? ContentHeight(AnswerActionButtons) + 8 : 0), SearchBox.ActualHeight, ActionsButton.ActualHeight));
    }
}
