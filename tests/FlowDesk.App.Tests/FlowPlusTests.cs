using System.ComponentModel;
using System.Xml.Linq;
using FlowDesk.App.ViewModels;

namespace FlowDesk.App.Tests;

public sealed class FlowPlusTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public void StartsAsFreeWithMonthlyPlannedPrice()
    {
        var vm = new FlowPlusViewModel();
        Assert.False(vm.IsMemberPreview);
        Assert.True(vm.IsFreeView);
        Assert.Equal("Free", vm.PlanName);
        Assert.Equal("$4.99", vm.PriceText);
        Assert.Equal("per month", vm.PeriodText);
        Assert.Equal("Planned price. Not for sale yet.", vm.BillingNote);
    }

    [Fact]
    public void YearlyShowsYearlyPriceAndTheRealSaving()
    {
        var vm = new FlowPlusViewModel { BillingIndex = 1 };
        Assert.True(vm.IsYearly);
        Assert.Equal("$39.99", vm.PriceText);
        Assert.Equal("per year", vm.PeriodText);
        // 39.99 / (4.99 * 12) = 0.668 -> 33% less than paying monthly.
        Assert.Equal(33, FlowPlusViewModel.YearlySavingsPercent);
        Assert.Equal("Planned price. Saves 33% compared with paying monthly.", vm.BillingNote);
    }

    [Fact]
    public void BillingChangeRaisesEveryPriceText()
    {
        var vm = new FlowPlusViewModel();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => changed.Add(e.PropertyName);
        vm.BillingIndex = 1;
        Assert.Contains(nameof(vm.PriceText), changed);
        Assert.Contains(nameof(vm.PeriodText), changed);
        Assert.Contains(nameof(vm.BillingNote), changed);
        Assert.Contains(nameof(vm.IsYearly), changed);
    }

    [Fact]
    public void TransientNoSelectionFallsBackToMonthly()
    {
        var vm = new FlowPlusViewModel { BillingIndex = 1 };
        vm.BillingIndex = -1; // RadioButtons reports -1 while it rebuilds.
        Assert.Equal(0, vm.BillingIndex);
        Assert.Equal("$4.99", vm.PriceText);
    }

    [Fact]
    public void PreviewTogglesTheMemberViewAndBack()
    {
        var vm = new FlowPlusViewModel();
        var changed = new List<string?>();
        ((INotifyPropertyChanged)vm).PropertyChanged += (_, e) => changed.Add(e.PropertyName);

        vm.StartPreviewCommand.Execute(null);
        Assert.True(vm.IsMemberPreview);
        Assert.False(vm.IsFreeView);
        Assert.Equal("FlowPlus", vm.PlanName);
        Assert.Contains("Nothing was bought", vm.PlanStatus);
        Assert.Contains(nameof(vm.IsFreeView), changed);
        Assert.Contains(nameof(vm.PlanName), changed);
        Assert.Contains(nameof(vm.PlanStatus), changed);

        vm.EndPreviewCommand.Execute(null);
        Assert.False(vm.IsMemberPreview);
        Assert.Equal("Free", vm.PlanName);
    }

    [Fact]
    public void MemberPreviewUsesFixedSampleNumbers()
    {
        var vm = new FlowPlusViewModel();
        Assert.Equal("2 of 5 PCs in sync", vm.SyncStatusText);
        Assert.Equal(24, vm.AiUsagePercent, 3);
        Assert.Equal("240 of 1,000 requests used this month", vm.AiUsageText);
    }

    [Fact]
    public void FeatureListMatchesTheAgreedFiveAndKeepsFreeFeatures()
    {
        var features = new FlowPlusViewModel().Features;
        Assert.Equal(["Cloud sync", "FlowDesk AI", "Workspace history", "Team sharing", "Early updates"],
            features.Select(f => f.Title));
        Assert.All(features, f =>
        {
            Assert.False(string.IsNullOrWhiteSpace(f.Free));
            Assert.False(string.IsNullOrWhiteSpace(f.Plus));
            Assert.InRange(f.Glyph.Single(), '\uE000', '\uF8FF'); // one Segoe Fluent Icons glyph
        });
        Assert.Equal("Up to 5 PCs", features[0].Plus);
        Assert.Equal("Your own key", features[1].Free);
        Assert.Equal("1,000 requests a month", features[1].Plus);
        Assert.Equal("Cloud sync. Free: This PC only. FlowPlus: Up to 5 PCs.", features[0].AutomationName);
    }

    [Fact]
    public void PageIsLabelledAsADemoAndHasNoInputFields()
    {
        var page = XDocument.Parse(Source("Views", "FlowPlusPage.xaml"));
        var notice = page.Descendants().Single(e => e.Name.LocalName == "InfoBar");
        Assert.Equal("True", (string?)notice.Attribute("IsOpen"));
        Assert.Equal("False", (string?)notice.Attribute("IsClosable"));
        Assert.Contains("not for sale", (string?)notice.Attribute("Message"));
        Assert.Contains(page.Descendants(), e => e.Name.LocalName == "TextBlock" && (string?)e.Attribute("Text") == "Preview");
        // No account, credential or payment fields of any kind.
        string[] inputs = ["TextBox", "PasswordBox", "NumberBox", "AutoSuggestBox", "RichEditBox", "WebView2"];
        Assert.DoesNotContain(page.Descendants(), e => inputs.Contains(e.Name.LocalName));
        // Exactly one accent action on the page.
        Assert.Single(page.Descendants(), e => ((string?)e.Attribute("Style"))?.Contains("AccentButtonStyle") == true);
    }

    [Fact]
    public void NavigationAndPaletteReachTheFlowPlusPage()
    {
        var window = XDocument.Parse(Source("MainWindow.xaml"));
        var item = window.Descendants().Single(e => e.Name.LocalName == "NavigationViewItem" && (string?)e.Attribute("Tag") == "FlowPlus");
        Assert.Equal("FlowPlus", (string?)item.Attribute("Content"));
        Assert.Contains("AppPage.FlowPlus => typeof(FlowPlusPage)", Source("MainWindow.xaml.cs"));
        Assert.Contains("AppPage.FlowPlus, AppPage.Settings", Source("Services", "CommandPaletteService.cs"));
        Assert.Contains("FlowPlus }", Source("ViewModels", "AppViewModels.cs"));
    }
}
