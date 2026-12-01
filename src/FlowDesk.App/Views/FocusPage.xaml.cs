using FlowDesk.App.ViewModels;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Windows.System;

namespace FlowDesk.App.Views;

public sealed partial class FocusPage : Page
{
    public FocusPage()
    {
        InitializeComponent();
        DataContext = App.ViewModels.Focus;
        Loaded += (_, _) =>
        {
            App.ViewModels.Focus.RefreshIconsCommand.Execute(null);
            App.ViewModels.Focus.RefreshStats();
        };
    }

    // Rows are plain records, so the page-level view model owns removal.
    private void RemoveBlocked_Click(object sender, RoutedEventArgs e) => Remove(sender, blocked: true);
    private void RemoveAllowed_Click(object sender, RoutedEventArgs e) => Remove(sender, blocked: false);
    private void Remove(object sender, bool blocked)
    {
        if (sender is not FrameworkElement { DataContext: FocusRuleRow row } ||
            DataContext is not FocusViewModel vm) return;
        var command = blocked ? vm.RemoveBlockedCommand : vm.RemoveAllowedCommand;
        if (command.CanExecute(row)) command.Execute(row);
    }

    private void RemoveSite_Click(object sender, RoutedEventArgs e)
    {
        if (sender is not FrameworkElement { DataContext: string site } || DataContext is not FocusViewModel vm) return;
        if (vm.RemoveSiteCommand.CanExecute(site)) vm.RemoveSiteCommand.Execute(site);
    }

    private void SiteBox_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        if (e.Key != VirtualKey.Enter || DataContext is not FocusViewModel vm) return;
        if (sender is TextBox box) vm.SiteInput = box.Text;
        if (vm.AddSiteCommand.CanExecute(null))
        {
            vm.AddSiteCommand.Execute(null);
            e.Handled = true;
        }
    }
}
