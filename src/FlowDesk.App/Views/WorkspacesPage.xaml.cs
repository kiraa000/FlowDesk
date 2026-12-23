using System.ComponentModel;
using System.Runtime.InteropServices;
using FlowDesk.App.Services;
using FlowDesk.App.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;

namespace FlowDesk.App.Views;

public sealed partial class WorkspacesPage : Page
{
    private string? pendingFocusId;
    private object? displacedFocus;
    private bool watchingBusy;
    private bool waitingForLoad;
    private bool displacedCaptureScheduled;
    private Window? activationWindow;
    private int focusVersion;

    public WorkspacesPage()
    {
        InitializeComponent();
        DataContext = App.ViewModels.Workspaces;
        CalmOffer.DataContext = App.ViewModels;
        App.ViewModels.WorkspaceOpenFailed += OnWorkspaceOpenFailed;
        Unloaded += Page_Unloaded;
    }

    /// <summary>Focus the Open button of the workspace the user just opened, not the navigation hamburger.</summary>
    internal void FocusWorkspace(string workspaceId)
    {
        StopWaiting(); // a new open replaces any older pending request
        pendingFocusId = workspaceId;
        if (IsLoaded) StartFocus();
        else if (!waitingForLoad)
        {
            waitingForLoad = true;
            Loaded += WaitForLoad;
        }
    }
    private void WaitForLoad(object sender, RoutedEventArgs e)
    {
        Loaded -= WaitForLoad;
        waitingForLoad = false;
        if (IsLoaded) StartFocus();
    }
    // PageFrame is disabled while AppViewModels.IsBusy. Wait for the busy flag to clear, then focus once.
    private void StartFocus()
    {
        if (pendingFocusId is null) return;
        if (App.ViewModels.IsBusy)
        {
            if (!watchingBusy)
            {
                watchingBusy = true;
                App.ViewModels.PropertyChanged += ViewModelsChanged;
            }
            ScheduleDisplacedCapture();
            return;
        }
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, TryFocus);
    }
    private void ViewModelsChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(AppViewModels.IsBusy)) return;
        if (App.ViewModels.IsBusy)
        {
            ScheduleDisplacedCapture();
            return;
        }
        App.ViewModels.PropertyChanged -= ViewModelsChanged;
        watchingBusy = false;
        displacedCaptureScheduled = false;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, TryFocus);
    }
    /// <summary>
    /// Disabling PageFrame makes WinUI move focus itself (to the NavigationView pane toggle). Remember
    /// that element once, right after the disable, so it is not mistaken for a user choice later.
    /// </summary>
    private void ScheduleDisplacedCapture()
    {
        if (displacedCaptureScheduled || displacedFocus is not null) return;
        displacedCaptureScheduled = true;
        int version = focusVersion;
        void Capture(int attempt)
        {
            DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, () =>
            {
                if (version != focusVersion || pendingFocusId is null) return;
                if (XamlRoot is not { } root) { displacedCaptureScheduled = false; return; }
                var focused = FocusManager.GetFocusedElement(root);
                // Focus still inside this page means WinUI has not displaced it yet: try the next idle tick.
                bool insidePage = focused is DependencyObject node && IsInside(node, this);
                if ((focused is null || insidePage) && attempt < 4) { Capture(attempt + 1); return; }
                displacedFocus = focused;
            });
        }
        Capture(0);
    }
    private void TryFocus()
    {
        if (pendingFocusId is not { } workspaceId) return;
        if (!IsLoaded || XamlRoot is null) { StopWaiting(); return; }
        if (App.ViewModels.IsBusy) { StartFocus(); return; }
        if (DialogGuard.IsOpen(XamlRoot)) { StopWaiting(); return; }
        if (!App.ViewModels.IsWorkspacesPageOpen) { StopWaiting(); return; }
        if (FindOpenButton(this, workspaceId) is not { IsEnabled: true, Visibility: Visibility.Visible } button)
        { StopWaiting(); return; }
        var focused = FocusManager.GetFocusedElement(XamlRoot);
        bool otherControl = focused is Control other && other.IsEnabled && other.Visibility == Visibility.Visible &&
            other.FocusState != FocusState.Unfocused && !IsInside(other, button);
        bool moved = FocusReturnPolicy.IsUserMoved(otherControl ? focused : null, displacedFocus);
        long handle = App.ViewModels.Services.Hotkeys.MainWindowHandle;
        bool foreground = handle != 0 && GetForegroundWindow() == (nint)handle;
        var decision = FocusReturnPolicy.Decide(IsLoaded, App.ViewModels.IsWorkspacesPageOpen,
            App.ViewModels.IsBusy, foreground, moved);
        if (decision == FocusReturnDecision.WaitForForeground)
        {
            WatchActivation();
            return;
        }
        if (decision != FocusReturnDecision.Focus) { StopWaiting(); return; }
        StopWaiting();
        if (focused is DependencyObject inside && IsInside(inside, button)) return;
        button.Focus(FocusState.Keyboard);
    }
    // Not in front when the open ended: finish once on the next activation of the main window.
    // Never activate or bring FlowDesk forward from here.
    private void WatchActivation()
    {
        if (activationWindow is not null) return;
        if ((Application.Current as App)?.MainWindowInstance is not { } window) return;
        activationWindow = window;
        activationWindow.Activated += MainWindowActivated;
    }
    private void MainWindowActivated(object sender, WindowActivatedEventArgs args)
    {
        if (args.WindowActivationState == WindowActivationState.Deactivated) return;
        if (pendingFocusId is null) return;
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, TryFocus);
    }
    private void UnwatchActivation()
    {
        if (activationWindow is null) return;
        activationWindow.Activated -= MainWindowActivated;
        activationWindow = null;
    }
    private void OnWorkspaceOpenFailed() => StopWaiting();
    private void StopWaiting()
    {
        pendingFocusId = null;
        displacedFocus = null;
        displacedCaptureScheduled = false;
        focusVersion++;
        if (watchingBusy)
        {
            watchingBusy = false;
            App.ViewModels.PropertyChanged -= ViewModelsChanged;
        }
        UnwatchActivation();
    }
    private void Page_Unloaded(object sender, RoutedEventArgs e)
    {
        if (waitingForLoad) { waitingForLoad = false; Loaded -= WaitForLoad; }
        App.ViewModels.WorkspaceOpenFailed -= OnWorkspaceOpenFailed;
        StopWaiting();
    }
    private static Button? FindOpenButton(DependencyObject node, string workspaceId)
    {
        // The label changes from "Open" to "Put back" once the workspace is active, so match the command.
        if (node is Button button && button.DataContext is WorkspaceViewModel workspace &&
            workspace.Model.Id == workspaceId && ReferenceEquals(button.Command, workspace.OpenCommand)) return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindOpenButton(VisualTreeHelper.GetChild(node, i), workspaceId) is { } found) return found;
        return null;
    }
    private static bool IsInside(DependencyObject node, DependencyObject ancestor)
    {
        for (DependencyObject? current = node; current is not null; current = VisualTreeHelper.GetParent(current))
            if (ReferenceEquals(current, ancestor)) return true;
        return false;
    }
    [DllImport("user32.dll")] private static extern nint GetForegroundWindow();

    // SplitButton keeps its disabled look when the page was created while FlowDesk was busy and is enabled
    // afterwards (a workspace opened from the tray with another page showing), so apply the state again.
    private void NewWorkspace_IsEnabledChanged(object sender, DependencyPropertyChangedEventArgs e)
    {
        if (NewWorkspace.IsEnabled)
        {
            NewWorkspace.ClearValue(Control.BackgroundProperty);
            VisualStateManager.GoToState(NewWorkspace, "Normal", false);
        }
        // The template paints the see-through disabled colour over Background, so a disabled button still looked like an accent button.
        else NewWorkspace.Background = new SolidColorBrush(Microsoft.UI.Colors.Transparent);
    }

    private void NewWorkspace_Click(SplitButton sender, SplitButtonClickEventArgs e)
    {
        if (DataContext is FlowDesk.App.ViewModels.WorkspacesViewModel vm &&
            vm.NewEmptyCommand.CanExecute(null))
            vm.NewEmptyCommand.Execute(null);
    }

    /// <summary>Clicking a workspace card opens its layout editor; buttons and their menus keep their own action.</summary>
    private void WorkspaceCard_Tapped(object sender, TappedRoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: WorkspaceViewModel workspace }) return;
        if (IsInsideButton(e.OriginalSource as DependencyObject)) return;
        if (workspace.EditCommand.CanExecute(null)) workspace.EditCommand.Execute(null);
    }

    private static bool IsInsideButton(DependencyObject? node)
    {
        for (; node is not null; node = VisualTreeHelper.GetParent(node))
            if (node is Button) return true;
        return false;
    }
}
