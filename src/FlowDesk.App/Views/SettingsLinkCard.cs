using CommunityToolkit.WinUI.Controls;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Automation.Peers;
using Microsoft.UI.Xaml.Automation.Provider;

namespace FlowDesk.App.Views;

/// <summary>
/// A settings row that opens another section. The toolkit card throws InvalidCastException when Narrator or
/// another assistive tool activates it (live check 2026-12-22), so this one brings its own automation peer.
/// </summary>
public sealed partial class SettingsLinkCard : SettingsCard
{
    /// <summary>Mouse, touch, keyboard and assistive tools all arrive here.</summary>
    public event RoutedEventHandler? Selected;

    public SettingsLinkCard()
    {
        IsClickEnabled = true;
        Click += (_, e) => Selected?.Invoke(this, e);
    }
    private void Select() => Selected?.Invoke(this, new RoutedEventArgs());
    protected override AutomationPeer OnCreateAutomationPeer() => new Peer(this);

    private sealed partial class Peer(SettingsLinkCard card) : FrameworkElementAutomationPeer(card), IInvokeProvider
    {
        protected override AutomationControlType GetAutomationControlTypeCore() => AutomationControlType.Button;
        protected override string GetClassNameCore() => nameof(SettingsLinkCard);
        protected override string GetNameCore() =>
            AutomationProperties.GetName(card) is { Length: > 0 } name ? name : card.Header as string ?? "";
        protected override string GetFullDescriptionCore() => card.Description as string ?? "";
        protected override object GetPatternCore(PatternInterface pattern) =>
            pattern == PatternInterface.Invoke ? this : base.GetPatternCore(pattern);
        public void Invoke()
        {
            if (!IsEnabled()) throw new ElementNotEnabledException();
            // Assistive tools must not wait for the section to open.
            card.DispatcherQueue.TryEnqueue(card.Select);
        }
    }
}
