using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;

namespace FlowDesk.App.ViewModels;

/// <summary>One row of the FlowPlus comparison: what Free has today and what FlowPlus would add.</summary>
public sealed record FlowPlusFeature(string Glyph, string Title, string Description, string Free, string Plus)
{
    public string AutomationName => Title + ". Free: " + Free + ". FlowPlus: " + Plus + ".";
}

/// <summary>
/// FlowPlus is a monetization DEMO: a planned paid tier shown as a preview. It has no accounts, no payments,
/// no servers and saves nothing; the member view only lives in memory while the app runs.
/// </summary>
public sealed partial class FlowPlusViewModel : ObservableObject
{
    public const decimal MonthlyPrice = 4.99m;
    public const decimal YearlyPrice = 39.99m;
    public const int AiMonthlyRequests = 1000;
    public const int DeviceLimit = 5;
    // Fixed sample values for the member preview, so every screenshot and test shows the same thing.
    internal const int PreviewAiRequestsUsed = 240;
    internal const int PreviewSyncedDevices = 2;
    private static readonly CultureInfo Invariant = CultureInfo.InvariantCulture;

    public IReadOnlyList<FlowPlusFeature> Features { get; } =
    [
        new("\uE753", "Cloud sync",
            "Workspaces, layouts, Focus rules and settings follow you to your other PCs.",
            "This PC only", "Up to " + DeviceLimit + " PCs"),
        new("\uE99A", "FlowDesk AI",
            "Ask the command palette without adding your own API key in Settings.",
            "Your own key", AiMonthlyRequests.ToString("N0", Invariant) + " requests a month"),
        new("\uE81C", "Workspace history",
            "Go back to an earlier version of a workspace, even after you saved over it.",
            "Last change", "30 days"),
        new("\uE716", "Team sharing",
            "Share a workspace with classmates or teammates by link; they get your changes.",
            "Export a file", "Shared link"),
        new("\uE777", "Early updates",
            "Get new FlowDesk features before the stable release.",
            "Stable", "Stable and early"),
    ];

    /// <summary>0 = monthly, 1 = yearly (bound to the billing RadioButtons).</summary>
    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsYearly), nameof(PriceText), nameof(PeriodText), nameof(BillingNote))]
    public partial int BillingIndex { get; set; }

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsFreeView), nameof(PlanName), nameof(PlanStatus))]
    public partial bool IsMemberPreview { get; set; }

    partial void OnBillingIndexChanged(int value)
    {
        // RadioButtons report -1 while it rebuilds its items; keep the last real choice.
        if (value is not (0 or 1)) BillingIndex = 0;
    }

    public bool IsYearly => BillingIndex == 1;
    public bool IsFreeView => !IsMemberPreview;
    public string PriceText => "$" + (IsYearly ? YearlyPrice : MonthlyPrice).ToString("0.00", Invariant);
    public string PeriodText => IsYearly ? "per year" : "per month";
    public static int YearlySavingsPercent => (int)Math.Round((1 - YearlyPrice / (MonthlyPrice * 12)) * 100, MidpointRounding.AwayFromZero);
    public string BillingNote => IsYearly
        ? "Planned price. Saves " + YearlySavingsPercent + "% compared with paying monthly."
        : "Planned price. Not for sale yet.";

    public string PlanName => IsMemberPreview ? "FlowPlus" : "Free";
    public string PlanStatus => IsMemberPreview
        ? "Preview of the FlowPlus view. Nothing was bought and nothing is saved."
        : "Everything FlowDesk does today stays free.";

    public string SyncStatusText => PreviewSyncedDevices + " of " + DeviceLimit + " PCs in sync";
    public string SyncDetailText => "Sample data. Nothing leaves this PC in the preview.";
    public double AiUsagePercent => PreviewAiRequestsUsed * 100.0 / AiMonthlyRequests;
    public string AiUsageText => PreviewAiRequestsUsed.ToString("N0", Invariant) + " of "
        + AiMonthlyRequests.ToString("N0", Invariant) + " requests used this month";
    public string HistoryStatusText => "30 days of workspace history";

    [RelayCommand] private void StartPreview() => IsMemberPreview = true;
    [RelayCommand] private void EndPreview() => IsMemberPreview = false;
}
