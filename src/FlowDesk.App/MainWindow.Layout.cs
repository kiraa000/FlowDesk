using FlowDesk.App.Services;

namespace FlowDesk.App;

// Optional wide-window layout dump; no timer, subscription or field use without the env var.
public sealed partial class MainWindow
{
    private LayoutDiagnostics? layoutDiagnostics;

    private void InitializeLayoutDiagnostics()
    {
        layoutDiagnostics = LayoutDiagnostics.TryCreate(Root, Navigation, NavigationContent, PageFrame);
        if (layoutDiagnostics is null) return;
        Root.SizeChanged += (_, _) => layoutDiagnostics?.Schedule("size");
    }

    private void ScheduleLayoutDump(string reason) => layoutDiagnostics?.Schedule(reason);
}
