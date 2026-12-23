using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using FlowDesk.App.Services;
using FlowDesk.Core;
using FlowDesk.Core.Model;
using FlowDesk.Core.Placement;
using FlowDesk.Core.Windows;

namespace FlowDesk.App.ViewModels;

public sealed record PlacementMonitorChoice(MonitorInfo Monitor, int Index, string Label);
public sealed record PlacementZoneChoice(PlacementZone Zone, string Label);

/// <summary>The collapsed "App placement rules" panel in Settings > More settings: rows, add form and Apply now.</summary>
public partial class PlacementRulesViewModel : ObservableObject
{
    private readonly AppViewModels owner;
    private WorkspaceItem? pickedApp;
    private string? pickedAppKey;
    [ObservableProperty] public partial PlacementMonitorChoice? SelectedMonitor { get; set; }
    [ObservableProperty] public partial PlacementZoneChoice? SelectedZone { get; set; }
    [ObservableProperty] public partial string PickedAppName { get; set; } = "Choose an app";
    public ObservableCollection<PlacementRuleRow> Rows { get; } = [];
    public ObservableCollection<PlacementMonitorChoice> Monitors { get; } = [];
    public IReadOnlyList<PlacementZoneChoice> Zones { get; } =
        PlacementZones.All.Select(zone => new PlacementZoneChoice(zone, PlacementZones.Label(zone))).ToArray();
    public bool IsEmpty => Rows.Count == 0;
    public string CountText => FlowDesk.Core.CountText.Format(Rows.Count, "rule");
    public bool HasPickedApp => pickedApp is not null;
    public bool CanAddRule => pickedApp is not null && SelectedMonitor is not null && SelectedZone is not null;

    public PlacementRulesViewModel(AppViewModels owner)
    {
        this.owner = owner;
        SelectedZone = Zones[0];
        Reload();
    }

    partial void OnSelectedMonitorChanged(PlacementMonitorChoice? value) => AddRuleCommand.NotifyCanExecuteChanged();
    partial void OnSelectedZoneChanged(PlacementZoneChoice? value) => AddRuleCommand.NotifyCanExecuteChanged();

    public void Reload()
    {
        RefreshMonitors();
        Rows.Clear();
        foreach (var rule in owner.Services.Settings.PlacementRules.ToArray())
            Rows.Add(new PlacementRuleRow(rule, this, owner));
        OnPropertyChanged(nameof(IsEmpty));
        OnPropertyChanged(nameof(CountText));
    }

    private void RefreshMonitors()
    {
        string? previousId = SelectedMonitor is null ? null : PlacementMonitor.Identity(SelectedMonitor.Monitor);
        int previousIndex = SelectedMonitor?.Index ?? -1;
        Monitors.Clear();
        int index = 0;
        foreach (var monitor in PlacementMonitor.Ordered(owner.Services.Windows.GetMonitors()))
        {
            string name = string.IsNullOrWhiteSpace(monitor.FriendlyName) ? "Display" : monitor.FriendlyName.Trim();
            Monitors.Add(new PlacementMonitorChoice(monitor, index, $"Monitor {index + 1} ({name})"));
            index++;
        }
        SelectedMonitor = Monitors.FirstOrDefault(m => previousId is not null && PlacementMonitor.Identity(m.Monitor) == previousId)
            ?? Monitors.FirstOrDefault(m => m.Index == previousIndex)
            ?? Monitors.FirstOrDefault();
        AddRuleCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand]
    private async Task ChooseAppAsync()
    {
        var items = await owner.Ui.PickAppsAsync();
        if (items.Count == 0 || items[0].App is not { } app) return;
        if (string.IsNullOrWhiteSpace(app.ExePath) && string.IsNullOrWhiteSpace(app.Aumid)) return;
        pickedApp = items[0];
        pickedAppKey = AppKeys.For(app.ExePath, app.Aumid);
        PickedAppName = items[0].Name;
        OnPropertyChanged(nameof(HasPickedApp));
        AddRuleCommand.NotifyCanExecuteChanged();
    }

    [RelayCommand(CanExecute = nameof(CanAddRule))]
    private void AddRule()
    {
        if (pickedApp is null || pickedAppKey is null || SelectedMonitor is null || SelectedZone is null) return;
        owner.Services.Settings.PlacementRules.Add(new PlacementRule
        {
            AppKey = pickedAppKey,
            ExePath = pickedApp.App?.ExePath ?? "",
            DisplayName = string.IsNullOrWhiteSpace(pickedApp.Name) ? "App" : pickedApp.Name.Trim(),
            MonitorId = SelectedMonitor.Monitor.StableId.Trim(),
            MonitorIndex = SelectedMonitor.Index,
            Zone = SelectedZone.Zone,
            Enabled = true,
        });
        owner.Services.Changed();
        pickedApp = null; pickedAppKey = null; PickedAppName = "Choose an app";
        OnPropertyChanged(nameof(HasPickedApp));
        AddRuleCommand.NotifyCanExecuteChanged();
        Reload();
        owner.ShowStatus("Placement rule added.");
    }

    internal void SetEnabled(PlacementRule rule, bool enabled)
    {
        rule.Enabled = enabled;
        owner.Services.Changed();
    }

    internal void Remove(PlacementRule rule)
    {
        owner.Services.Settings.PlacementRules.RemoveAll(r => ReferenceEquals(r, rule));
        owner.Services.Changed();
        Reload();
        owner.ShowStatus("Placement rule removed.");
    }

    internal async Task ApplyNowAsync(PlacementRule rule)
    {
        try
        {
            int placed = await owner.Services.Placement.ApplyNowAsync(rule);
            owner.ShowStatus(placed == 0 ? "No open window matched this rule."
                : $"{FlowDesk.Core.CountText.Format(placed, "window")} placed.");
        }
        catch (Exception)
        {
            owner.ShowStatus("The app could not be placed. The monitor may be disconnected.", StatusKind.Warning);
        }
    }
}

public partial class PlacementRuleRow : ObservableObject
{
    private readonly PlacementRule rule;
    private readonly PlacementRulesViewModel parent;
    private readonly bool initializing = true;
    public string Summary { get; }
    public string ToggleAutomationName { get; }
    public string ApplyAutomationName { get; }
    public string RemoveAutomationName { get; }
    [ObservableProperty] public partial bool Enabled { get; set; }

    public PlacementRuleRow(PlacementRule rule, PlacementRulesViewModel parent, AppViewModels owner)
    {
        this.rule = rule;
        this.parent = parent;
        string name = string.IsNullOrWhiteSpace(rule.DisplayName) ? "App" : rule.DisplayName;
        string monitor = PlacementMonitor.Label(rule, owner.Services.Windows.GetMonitors());
        Summary = $"{name} \u00B7 {monitor} \u00B7 {PlacementZones.Label(rule.Zone)}";
        ToggleAutomationName = $"Placement rule for {name} on or off";
        ApplyAutomationName = $"Apply placement for {name} now";
        RemoveAutomationName = $"Remove placement rule for {name}";
        Enabled = rule.Enabled;
        initializing = false;
    }

    partial void OnEnabledChanged(bool value)
    {
        if (!initializing) parent.SetEnabled(rule, value);
    }

    [RelayCommand] private Task ApplyNowAsync() => parent.ApplyNowAsync(rule);
    [RelayCommand] private void Remove() => parent.Remove(rule);
}
