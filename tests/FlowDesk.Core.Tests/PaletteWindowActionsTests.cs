using System.Reflection;
using System.Runtime.InteropServices;
using FlowDesk.Core.Desktops;
using FlowDesk.Core.Hotkeys;
using FlowDesk.Core.Model;
using FlowDesk.Core.Palette;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Tests;

internal sealed class PaletteTargetOps : IWindowOps
{
    public long Foreground { get; set; } = 999;
    public int ForegroundReads { get; private set; }
    public WindowMetrics Metrics { get; set; } = new(new(10, 10, 800, 600), new(0, 0, 1920, 1040), false, false, true);
    public HashSet<long> Shell { get; } = [];
    public HashSet<long> Own { get; } = [];
    public HashSet<long> Gone { get; } = [];
    public List<long> Activated { get; } = [];
    public List<long> Moved { get; } = [];

    public long GetForeground() { ForegroundReads++; return Foreground; }
    public bool IsShellWindow(long handle) => Shell.Contains(handle);
    public bool IsOwnWindow(long handle) => Own.Contains(handle);
    public WindowMetrics GetMetrics(long handle) => Metrics with { Exists = Metrics.Exists && !Gone.Contains(handle) };
    public void Restore(long handle) => Activated.Add(handle);
    public void Maximize(long handle) => Activated.Add(handle);
    public void Minimize(long handle) => Activated.Add(handle);
    public bool Move(long handle, PixelRect rect) { Moved.Add(handle); return true; }
    public bool Activate(long handle) { Activated.Add(handle); return true; }
    public IReadOnlyList<FocusWindow> GetWindowsInZOrder() => [];
}

internal sealed class PaletteTargetDesktops : IVirtualDesktops
{
    public bool IsAvailable { get; set; } = true;
    public int? Count { get; set; } = 3;
    public List<int> Moves { get; } = [];
    public List<int> Switches { get; } = [];
    public string Status => "Fake desktop backend.";
    public int? GetCount() => Count;
    public int? GetCurrent() => 0;
    public bool GoTo(int index) { Switches.Add(index); return true; }
    public bool MoveWindow(long handle, int index) { Moves.Add(index); return true; }
    public bool? IsWindowOnCurrent(long handle) => true;
    public int? Create() => Count + 1;
    public void Dispose() { }
}

public sealed class PaletteWindowActionsTests
{
    private static readonly PixelRect OddWorkArea = new(-1920, -200, 1921, 1081);

    private static (PaletteWindowActions Actions, PaletteTargetOps Ops, FakeWindowSystem Windows, PaletteTargetDesktops Desktops, long Handle)
        Setup(PixelRect? work = null, PixelRect? rect = null)
    {
        var ops = new PaletteTargetOps { Metrics = new(rect ?? new(10, 10, 800, 600), work ?? OddWorkArea, false, false, true) };
        var windows = new FakeWindowSystem();
        windows.Monitors.Clear();
        windows.Monitors.Add(new("\\\\.\\DISPLAY1", new(0, 0, 1920, 1080), work ?? new(0, 0, 1920, 1040), true, 96));
        var window = windows.Add("app.exe", "Target");
        if (rect is { } custom)
        {
            int index = windows.Windows.IndexOf(window);
            windows.Windows[index] = window with { NormalRect = custom };
        }
        var desktops = new PaletteTargetDesktops();
        return (new(ops, windows, desktops), ops, windows, desktops, window.Handle);
    }

    private static int Portion(int extent) => (int)Math.Floor((extent - WindowGeometry.Gap) * 0.5);

    /// <summary>
    /// The palette must reuse the hotkey window backend, never grow a second copy of the Win32 code.
    /// Reflection keeps this true even if a future edit adds a local P/Invoke for convenience.
    /// </summary>
    [Fact]
    public void CoreActionsReuseTheWindowAndDesktopInterfacesWithoutPInvoke()
    {
        Type type = typeof(PaletteWindowActions);
        Assert.DoesNotContain(type.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static | BindingFlags.DeclaredOnly),
            method => method.GetCustomAttributes(typeof(DllImportAttribute), inherit: false).Length > 0);
        ParameterInfo[] parameters = Assert.Single(type.GetConstructors()).GetParameters();
        Assert.Contains(parameters, p => p.ParameterType == typeof(IWindowSystem));
        Assert.Contains(parameters, p => p.ParameterType == typeof(IVirtualDesktops));
    }

    [Fact]
    public void EveryHalfAndQuarterUsesTheResultWindowAndOddNegativeWorkArea()
    {
        int leftWidth = Portion(OddWorkArea.Width), topHeight = Portion(OddWorkArea.Height);
        int rightX = OddWorkArea.X + leftWidth + WindowGeometry.Gap;
        int bottomY = OddWorkArea.Y + topHeight + WindowGeometry.Gap;
        var cases = new (WindowDirection Horizontal, WindowDirection? Vertical, PixelRect Expected)[]
        {
            (WindowDirection.Left, null, new(OddWorkArea.X, OddWorkArea.Y, leftWidth, OddWorkArea.Height)),
            (WindowDirection.Right, null, new(rightX, OddWorkArea.Y, OddWorkArea.Right - rightX, OddWorkArea.Height)),
            (WindowDirection.Up, null, new(OddWorkArea.X, OddWorkArea.Y, OddWorkArea.Width, topHeight)),
            (WindowDirection.Down, null, new(OddWorkArea.X, bottomY, OddWorkArea.Width, OddWorkArea.Bottom - bottomY)),
            (WindowDirection.Left, WindowDirection.Up, new(OddWorkArea.X, OddWorkArea.Y, leftWidth, topHeight)),
            (WindowDirection.Right, WindowDirection.Up, new(rightX, OddWorkArea.Y, OddWorkArea.Right - rightX, topHeight)),
            (WindowDirection.Left, WindowDirection.Down, new(OddWorkArea.X, bottomY, leftWidth, OddWorkArea.Bottom - bottomY)),
            (WindowDirection.Right, WindowDirection.Down, new(rightX, bottomY, OddWorkArea.Right - rightX, OddWorkArea.Bottom - bottomY)),
        };
        foreach (var (horizontal, vertical, expected) in cases)
        {
            var (actions, ops, windows, _, handle) = Setup();
            ops.Foreground = 777; // never the target: the result's window is the target
            Assert.True(actions.Snap(handle, horizontal, vertical, () => true));
            var placed = Assert.Single(windows.Placed);
            Assert.Equal(handle, placed.Handle);
            Assert.NotEqual(ops.Foreground, placed.Handle);
            Assert.Equal(expected, placed.Rect);
            Assert.Equal(WindowShow.Normal, placed.Show);
            Assert.True(placed.Rect.Width > 0 && placed.Rect.Height > 0);
            Assert.Equal(0, ops.ForegroundReads);
            Assert.Empty(ops.Activated);
            Assert.Empty(ops.Moved);
            Assert.Empty(windows.Fronted);
            Assert.Null(windows.Activated);
        }
    }

    [Fact]
    public void AStaleOrUnavailableTargetBlocksSnapping()
    {
        var (actions, _, windows, _, handle) = Setup();
        Assert.False(actions.Snap(handle, WindowDirection.Left, null, () => false));
        Assert.Empty(windows.Placed);

        var (shellActions, shellOps, shellWindows, _, shellHandle) = Setup();
        shellOps.Shell.Add(shellHandle);
        Assert.False(shellActions.Snap(shellHandle, WindowDirection.Left, null, () => true));
        Assert.Empty(shellWindows.Placed);

        var (ownActions, ownOps, ownWindows, _, ownHandle) = Setup();
        ownOps.Own.Add(ownHandle);
        Assert.False(ownActions.Snap(ownHandle, WindowDirection.Right, null, () => true));
        Assert.Empty(ownWindows.Placed);

        var (goneActions, goneOps, goneWindows, _, goneHandle) = Setup();
        goneOps.Gone.Add(goneHandle);
        Assert.False(goneActions.Snap(goneHandle, WindowDirection.Up, WindowDirection.Left, () => true));
        Assert.Empty(goneWindows.Placed);
    }

    [Fact]
    public void MonitorNextPreviousAndWrapStayInsideTheDestinationWorkArea()
    {
        var (actions, ops, windows, _, handle) = Setup(rect: new(10, 10, 800, 600));
        windows.Monitors.Clear();
        windows.Monitors.Add(new("A", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true, 96));
        windows.Monitors.Add(new("B", new(1920, 0, 1920, 1080), new(1920, 0, 1920, 1040), false, 96));
        windows.Monitors.Add(new("C", new(-1920, 0, 1920, 1080), new(-1920, 0, 1920, 1040), false, 96));
        var window = windows.Windows.Single(w => w.Handle == handle);
        windows.Windows[windows.Windows.IndexOf(window)] = window with { MonitorDevice = "B", NormalRect = new(10, 10, 800, 600) };

        Assert.True(actions.MoveMonitor(handle, next: true, () => true));
        Assert.Equal(new PixelRect(-1920, 10, 800, 600), Assert.Single(windows.Placed).Rect);

        windows.Placed.Clear();
        Assert.True(actions.MoveMonitor(handle, next: false, () => true));
        Assert.Equal(new PixelRect(0, 10, 800, 600), Assert.Single(windows.Placed).Rect);

        // Current C wraps forward to A; offsets are clamped to the destination bounds.
        window = windows.Windows.Single(w => w.Handle == handle);
        windows.Windows[windows.Windows.IndexOf(window)] = window with { MonitorDevice = "C" };
        windows.Placed.Clear();
        Assert.True(actions.MoveMonitor(handle, next: true, () => true));
        Assert.Equal(new PixelRect(1120, 10, 800, 600), Assert.Single(windows.Placed).Rect);

        // Previous from the first monitor wraps backward to the last one.
        window = windows.Windows.Single(w => w.Handle == handle);
        windows.Windows[windows.Windows.IndexOf(window)] = window with { MonitorDevice = "A", NormalRect = new(10, 10, 800, 600) };
        windows.Placed.Clear();
        Assert.True(actions.MoveMonitor(handle, next: false, () => true));
        Assert.Equal(new PixelRect(-1910, 10, 800, 600), Assert.Single(windows.Placed).Rect);

        Assert.Equal(0, ops.ForegroundReads);
        Assert.Empty(ops.Activated);
        Assert.Empty(windows.Fronted);
        Assert.Null(windows.Activated);
    }

    [Fact]
    public void MonitorMoveClampsAnOversizedWindowToTheDestination()
    {
        var (actions, _, windows, _, handle) = Setup(rect: new(-500, -300, 2400, 1600));
        windows.Monitors.Clear();
        windows.Monitors.Add(new("A", new(0, 0, 3200, 2000), new(0, 0, 3200, 2000), true, 96));
        windows.Monitors.Add(new("B", new(3200, 0, 1280, 800), new(3200, 0, 1280, 800), false, 96));
        var window = windows.Windows.Single(w => w.Handle == handle);
        windows.Windows[windows.Windows.IndexOf(window)] = window with { MonitorDevice = "A", NormalRect = new(-500, -300, 2400, 1600) };

        Assert.True(actions.MoveMonitor(handle, next: true, () => true));
        var target = Assert.Single(windows.Placed).Rect;
        Assert.Equal(new PixelRect(3200, 0, 1280, 800), target);
        Assert.True(target.X >= 3200 && target.Y >= 0 && target.Right <= 4480 && target.Bottom <= 800);
    }

    [Fact]
    public void MinimizedWindowIsRestoredOnTheDestinationMonitor()
    {
        var (actions, ops, windows, _, handle) = Setup(rect: new(10, 10, 800, 600));
        windows.Monitors.Clear();
        windows.Monitors.Add(new("A", new(0, 0, 1920, 1080), new(0, 0, 1920, 1040), true, 96));
        windows.Monitors.Add(new("B", new(1920, 0, 1920, 1080), new(1920, 0, 1920, 1040), false, 96));
        var window = windows.Windows.Single(w => w.Handle == handle);
        windows.Windows[windows.Windows.IndexOf(window)] = window with
        { MonitorDevice = "A", NormalRect = new(10, 10, 800, 600), Show = WindowShow.Minimized };

        Assert.True(actions.MoveMonitor(handle, next: true, () => true));

        var placed = Assert.Single(windows.Placed);
        Assert.Equal(handle, placed.Handle);
        Assert.Equal(new PixelRect(1930, 10, 800, 600), placed.Rect);
        Assert.Equal(WindowShow.Normal, placed.Show);
        Assert.Equal(WindowShow.Normal, windows.Windows.Single(w => w.Handle == handle).Show);
        Assert.Equal(0, ops.ForegroundReads);
        Assert.Null(windows.Activated);
    }

    [Fact]
    public void AStaleMonitorTargetBlocksTheMove()
    {
        var (actions, _, windows, _, handle) = Setup();
        windows.Monitors.Add(new("B", new(1920, 0, 1920, 1080), new(1920, 0, 1920, 1040), false, 96));
        Assert.False(actions.MoveMonitor(handle, next: true, () => false));
        Assert.Empty(windows.Placed);
    }

    [Fact]
    public void DesktopsAreZeroBasedInRangeAndNeverSwitchTheDesktop()
    {
        var (actions, _, _, desktops, handle) = Setup();
        Assert.True(actions.MoveDesktop(handle, 0, () => true));
        Assert.True(actions.MoveDesktop(handle, 2, () => true));
        Assert.False(actions.MoveDesktop(handle, 3, () => true));
        Assert.False(actions.MoveDesktop(handle, -1, () => true));
        Assert.Equal([0, 2], desktops.Moves);
        Assert.Empty(desktops.Switches);
    }

    [Fact]
    public void UnavailableDesktopBackendOrStaleTargetBlocksTheMove()
    {
        var (actions, ops, _, desktops, handle) = Setup();
        desktops.IsAvailable = false;
        Assert.False(actions.MoveDesktop(handle, 0, () => true));
        Assert.Empty(desktops.Moves);

        desktops.IsAvailable = true;
        desktops.Count = null;
        Assert.False(actions.MoveDesktop(handle, 0, () => true));
        desktops.Count = 3;
        Assert.False(actions.MoveDesktop(handle, 0, () => false));
        ops.Gone.Add(handle); // metrics do not gate desktops; shell/own do
        Assert.True(actions.MoveDesktop(handle, 0, () => true));
        Assert.Empty(desktops.Switches);
    }
}
