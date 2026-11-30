using FlowDesk.App.ViewModels;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FlowDesk.App.Views;

public sealed partial class WorkspacesPage : Page
{
    public WorkspacesPage()
    {
        InitializeComponent();
        DataContext = App.ViewModels.Workspaces;
        CalmOffer.DataContext = App.ViewModels;
    }

    /// <summary>Focus the Open button of the workspace the user just opened, not the navigation hamburger.</summary>
    internal void FocusWorkspace(string workspaceId)
    {
        if (IsLoaded) FocusWhenReady(workspaceId);
        else Loaded += WaitForLoad;
        void WaitForLoad(object sender, RoutedEventArgs e)
        {
            Loaded -= WaitForLoad;
            FocusWhenReady(workspaceId);
        }
    }
    private void FocusWhenReady(string workspaceId)
    {
        int attempts = 0;
        void TryFocus()
        {
            if (FindOpenButton(this, workspaceId) is { IsEnabled: true, Visibility: Visibility.Visible } button &&
                button.Focus(FocusState.Keyboard)) return;
            if (++attempts < 5) DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, TryFocus);
        }
        DispatcherQueue.TryEnqueue(DispatcherQueuePriority.Low, TryFocus);
    }
    private static Button? FindOpenButton(DependencyObject node, string workspaceId)
    {
        if (node is Button { Content: "Open" } button &&
            button.DataContext is WorkspaceViewModel workspace && workspace.Model.Id == workspaceId) return button;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
            if (FindOpenButton(VisualTreeHelper.GetChild(node, i), workspaceId) is { } found) return found;
        return null;
    }

    private void NewWorkspace_Click(SplitButton sender, SplitButtonClickEventArgs e)
    {
        if (DataContext is FlowDesk.App.ViewModels.WorkspacesViewModel vm &&
            vm.NewFromWindowsCommand.CanExecute(null))
            vm.NewFromWindowsCommand.Execute(null);
    }
}
