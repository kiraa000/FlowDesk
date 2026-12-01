using System.Xml.Linq;

namespace FlowDesk.App.Tests;

public sealed class HotkeysRowMarkupTests
{
    [Fact] public void LabelAndBindingsShareTheFirstRowWithAFixedKeyColumn()
    {
        var row = RowGrid();
        Assert.Equal(new[] { "*", "Auto" }, row.Element(PaletteMarkupFixture.Xaml + "Grid.ColumnDefinitions")!
            .Elements().Select(e => (string?)e.Attribute("Width")));
        var labelStack = row.Elements(PaletteMarkupFixture.Xaml + "StackPanel").Single();
        var label = labelStack.Elements(PaletteMarkupFixture.Xaml + "TextBlock").First();
        Assert.Equal("NoWrap", (string?)label.Attribute("TextWrapping"));
        Assert.Equal("CharacterEllipsis", (string?)label.Attribute("TextTrimming"));
        Assert.NotNull(label.Attribute("ToolTipService.ToolTip"));
        var description = labelStack.Elements(PaletteMarkupFixture.Xaml + "TextBlock").Skip(1).Single();
        Assert.Equal("{Binding Description}", (string?)description.Attribute("Text"));
        Assert.Contains("HasDescription", (string?)description.Attribute("Visibility") ?? "");

        var binding = BindingGrid(row);
        Assert.Equal(new[] { "190", "112", "40" }, binding.Element(PaletteMarkupFixture.Xaml + "Grid.ColumnDefinitions")!
            .Elements().Select(e => (string?)e.Attribute("Width")));
        var caps = binding.Elements(PaletteMarkupFixture.Xaml + "ItemsControl")
            .Single(e => (string?)e.Attribute("ItemsSource") == "{Binding Keys}");
        Assert.Equal("0", (string?)caps.Attribute("Grid.Column"));
        Assert.Equal("Left", (string?)caps.Attribute("HorizontalAlignment"));
        var toggle = binding.Elements(PaletteMarkupFixture.Xaml + "ToggleSwitch").Single();
        Assert.Equal("2", (string?)toggle.Attribute("Grid.Column"));
        Assert.Equal("40", (string?)toggle.Attribute("Width"));
        Assert.Equal("0", (string?)toggle.Attribute("MinWidth")); // native default 154 leaves a large blank tail
        Assert.Equal("Right", (string?)toggle.Attribute("HorizontalAlignment"));
    }

    [Fact] public void ConditionalStatusHasConstrainedTextAndCautionGlyphNotColorAlone()
    {
        var status = BindingGrid(RowGrid()).Elements(PaletteMarkupFixture.Xaml + "Grid")
            .Single(e => (string?)e.Attribute("Grid.Row") == "1");
        Assert.Equal("0", (string?)status.Attribute("Grid.Column"));
        Assert.Contains("ShowStatus", (string?)status.Attribute("Visibility") ?? "");
        var icon = status.Element(PaletteMarkupFixture.Xaml + "FontIcon")!;
        Assert.Equal("\uE7BA", (string?)icon.Attribute("Glyph"));
        Assert.Contains("IsConflict", (string?)icon.Attribute("Visibility") ?? "");
        var warningText = status.Elements(PaletteMarkupFixture.Xaml + "TextBlock")
            .Single(e => ((string?)e.Attribute("Visibility"))?.Contains("{Binding IsConflict,") == true);
        Assert.Equal("{ThemeResource SystemFillColorCautionBrush}", (string?)warningText.Attribute("Foreground"));
        Assert.Equal("1", (string?)warningText.Attribute("Grid.Column"));
        Assert.Equal("NoWrap", (string?)warningText.Attribute("TextWrapping"));
    }

    private static XElement RowGrid()
    {
        var xaml = PaletteMarkupFixture.Xaml;
        var document = XDocument.Load(Path.Combine(AppContext.BaseDirectory, "Fixtures", "HotkeysPage.xaml"));
        var rows = document.Descendants(xaml + "ItemsControl").Single(e => (string?)e.Attribute("ItemsSource") == "{Binding Rows}");
        return rows.Element(xaml + "ItemsControl.ItemTemplate")!.Element(xaml + "DataTemplate")!.Element(xaml + "Border")!.Element(xaml + "Grid")!;
    }

    private static XElement BindingGrid(XElement row)
    {
        var xaml = PaletteMarkupFixture.Xaml;
        var bindings = row.Elements(xaml + "ItemsControl").Single(e => (string?)e.Attribute("ItemsSource") == "{Binding Bindings}");
        return bindings.Element(xaml + "ItemsControl.ItemTemplate")!.Element(xaml + "DataTemplate")!.Element(xaml + "Grid")!;
    }
}
