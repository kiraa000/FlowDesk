using System.Globalization;
using System.Text;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Windows.Foundation;

namespace FlowDesk.App.Services;

/// <summary>
/// Env-gated layout dump for the wide-window centering bug. Reads the log path once; when the
/// variable is absent nothing is allocated, subscribed or timed.
/// </summary>
internal sealed class LayoutDiagnostics
{
    private const string Variable = "FLOWDESK_LAYOUT_DIAGNOSTICS_LOG";
    private readonly string path;
    private readonly FrameworkElement root;
    private readonly NavigationView navigation;
    private readonly Grid content;
    private readonly Frame pageFrame;
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly object gate = new();
    private string pending = "";
    private int dumps;

    private LayoutDiagnostics(string path, FrameworkElement root, NavigationView navigation, Grid content, Frame pageFrame)
    {
        this.path = path; this.root = root; this.navigation = navigation; this.content = content; this.pageFrame = pageFrame;
        timer.Tick += (_, _) => { timer.Stop(); var reason = pending; pending = ""; Dump(reason); };
    }

    public static LayoutDiagnostics? TryCreate(FrameworkElement root, NavigationView navigation, Grid content, Frame pageFrame)
    {
        string? path = Environment.GetEnvironmentVariable(Variable);
        return string.IsNullOrWhiteSpace(path) ? null : new(path, root, navigation, content, pageFrame);
    }

    /// <summary>Restarts the 300 ms debounce; several layout/navigation changes make one dump.</summary>
    public void Schedule(string reason)
    {
        pending = pending.Length == 0 ? reason
            : pending.Contains(reason, StringComparison.Ordinal) ? pending : pending + "+" + reason;
        timer.Stop(); timer.Start();
    }

    private void Dump(string reason)
    {
        try
        {
            var scale = root.XamlRoot?.RasterizationScale ?? 0;
            var lines = new List<string>
            {
                $"layout dump #{++dumps} reason={reason} window={F(root.ActualWidth)}x{F(root.ActualHeight)} scale={F(scale)} displayMode={navigation.DisplayMode} paneOpen={navigation.IsPaneOpen}"
            };
            Add(lines, "Root", root);
            Add(lines, "Navigation", navigation);
            Add(lines, "NavigationContent", content);
            foreach (var child in content.Children.OfType<FrameworkElement>())
            {
                int row = Grid.GetRow(child);
                if (row >= content.RowDefinitions.Count ||
                    content.RowDefinitions[row].Height.GridUnitType != GridUnitType.Auto) continue;
                Add(lines, $"AutoRow{row}:{Label(child)}", child);
            }
            Add(lines, "PageFrame", pageFrame);
            if (pageFrame.Content is FrameworkElement page)
            {
                Add(lines, "Page:" + page.GetType().Name, page);
                var scroll = Find<ScrollViewer>(page);
                if (scroll is not null) Add(lines, "PageScrollViewer", scroll);
                var stack = (scroll?.Content as StackPanel) ?? Find<StackPanel>(page);
                if (stack is not null) Add(lines, "PageRootStackPanel", stack);
            }
            Write(lines);
        }
        catch (Exception) { /* diagnostics never break the app */ }
    }

    private void Add(List<string> lines, string label, FrameworkElement element)
    {
        var offset = OffsetToRoot(element);
        var line = new StringBuilder()
            .Append(label)
            .Append(" type=").Append(element.GetType().Name)
            .Append(" name=").Append(Label(element))
            .Append(" visibility=").Append(element.Visibility)
            .Append(" desired=").Append(F(element.DesiredSize.Width)).Append('x').Append(F(element.DesiredSize.Height))
            .Append(" actual=").Append(F(element.ActualWidth)).Append('x').Append(F(element.ActualHeight))
            .Append(" actualOffset=").Append(F(element.ActualOffset.X)).Append(',').Append(F(element.ActualOffset.Y))
            .Append(" rootOffset=").Append(F(offset.X)).Append(',').Append(F(offset.Y));
        if (element is ScrollViewer scroll)
            line.Append(" viewport=").Append(F(scroll.ViewportWidth))
                .Append(" extent=").Append(F(scroll.ExtentWidth))
                .Append(" scrollable=").Append(F(scroll.ScrollableWidth))
                .Append(" hoffset=").Append(F(scroll.HorizontalOffset));
        if (element is StackPanel)
            line.Append(" scale=").Append(F(root.XamlRoot?.RasterizationScale ?? 0));
        if (element is NavigationView nav)
            line.Append(" displayMode=").Append(nav.DisplayMode).Append(" paneOpen=").Append(nav.IsPaneOpen);
        lines.Add(line.ToString());
    }

    private Point OffsetToRoot(UIElement element)
    {
        try { return element.TransformToVisual(root).TransformPoint(new Point(0, 0)); }
        catch (Exception) { return new Point(double.NaN, double.NaN); }
    }

    private static string Label(FrameworkElement element) =>
        string.IsNullOrEmpty(element.Name) ? "-" : element.Name;

    private static T? Find<T>(DependencyObject node) where T : DependencyObject
    {
        if (node is T match) return match;
        int count = VisualTreeHelper.GetChildrenCount(node);
        for (int i = 0; i < count; i++)
            if (Find<T>(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
        return null;
    }

    private static string F(double value) => value.ToString("0.###", CultureInfo.InvariantCulture);

    private void Write(IReadOnlyList<string> lines)
    {
        try
        {
            lock (gate) File.AppendAllText(path, string.Join(Environment.NewLine, lines) + Environment.NewLine);
        }
        catch (Exception) { /* an unwritable path is not a reason to disturb the UI */ }
    }
}
