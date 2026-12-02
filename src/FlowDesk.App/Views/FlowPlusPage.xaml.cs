using Microsoft.UI.Xaml.Controls;

namespace FlowDesk.App.Views;

public sealed partial class FlowPlusPage : Page
{
    public FlowPlusPage()
    {
        InitializeComponent();
        DataContext = App.ViewModels.FlowPlus;
    }
}
