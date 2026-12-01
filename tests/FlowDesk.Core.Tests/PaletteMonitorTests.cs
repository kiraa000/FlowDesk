using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteMonitorTests
{
    private static readonly PaletteMonitorRect Primary = new(0, 0, 1920, 1080, true);
    private static readonly PaletteMonitorRect Right = new(1920, 0, 2560, 1440, false);

    [Fact]
    public void MainUsesThePrimaryDisplayEvenWhenAnotherIsFirst()
    {
        var monitors = new[] { Right, Primary };
        Assert.Equal(1, PaletteMonitorChoice.Pick(monitors, PaletteMonitorMode.Main, 0, 0));
    }

    [Fact]
    public void PointerUsesTheMonitorUnderTheCursor()
    {
        var monitors = new[] { Primary, Right };
        Assert.Equal(1, PaletteMonitorChoice.Pick(monitors, PaletteMonitorMode.Pointer, 2500, 900));
        Assert.Equal(0, PaletteMonitorChoice.Pick(monitors, PaletteMonitorMode.Pointer, 100, 100));
    }

    [Fact]
    public void PointerOutsideEveryMonitorFallsBackToPrimary()
    {
        var monitors = new[] { Right, Primary };
        Assert.Equal(1, PaletteMonitorChoice.Pick(monitors, PaletteMonitorMode.Pointer, -500, 900));
    }

    [Fact]
    public void ActiveUsesTheMonitorWithTheLargestWindowOverlap()
    {
        var monitors = new[] { Primary, Right };
        var mostlyRight = new PaletteRect(1800, 100, 800, 600);
        Assert.Equal(1, PaletteMonitorChoice.Pick(monitors, PaletteMonitorMode.Active, 0, 0, mostlyRight));
        var mostlyLeft = new PaletteRect(1000, 100, 600, 600);
        Assert.Equal(0, PaletteMonitorChoice.Pick(monitors, PaletteMonitorMode.Active, 2500, 900, mostlyLeft));
    }

    [Fact]
    public void ActiveWindowOnARemovedMonitorFallsBackToPrimary()
    {
        var monitors = new[] { Primary, Right };
        var missing = new PaletteRect(9000, 9000, 400, 300);
        Assert.Equal(0, PaletteMonitorChoice.Pick(monitors, PaletteMonitorMode.Active, 2500, 900, missing));
    }

    [Fact]
    public void ActiveWithoutAWindowKeepsTheCursorFallback()
    {
        var monitors = new[] { Primary, Right };
        Assert.Equal(1, PaletteMonitorChoice.Pick(monitors, PaletteMonitorMode.Active, 2500, 900, null));
    }

    [Fact]
    public void NoMonitorsMeansNoChoice()
    {
        Assert.Equal(PaletteMonitorChoice.None,
            PaletteMonitorChoice.Pick([], PaletteMonitorMode.Main, 0, 0));
    }
}
