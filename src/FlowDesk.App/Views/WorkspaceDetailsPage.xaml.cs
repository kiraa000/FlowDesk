using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;

namespace FlowDesk.App.Views;

public sealed partial class WorkspaceDetailsPage : Page
{
    public WorkspaceDetailsPage()
    {
        InitializeComponent();
        DataContext = App.ViewModels.Details;
        Loaded += Page_Loaded;
        Unloaded += (_, _) => App.ViewModels.Details.PropertyChanged -= DetailsChanged;
    }

    private async void Page_Loaded(object sender, RoutedEventArgs e)
    {
        App.ViewModels.Details.PropertyChanged -= DetailsChanged;
        App.ViewModels.Details.PropertyChanged += DetailsChanged;
        if (DataContext is FlowDesk.App.ViewModels.WorkspaceDetailsViewModel vm &&
            vm.Workspace?.ContextEditor is { } editor)
        {
            await Editor.InitializeAsync(vm);
            await editor.RefreshAsync();
        }
        if (App.ViewModels.TakeEditorFocus()) Editor.FocusFirstUseful();
    }

    private async void DetailsChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(FlowDesk.App.ViewModels.WorkspaceDetailsViewModel.Workspace))
        {
            await Editor.InitializeAsync(App.ViewModels.Details);
            if (App.ViewModels.TakeEditorFocus()) Editor.FocusFirstUseful();
        }
    }

    private void Breadcrumbs_ItemClicked(BreadcrumbBar sender, BreadcrumbBarItemClickedEventArgs args)
    {
        if (args.Index == 0 && DataContext is FlowDesk.App.ViewModels.WorkspaceDetailsViewModel vm &&
            vm.BackCommand.CanExecute(null))
            vm.BackCommand.Execute(null);
    }
}
