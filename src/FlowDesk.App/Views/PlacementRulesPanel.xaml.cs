using Microsoft.UI.Xaml.Controls;

namespace FlowDesk.App.Views;

/// <summary>App placement rules, shown under Settings > More settings.</summary>
public sealed partial class PlacementRulesPanel : UserControl
{
    public PlacementRulesPanel()
    {
        InitializeComponent();
        // The rules live with the workspaces they must not fight with, not with the app settings.
        DataContext = App.ViewModels.Workspaces;
    }
    internal Expander Rules => PlacementExpander;
}
