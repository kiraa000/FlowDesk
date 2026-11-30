using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;

namespace FlowDesk.App.Services;

/// <summary>WinUI allows one ContentDialog per XamlRoot; a second ShowAsync throws and takes the app down.</summary>
internal static class DialogGuard
{
    public static bool IsOpen(XamlRoot? root) =>
        root is not null && VisualTreeHelper.GetOpenPopupsForXamlRoot(root).Any(p => ContainsDialog(p.Child));

    private static bool ContainsDialog(DependencyObject? element)
    {
        if (element is null) return false;
        if (element is ContentDialog) return true;
        for (int i = 0; i < VisualTreeHelper.GetChildrenCount(element); i++)
            if (ContainsDialog(VisualTreeHelper.GetChild(element, i))) return true;
        return false;
    }
}
