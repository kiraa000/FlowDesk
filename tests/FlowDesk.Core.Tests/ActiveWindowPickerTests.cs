using FlowDesk.Core.Hotkeys;
using FlowDesk.Core.Model;

namespace FlowDesk.Core.Tests;

/// <summary>P1: active-window shortcuts must skip an unusable foreground and use the top usable window.</summary>
public sealed class ActiveWindowPickerTests
{
    private static FocusWindow Window(long handle, PixelRect rect, string title = "Window", string cls = "Win",
        bool visible = true, bool cloaked = false, bool minimized = false, bool tool = false, int z = 0) =>
        new(handle, rect, z, visible, cloaked, minimized, title, cls, tool);

    // Parsec keeps an elevated, invisible 1x1 window in the foreground (reported rect 1,1,2,2).
    private static FocusWindow Tiny(long handle = 1, bool visible = true, string title = "Parsec", string cls = "ParsecMinFrameRate81") =>
        Window(handle, new PixelRect(1, 1, 2, 2), title, cls, visible: visible);

    private static FocusWindow Normal(long handle) => Window(handle, new PixelRect(100, 100, 800, 600));

    [Fact]
    public void TinyForegroundFallsBackToTheTopmostUsableWindow()
    {
        var windows = new List<FocusWindow> { Tiny(), Normal(2), Normal(3) };

        Assert.Equal(2, ActiveWindowPicker.Select(Tiny(), windows));
    }

    [Fact]
    public void UsableForegroundIsKept()
    {
        var windows = new List<FocusWindow> { Normal(2), Normal(3) };

        Assert.Equal(2, ActiveWindowPicker.Select(Normal(2), windows));
    }

    [Fact]
    public void ForegroundWithoutATitleIsKept()
    {
        var foreground = Normal(2) with { Title = "" };
        var windows = new List<FocusWindow> { foreground, Normal(3) };

        Assert.Equal(2, ActiveWindowPicker.Select(foreground, windows));
    }

    [Fact]
    public void ToolWindowForegroundIsKept()
    {
        var foreground = Normal(2) with { IsToolWindow = true };
        var windows = new List<FocusWindow> { foreground, Normal(3) };

        Assert.Equal(2, ActiveWindowPicker.Select(foreground, windows));
    }

    [Theory]
    [InlineData(false, false, false)]
    [InlineData(true, true, false)]
    [InlineData(true, false, true)]
    public void HiddenCloakedOrMinimizedForegroundFallsBack(bool visible, bool cloaked, bool minimized)
    {
        var foreground = Normal(2) with { IsVisible = visible, IsCloaked = cloaked, IsMinimized = minimized };
        var windows = new List<FocusWindow> { foreground, Normal(3) };

        Assert.Equal(3, ActiveWindowPicker.Select(foreground, windows));
    }

    [Fact]
    public void OnlyUnusableWindowsReturnZero()
    {
        var windows = new List<FocusWindow> { Tiny(), Tiny(2, title: ""), Tiny(3, visible: false) };

        Assert.Equal(0, ActiveWindowPicker.Select(null, windows));
        Assert.Equal(0, ActiveWindowPicker.Select(Tiny(), windows));
    }

    [Fact]
    public void InvisibleCloakedMinimizedToolAndUntitledCandidatesAreSkipped()
    {
        var windows = new List<FocusWindow>
        {
            Tiny(),
            Normal(2) with { IsVisible = false },
            Normal(3) with { IsCloaked = true },
            Normal(4) with { IsMinimized = true },
            Normal(5) with { Title = "" },
            Normal(6) with { IsToolWindow = true },
            Normal(7) with { ClassName = "Shell_TrayWnd" },
            Normal(8) with { Rect = new PixelRect(0, 0, 0, 0) },
            Normal(9),
        };

        Assert.Equal(9, ActiveWindowPicker.Select(Tiny(), windows));
    }

    [Fact]
    public void CandidateOnAnotherVirtualDesktopIsSkipped()
    {
        var windows = new List<FocusWindow> { Tiny(), Normal(2), Normal(3) };
        var elsewhere = new HashSet<long> { 2 };

        Assert.Equal(3, ActiveWindowPicker.Select(Tiny(), windows, handle => !elsewhere.Contains(handle)));
    }

    [Fact]
    public void NoUsableWindowOnTheCurrentDesktopReturnsZero()
    {
        var windows = new List<FocusWindow> { Normal(2) };

        Assert.Equal(0, ActiveWindowPicker.Select(null, windows, _ => false));
    }
}
