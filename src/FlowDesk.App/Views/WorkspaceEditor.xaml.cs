using FlowDesk.App.Services;
using FlowDesk.App.ViewModels;
using FlowDesk.Core.Apps;
using FlowDesk.Core.Layout;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;
using Microsoft.UI.Xaml;
using Microsoft.UI.Xaml.Automation;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Input;
using Microsoft.UI.Xaml.Media;
using Windows.ApplicationModel.DataTransfer;
using Windows.System;
using IconSource = FlowDesk.App.Services.IconSource;

namespace FlowDesk.App.Views;

/// <summary>View-only canvas rendering. Persisted editing rules live in WorkspacePlanEditor.</summary>
public sealed partial class WorkspaceEditor : UserControl
{
    private sealed record ZoneKey(string MonitorId, int ZoneIndex);
    private WorkspaceDetailsViewModel? vm;
    private WorkspaceViewModel? workspace;
    private IReadOnlyList<MonitorInfo> monitors = [];
    private int desktop;
    private int liveDesktopCount = 1;
    private bool rendering;
    private int initialization;
    private WorkspaceItem? removed;
    private int removedIndex;
    private Button? firstLayoutChoice;
    private EditorPanelLayout panelLayout = EditorPanelLayout.ForWidth(0);
    private const string DragKey = "FlowDesk.WorkspaceItem";

    public WorkspaceEditor()
    {
        InitializeComponent();
        SearchPanel.ZoneChoiceRequested += OnZoneChoiceRequested;
        Unloaded += (_, _) => { if (workspace is not null) workspace.Items.CollectionChanged -= ItemsChanged; };
    }

    internal async Task InitializeAsync(WorkspaceDetailsViewModel details)
    {
        int version = ++initialization;
        if (workspace is not null) workspace.Items.CollectionChanged -= ItemsChanged;
        vm = details; workspace = details.Workspace; desktop = 0; removed = null;
        UndoBar.IsOpen = false; UndoBar.Visibility = Visibility.Collapsed;
        if (workspace is null) return;
        workspace.Items.CollectionChanged += ItemsChanged;
        _ = SearchPanel.LoadAsync(details.Owner.Ui.LoadAppSourcesAsync);
        MonitorLoading.IsActive = true; MonitorLoading.Visibility = Visibility.Visible;
        try
        {
            var live = await Task.Run(() => (Monitors: details.Owner.Services.Windows.GetMonitors(), Desktops: details.Owner.Services.Desktops.GetCount()));
            if (version != initialization) return;
            monitors = live.Monitors; liveDesktopCount = Math.Max(1, live.Desktops ?? 1);
            // A workspace saved on desktop 3 must not open on an empty desktop 1 that looks unsaved.
            desktop = WorkspacePlanEditor.FirstUsedDesktop(workspace.Model);
            Render();
        }
        catch (Exception ex) { new CrashLog().TryWrite(CrashSource.Activation, ex); ShowStatus("Monitors could not be read. Reopen this workspace to try again."); }
        finally { if (version == initialization) { MonitorLoading.IsActive = false; MonitorLoading.Visibility = Visibility.Collapsed; } }
    }

    private void ItemsChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e) => Render();
    private int DesktopCount => Math.Max(liveDesktopCount, Math.Max(workspace?.Model.Desktops.Select(d => d.Index + 1).DefaultIfEmpty(1).Max() ?? 1,
        workspace?.Model.Items.Select(i => (i.Window?.Zone?.DesktopIndex ?? i.Window?.DesktopIndex ?? 0) + 1).DefaultIfEmpty(1).Max() ?? 1));
    private void Save()
    {
        var services = vm!.Owner.Services;
        services.Switcher.ResetSession(workspace!.Model.Id);
        // The running roamer cloned its placements at open: an edit of the active workspace must reach it
        // without reopening (zones, and One window across desktops turned On/Off).
        if (services.Switcher.ActiveWorkspaceId == workspace.Model.Id) services.Restorer.RefreshRoaming(workspace.Model);
        services.Changed(); workspace.RefreshPositions(); Render();
    }
    // Closed InfoBars stay Visible by design and would keep their StackPanel spacing.
    private void ShowStatus(string text) { Status.Message = text; Status.IsOpen = true; Status.Visibility = Visibility.Visible; }
    private static string PresetName(ZonePreset preset) => preset switch { ZonePreset.MainSide => "Main + side", _ => preset.ToString() };
    private static TextBlock Text(string text, string style = "BodyTextBlockStyle") => new()
    { Text = text, Style = (Style)Application.Current.Resources[style], TextTrimming = TextTrimming.CharacterEllipsis, TextWrapping = TextWrapping.Wrap };
    private static Button Button(string label, RoutedEventHandler click)
    {
        var button = new Button { Content = label }; button.Click += click; AutomationProperties.SetName(button, label); return button;
    }

    private void Render()
    {
        if (workspace is null || rendering) return;
        rendering = true;
        try
        {
            DesktopLabel.Text = $"Desktop {desktop + 1} of {DesktopCount}";
            Previous.IsEnabled = desktop > 0; Next.IsEnabled = desktop + 1 < DesktopCount;
            Hint.Visibility = workspace.Model.Items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
            firstLayoutChoice = null;
            Monitors.Children.Clear();
            var display = monitors.ToList();
            foreach (var plan in workspace.Model.Desktops.FirstOrDefault(d => d.Index == desktop)?.Monitors ?? [])
                if (!display.Any(m => MonitorFold.Identity(m) == plan.MonitorStableId))
                {
                    var saved = workspace.Model.Items.Select(i => i.Window).FirstOrDefault(w => w?.Zone?.MonitorStableId == plan.MonitorStableId);
                    var bounds = saved?.MonitorBounds is { IsEmpty: false } rect ? rect : new PixelRect(display.Select(m => m.Bounds.Right).DefaultIfEmpty(0).Max(), 0, 1920, 1080);
                    display.Add(new(plan.MonitorStableId, bounds, bounds, false, 96, plan.MonitorName, plan.MonitorStableId));
                }
            if (display.Count == 0) { Monitors.Height = 40; ShowStatus("No monitors found. Connect a display and reopen this workspace."); }
            else
            {
                double canvasWidth = panelLayout.CanvasWidth > 0 ? panelLayout.CanvasWidth : Monitors.ActualWidth;
                var layout = MonitorFrameLayout.Arrange(display, canvasWidth);
                foreach (var placement in layout.Frames)
                {
                    var frame = BuildMonitor(placement.Monitor, placement.Width, placement.Height);
                    Canvas.SetLeft(frame, placement.Left);
                    Canvas.SetTop(frame, placement.Top);
                    Monitors.Children.Add(frame);
                }
                Monitors.Height = layout.Height;
            }
            RenderTray();
        }
        finally { rendering = false; }
    }

    private Border BuildMonitor(MonitorInfo monitor, double width, double height)
    {
        string id = MonitorFold.Identity(monitor);
        var plan = workspace!.Model.Desktops.FirstOrDefault(d => d.Index == desktop)?.Monitors.FirstOrDefault(m => m.MonitorStableId == id);
        var content = new StackPanel { Spacing = 8 };
        bool connected = monitors.Any(m => MonitorFold.Identity(m) == id);
        content.Children.Add(Text(MonitorFold.Label(monitor) + (monitor.IsPrimary ? " · Main" : ""), "CaptionTextBlockStyle"));
        if (!connected) content.Children.Add(Text("Not connected — its apps will move to a connected monitor.", "CaptionTextBlockStyle"));
        if (plan?.Preset is not { } preset)
        {
            content.Children.Add(Text("Choose a layout", "BodyStrongTextBlockStyle"));
            var picker = new Grid { ColumnSpacing = 4, RowSpacing = 4 };
            for (int i = 0; i < 3; i++) picker.ColumnDefinitions.Add(new());
            picker.RowDefinitions.Add(new()); picker.RowDefinitions.Add(new());
            int n = 0;
            foreach (var option in Enum.GetValues<ZonePreset>())
            {
                var choice = Button(PresetName(option), (_, _) => { WorkspacePlanEditor.SetPreset(workspace.Model, desktop, monitor, option); Save(); });
                firstLayoutChoice ??= choice;
                var tile = new StackPanel { Spacing = 4 };
                var preview = new Canvas { Width = 64, Height = 40 };
                for (int zone = 0; zone < ZoneGeometry.Count(option); zone++)
                {
                    var rect = ZoneGeometry.Rect(option, zone, new(0, 0, 64, 40));
                    var shape = new Border { Style = (Style)Resources["ZonePreview"], Width = Math.Max(1, rect.Width - 2), Height = Math.Max(1, rect.Height - 2) };
                    Canvas.SetLeft(shape, rect.X); Canvas.SetTop(shape, rect.Y); preview.Children.Add(shape);
                }
                tile.Children.Add(preview); tile.Children.Add(Text(PresetName(option), "CaptionTextBlockStyle")); choice.Content = tile;
                choice.HorizontalAlignment = HorizontalAlignment.Stretch;
                Grid.SetColumn(choice, n % 3); Grid.SetRow(choice, n++ / 3); picker.Children.Add(choice);
            }
            content.Children.Add(picker);
        }
        else
        {
            var layouts = new ComboBox { ItemsSource = Enum.GetValues<ZonePreset>().Select(PresetName).ToArray(), SelectedIndex = (int)preset, HorizontalAlignment = HorizontalAlignment.Stretch };
            AutomationProperties.SetName(layouts, $"Layout for {monitor.FriendlyName}");
            layouts.SelectionChanged += (_, _) => { if (layouts.SelectedIndex >= 0) { WorkspacePlanEditor.SetPreset(workspace.Model, desktop, monitor, (ZonePreset)layouts.SelectedIndex); Save(); } };
            content.Children.Add(layouts);
            var zones = new Grid { ColumnSpacing = 4, RowSpacing = 4, Height = Math.Max(100, height - (connected ? 100 : 132)) };
            int count = ZoneGeometry.Count(preset);
            int columns = preset == ZonePreset.Grid ? 2 : count;
            for (int c = 0; c < columns; c++) zones.ColumnDefinitions.Add(new() { Width = new GridLength(preset == ZonePreset.MainSide ? (c == 0 ? 68 : 32) : 1, GridUnitType.Star) });
            zones.RowDefinitions.Add(new()); if (preset == ZonePreset.Grid) zones.RowDefinitions.Add(new());
            for (int z = 0; z < count; z++)
            {
                var zone = BuildZone(monitor, z); Grid.SetColumn(zone, z % columns); Grid.SetRow(zone, z / columns); zones.Children.Add(zone);
            }
            content.Children.Add(zones);
        }
        return new Border { Width = width, MinHeight = height, Style = (Style)Resources["MonitorFrame"], Child = content, Opacity = connected ? 1 : 0.7 };
    }

    private Button BuildZone(MonitorInfo monitor, int zoneIndex)
    {
        string monitorId = MonitorFold.Identity(monitor);
        var items = workspace!.Model.Items.Where(i => i.Window?.Zone is { } z && z.DesktopIndex == desktop && z.MonitorStableId == monitorId && z.ZoneIndex == zoneIndex).OrderBy(i => i.Window!.Zone!.Slot).ToList();
        var button = new Button { Style = (Style)Resources["ZoneButton"], AllowDrop = true, CanDrag = items.Count > 0,
            Tag = new ZoneKey(monitorId, zoneIndex) };
        button.DragStarting += (_, e) => { if (items.Count > 0) { e.Data.Properties[DragKey] = items[0].Id; e.Data.RequestedOperation = DataPackageOperation.Move; } };
        EnableButtonDrag(button);
        var stack = new StackPanel { Spacing = 4 };
        string label = items.Count == 0 ? "Drop an app" : items.Count == 1 ? items[0].Name
            : items.All(i => i.Name == items[0].Name) ? $"{items[0].Name} ×{items.Count}" : $"{items[0].Name} +{items.Count - 1}";
        if (items.Count == 0) stack.Children.Add(Text(label, "CaptionTextBlockStyle"));
        else stack.Children.Add(AppLabel(items[0], label, 20));
        if (items.Count > 0) stack.Children.Add(Text(Detail(items[0]), "CaptionTextBlockStyle"));
        button.Content = stack;
        AutomationProperties.SetName(button, $"Desktop {desktop + 1}, {MonitorFold.Label(monitor)}, zone {zoneIndex + 1}: {(items.Count == 0 ? "Pick an app" : string.Join(", ", items.Select(i => i.Name)))}");
        button.Click += (_, _) => ZoneFlyout(button, monitorId, zoneIndex, items);
        // The visible, dragged and Delete target are the same app: the top one (slot 0, most recently placed).
        button.KeyDown += (_, e) => { if (e.Key == VirtualKey.Delete && items.Count > 0) { Remove(items[0]); e.Handled = true; } };
        button.DragOver += (_, e) =>
        {
            if (!e.DataView.Properties.ContainsKey(DragKey) &&
                !e.DataView.Properties.ContainsKey(WorkspaceAppSearch.NewAppDragKey)) return;
            e.AcceptedOperation = e.DataView.Properties.ContainsKey(DragKey)
                ? DataPackageOperation.Move : DataPackageOperation.Copy;
            button.BorderBrush = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["AccentFillColorDefaultBrush"];
        };
        button.DragLeave += (_, _) => button.ClearValue(Control.BorderBrushProperty);
        button.Drop += (_, e) =>
        {
            button.ClearValue(Control.BorderBrushProperty);
            if (e.DataView.Properties.TryGetValue(DragKey, out var key) && key is string itemId && workspace.Model.Items.FirstOrDefault(i => i.Id == itemId) is { } item)
            { WorkspacePlanEditor.Move(workspace.Model, item, desktop, monitorId, zoneIndex); Save(); e.AcceptedOperation = DataPackageOperation.Move; }
            else if (e.DataView.Properties.TryGetValue(WorkspaceAppSearch.NewAppDragKey, out var newKey) &&
                     newKey is string choiceId && SearchPanel.FindChoice(choiceId) is { } choice)
            { AddNewApp(choice, monitorId, zoneIndex); e.AcceptedOperation = DataPackageOperation.Copy; }
        };
        return button;
    }

    private static string Detail(WorkspaceItem item) => item.Kind == ItemKind.Website ? string.Join(", ", item.Urls.Select(u => Uri.TryCreate(u, UriKind.Absolute, out var uri) ? uri.Host : u))
        : item.Path is { Length: > 0 } path ? System.IO.Path.GetFileName(path.TrimEnd('\\'))
        : SquirrelApp.OwnArguments(item.App?.ExePath, item.App?.Arguments) ?? "";

    private void ZoneFlyout(Button anchor, string monitorId, int zoneIndex, IReadOnlyList<WorkspaceItem> items)
    {
        var panel = new StackPanel { Spacing = 8, MaxWidth = 320 };
        var flyout = new Flyout { Content = panel };
        foreach (var item in items)
        {
            panel.Children.Add(Text(item.Name, "BodyStrongTextBlockStyle"));
            panel.Children.Add(Text(Detail(item), "CaptionTextBlockStyle"));
            var minimized = new ToggleSwitch { Header = "Start minimized", IsOn = item.Window!.Show == WindowShow.Minimized };
            minimized.Toggled += (_, _) => { item.Window.Show = minimized.IsOn ? WindowShow.Minimized : WindowShow.Normal; Save(); };
            panel.Children.Add(minimized);
            if (item.Kind == ItemKind.App && !FlowDesk.Core.Restore.ShellLauncher.IsBrowser(item.App?.ExePath))
            {
                var roaming = new ComboBox { Header = "One window across desktops", ItemsSource = new[] { "Auto", "On", "Off" },
                    SelectedIndex = (int)item.OneWindowAcrossDesktops, HorizontalAlignment = HorizontalAlignment.Stretch };
                AutomationProperties.SetName(roaming, "One window across desktops");
                ToolTipService.SetToolTip(roaming, "Use the same window in this app's zones on different desktops. Auto learns when a second launch reuses it.");
                roaming.SelectionChanged += (_, _) => { if (roaming.SelectedIndex >= 0) { item.OneWindowAcrossDesktops = (OneWindowMode)roaming.SelectedIndex; Save(); } };
                panel.Children.Add(roaming);
            }
            AddDetails(panel, item);
            // Keeps the saved position: the app moves to the tray as "Custom position" instead of losing its window.
            panel.Children.Add(Button("Move out of the layout", (_, _) => { WorkspacePlanEditor.Unplace(item); flyout.Hide(); Save(); }));
            panel.Children.Add(Button("Remove", (_, _) => { flyout.Hide(); Remove(item); }));
        }
        var available = workspace!.Model.Items.Where(i => i.Window?.Zone is null).ToList();
        foreach (var item in available)
            panel.Children.Add(Button(item.Name, (_, _) => { WorkspacePlanEditor.PlaceOnTop(workspace.Model, item, desktop, monitorId, zoneIndex); flyout.Hide(); Save(); }));
        panel.Children.Add(Button("Add app", async (_, _) =>
        {
            flyout.Hide();
            try { await PickAppAsync(anchor, monitorId, zoneIndex); }
            catch (Exception ex) { new CrashLog().TryWrite(CrashSource.UiThread, ex); ShowStatus("The app list could not be opened."); }
        }));
        if (items.Count > 0) panel.Children.Add(Text("Some apps use a single window. Adding them again may reuse that window.", "CaptionTextBlockStyle"));
        flyout.Content = new ScrollViewer { Content = panel, MaxHeight = 480, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
        flyout.ShowAt(anchor);
    }

    private void AddDetails(StackPanel panel, WorkspaceItem item)
    {
        if (item.Kind == ItemKind.Website || FlowDesk.Core.Restore.ShellLauncher.IsBrowser(item.App?.ExePath))
        {
            var links = new TextBox { Header = "Links, one per line", Text = string.Join("\n", item.Urls), AcceptsReturn = true, TextWrapping = TextWrapping.Wrap };
            links.LostFocus += (_, _) =>
            {
                if (string.IsNullOrWhiteSpace(links.Text) && item.Kind == ItemKind.App) return;
                if (!LinkValidation.TryParse(links.Text, out var urls)) { ShowStatus("Use complete http or https links, one per line."); return; }
                item.Kind = ItemKind.Website; item.Urls = urls; item.ReopenLastTabs = false; Save();
            };
            panel.Children.Add(links);
        }
        if (BrowserRestoreHelp.IsBrowserItem(item))
        {
            var reopen = new ToggleSwitch
            {
                OnContent = "Reopen my last tabs", OffContent = "Reopen my last tabs",
                IsOn = item.ReopenLastTabs, HorizontalAlignment = HorizontalAlignment.Stretch,
            };
            ToolTipService.SetToolTip(reopen, "Starts the browser with its profile so it restores its own last session.");
            AutomationProperties.SetName(reopen, "Reopen my last browser tabs");
            reopen.Toggled += (_, _) => { item.ReopenLastTabs = reopen.IsOn; Save(); };
            panel.Children.Add(reopen);
        }
        if (item.Kind is ItemKind.Folder or ItemKind.File)
        {
            var path = new TextBox { Header = item.Kind == ItemKind.Folder ? "Folder" : "File", Text = item.Path ?? "" };
            path.LostFocus += (_, _) =>
            {
                if (!(item.Kind == ItemKind.Folder ? System.IO.Directory.Exists(path.Text) : System.IO.File.Exists(path.Text)))
                { ShowStatus("Choose an existing file or folder."); return; }
                item.Path = path.Text; Save();
            };
            panel.Children.Add(path);
        }
        if (item.App is { } app)
        {
            var extra = new StackPanel { Spacing = 8 };
            var args = new TextBox { Header = "Arguments and profile", Text = SquirrelApp.OwnArguments(app.ExePath, app.Arguments) ?? "" };
            args.LostFocus += (_, _) => { app.Arguments = SquirrelApp.WithOwnArguments(app.ExePath, app.Arguments, args.Text); Save(); };
            var folder = new TextBox { Header = "Working folder", Text = app.WorkingDirectory ?? "" };
            folder.LostFocus += (_, _) =>
            {
                if (!string.IsNullOrWhiteSpace(folder.Text) && !System.IO.Directory.Exists(folder.Text)) { ShowStatus("Choose an existing working folder."); return; }
                app.WorkingDirectory = folder.Text; Save();
            };
            extra.Children.Add(args); extra.Children.Add(folder);
            panel.Children.Add(new Expander { Header = "More", Content = extra, HorizontalAlignment = HorizontalAlignment.Stretch });
        }
    }

    private void RenderTray()
    {
        Tray.Children.Clear(); Tray.RowDefinitions.Clear(); Tray.ColumnDefinitions.Clear();
        int cols = Math.Max(1, (int)(Math.Max(240, Monitors.ActualWidth) / 220));
        for (int c = 0; c < cols; c++) Tray.ColumnDefinitions.Add(new());
        var items = workspace!.Model.Items.Where(i => i.Window?.Zone is null).ToList();
        TrayHint.Text = UxDecisions.TrayHint(workspace.Model.Items.Count);
        TrayHint.Visibility = items.Count == 0 ? Visibility.Visible : Visibility.Collapsed;
        for (int n = 0; n < items.Count; n++)
        {
            var item = items[n];
            if (n % cols == 0) Tray.RowDefinitions.Add(new());
            var chip = TrayChip(item);
            Grid.SetColumn(chip, n % cols); Grid.SetRow(chip, n / cols); Tray.Children.Add(chip);
        }
    }

    /// <summary>
    /// One tray entry: the app (drag it onto a zone, or select it for the menu), a "More options" button and
    /// a visible Remove (X) button, so removing never hides behind a click. Remove keeps its Undo bar.
    /// </summary>
    private Grid TrayChip(WorkspaceItem item)
    {
        string label = item.Name + (item.Window is not null ? " · Custom position" : "");
        var chip = new Grid { ColumnSpacing = 4, HorizontalAlignment = HorizontalAlignment.Stretch };
        chip.ColumnDefinitions.Add(new() { Width = new GridLength(1, GridUnitType.Star) });
        chip.ColumnDefinitions.Add(new() { Width = GridLength.Auto });
        chip.ColumnDefinitions.Add(new() { Width = GridLength.Auto });

        var body = Button(label, (s, _) => PickPlacement(item, s as FrameworkElement));
        body.Content = AppLabel(item, label, 16);
        body.HorizontalAlignment = HorizontalAlignment.Stretch; body.HorizontalContentAlignment = HorizontalAlignment.Left;
        body.CanDrag = true;
        body.DragStarting += (_, e) => { e.Data.Properties[DragKey] = item.Id; e.Data.RequestedOperation = DataPackageOperation.Move; };
        EnableButtonDrag(body);
        ToolTipService.SetToolTip(body, item.Window is not null
            ? "Opens where it was saved. Drag it onto a zone to snap it there."
            : "Drag it onto a zone to place it.");
        chip.Children.Add(body);

        var more = IconButton("", $"More options for {item.Name}", (s, _) => PickPlacement(item, s as FrameworkElement));
        Grid.SetColumn(more, 1); chip.Children.Add(more);
        var remove = IconButton("", $"Remove {item.Name}", (_, _) => Remove(item));
        Grid.SetColumn(remove, 2); chip.Children.Add(remove);
        return chip;
    }

    /// <summary>
    /// A Button captures the pointer on press, so CanDrag alone never starts a drag with a mouse (live check
    /// 2026-12-01: zone and tray apps could not be dragged at all). Start it ourselves once the pressed pointer
    /// moves a few pixels; DragStarting still fills the data. Releasing capture also cancels the Click.
    /// </summary>
    private static void EnableButtonDrag(Button button)
    {
        Windows.Foundation.Point? start = null;
        bool dragging = false;
        button.AddHandler(UIElement.PointerPressedEvent, new PointerEventHandler((_, e) =>
        {
            var point = e.GetCurrentPoint(button);
            start = point.Properties.IsLeftButtonPressed ? point.Position : null;
        }), true);
        button.AddHandler(UIElement.PointerMovedEvent, new PointerEventHandler(async (_, e) =>
        {
            if (start is not { } origin || dragging || !button.CanDrag) return;
            var point = e.GetCurrentPoint(button);
            if (!point.Properties.IsLeftButtonPressed) { start = null; return; }
            if (Math.Abs(point.Position.X - origin.X) < 6 && Math.Abs(point.Position.Y - origin.Y) < 6) return;
            start = null; dragging = true;
            button.ReleasePointerCaptures();
            try { await button.StartDragAsync(point); }
            catch (Exception ex) { new CrashLog().TryWrite(CrashSource.UiThread, ex); }
            finally { dragging = false; }
        }), true);
        button.AddHandler(UIElement.PointerReleasedEvent, new PointerEventHandler((_, _) => start = null), true);
        button.AddHandler(UIElement.PointerCaptureLostEvent, new PointerEventHandler((_, _) => { if (!dragging) start = null; }), true);
    }

    private static Button IconButton(string glyph, string name, RoutedEventHandler click)
    {
        var button = new Button
        {
            Content = new FontIcon { Glyph = glyph, FontSize = 14 },
            Width = 36, VerticalAlignment = VerticalAlignment.Stretch, Padding = new Thickness(0),
        };
        button.Click += click;
        AutomationProperties.SetName(button, name);
        ToolTipService.SetToolTip(button, name);
        return button;
    }

    private void PickPlacement(WorkspaceItem item, FrameworkElement? anchor = null)
    {
        var menu = new MenuFlyout();
        var edit = new MenuFlyoutItem { Text = "Change details" };
        edit.Click += async (_, _) => await vm!.Owner.ExecuteAsync(async () =>
        {
            var edited = await vm.Owner.Ui.EditItemAsync(item);
            if (edited is null || workspace is null) return;
            int index = workspace.Model.Items.IndexOf(item);
            if (index < 0) return;
            workspace.Model.Items[index] = edited; workspace.ReloadItems(); Save();
        });
        menu.Items.Add(edit);
        menu.Items.Add(new MenuFlyoutSeparator());
        foreach (var plan in workspace!.Model.Desktops.OrderBy(d => d.Index))
            foreach (var monitor in plan.Monitors.Where(m => m.Preset is not null))
                for (int z = 0; z < ZoneGeometry.Count(monitor.Preset!.Value); z++)
                {
                    int zone = z;
                    var choice = new MenuFlyoutItem { Text = $"Desktop {plan.Index + 1} · {monitor.MonitorName} · Zone {z + 1}" };
                    choice.Click += (_, _) => { WorkspacePlanEditor.Move(workspace.Model, item, plan.Index, monitor.MonitorStableId, zone); Save(); };
                    menu.Items.Add(choice);
                }
        if (menu.Items.Count == 2) ShowStatus("Choose a layout first, then drag this app onto a zone.");
        menu.ShowAt(anchor ?? Tray);
    }

    private void Remove(WorkspaceItem item)
    {
        removedIndex = workspace!.Model.Items.IndexOf(item); removed = item;
        workspace.Model.Items.Remove(item); UndoBar.Message = $"Removed {item.Name}.";
        UndoBar.IsOpen = true; UndoBar.Visibility = Visibility.Visible;
        workspace.ReloadItems(); Save();
    }
    // The close button only sets IsOpen; collapse too so the bar stops reserving StackPanel spacing.
    private void InfoBar_Closed(InfoBar sender, InfoBarClosedEventArgs args) => sender.Visibility = Visibility.Collapsed;
    private void Undo_Click(object sender, RoutedEventArgs e)
    {
        if (removed is null || workspace is null) return;
        workspace.Model.Items.Insert(Math.Min(removedIndex, workspace.Model.Items.Count), removed);
        removed = null; UndoBar.IsOpen = false; UndoBar.Visibility = Visibility.Collapsed; workspace.ReloadItems(); Save();
    }

    private async Task PickAppAsync(Control? invoker = null, string? monitorId = null, int zoneIndex = 0)
    {
        if (vm is null || workspace is null || DialogGuard.IsOpen(XamlRoot)) return;
        var targetWorkspace = workspace;
        try
        {
            var selected = (await vm.Owner.Ui.PickAppsAsync()).FirstOrDefault();
            if (selected is null || workspace != targetWorkspace) return;
            var added = WorkspaceItemFactory.FromItem(selected);
            workspace.Model.Items.Add(added);
            if (monitorId is not null) WorkspacePlanEditor.PlaceOnTop(workspace.Model, added, desktop, monitorId, zoneIndex);
            workspace.ReloadItems(); Save();
        }
        finally { RestoreFocusAfterDialog(invoker); }
    }

    /// <summary>Adds a fresh item from the search panel and optionally places it on the current desktop.</summary>
    private void AddNewApp(AppChoice choice, string? monitorId, int? zoneIndex)
    {
        if (workspace is null) return;
        var added = WorkspaceItemFactory.FromChoice(choice);
        workspace.Model.Items.Add(added);
        if (monitorId is not null && zoneIndex is int zone)
            WorkspacePlanEditor.PlaceOnTop(workspace.Model, added, desktop, monitorId, zone);
        workspace.ReloadItems(); Save();
    }

    private void OnZoneChoiceRequested(AppChoice choice, FrameworkElement anchor)
    {
        if (workspace is null) return;
        var menu = new MenuFlyout();
        foreach (var destination in ZoneChoiceList.Build(workspace.Model, desktop, monitors))
        {
            var item = new MenuFlyoutItem { Text = destination.Label };
            AutomationProperties.SetName(item, destination.Label);
            item.Click += (_, _) =>
            {
                AddNewApp(choice, destination.MonitorStableId, destination.ZoneIndex);
                DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low,
                    () => SearchPanel.FocusChoice(choice.Id));
            };
            menu.Items.Add(item);
        }
        menu.ShowAt(anchor);
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (menu.Items.FirstOrDefault() is Control first) first.Focus(FocusState.Keyboard);
        });
    }

    private void Tray_DragOver(object sender, DragEventArgs e)
    {
        bool existing = e.DataView.Properties.ContainsKey(DragKey);
        if (!existing && !e.DataView.Properties.ContainsKey(WorkspaceAppSearch.NewAppDragKey)) return;
        e.AcceptedOperation = existing ? DataPackageOperation.Move : DataPackageOperation.Copy;
        TrayArea.Background = (Microsoft.UI.Xaml.Media.Brush)Application.Current.Resources["SubtleFillColorSecondaryBrush"];
    }
    private void Tray_DragLeave(object sender, DragEventArgs e) =>
        TrayArea.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
    private void Tray_Drop(object sender, DragEventArgs e)
    {
        TrayArea.Background = new Microsoft.UI.Xaml.Media.SolidColorBrush(Microsoft.UI.Colors.Transparent);
        // A zoned app dragged here leaves the layout but keeps its saved position.
        if (e.DataView.Properties.TryGetValue(DragKey, out var dragged) && dragged is string itemId &&
            workspace?.Model.Items.FirstOrDefault(i => i.Id == itemId) is { Window.Zone: not null } moved)
        {
            WorkspacePlanEditor.Unplace(moved); Save();
            e.AcceptedOperation = DataPackageOperation.Move;
            return;
        }
        if (e.DataView.Properties.TryGetValue(WorkspaceAppSearch.NewAppDragKey, out var key) &&
            key is string choiceId && SearchPanel.FindChoice(choiceId) is { } choice)
        {
            AddNewApp(choice, null, null);
            e.AcceptedOperation = DataPackageOperation.Copy;
            // A drop on this area is easy to do by accident: say what happened and how to undo it.
            ShowStatus($"{choice.Item.Name} was added without a zone. Drag it onto a zone, or select X to remove it.");
        }
    }

    // ContentDialog restores the focus it saw when it opened; a UI Automation click can leave that on the
    // navigation button. Put focus back on the zone or Add app button that asked for the list, also after a
    // render replaced that zone button.
    private void RestoreFocusAfterDialog(Control? invoker)
    {
        if (invoker is null) return;
        var focusState = invoker.FocusState == FocusState.Keyboard ? FocusState.Keyboard : FocusState.Programmatic;
        DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
        {
            if (!IsLoaded || DialogGuard.IsOpen(XamlRoot)) return;
            Control? target = invoker;
            if (!CanFocus(target))
                target = invoker.Tag is ZoneKey key ? FindZoneButton(key) : null;
            if (target is not null && CanFocus(target)) target.Focus(focusState);
        });
    }
    /// <summary>The editor's first useful control: first layout choice, then a zone, then the pager.</summary>
    internal void FocusFirstUseful() => DispatcherQueue.TryEnqueue(Microsoft.UI.Dispatching.DispatcherQueuePriority.Low, () =>
    {
        if (!IsLoaded) return;
        if (firstLayoutChoice is { } layout && CanFocus(layout)) { layout.Focus(FocusState.Keyboard); return; }
        if (FindFirstZoneButton() is { } zone) { zone.Focus(FocusState.Keyboard); return; }
        foreach (var control in new Control[] { Previous, Next, AddDesktop })
            if (CanFocus(control)) { control.Focus(FocusState.Keyboard); return; }
    });
    private Button? FindFirstZoneButton()
    {
        Button? Find(DependencyObject node)
        {
            if (node is Button { Tag: ZoneKey } button) return button;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (Find(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
            return null;
        }
        return Find(Monitors);
    }
    private bool CanFocus(Control control)
    {
        if (!control.IsLoaded || control.XamlRoot != XamlRoot || !control.IsEnabled) return false;
        for (DependencyObject? node = control; node is not null; node = VisualTreeHelper.GetParent(node))
        {
            if (node is UIElement { Visibility: Visibility.Collapsed }) return false;
            if (node is Control { IsEnabled: false }) return false;
            if (ReferenceEquals(node, this)) return true;
        }
        return false;
    }
    private Button? FindZoneButton(ZoneKey key)
    {
        Button? Find(DependencyObject node)
        {
            if (node is Button { Tag: ZoneKey candidate } button && candidate == key) return button;
            for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++)
                if (Find(VisualTreeHelper.GetChild(node, i)) is { } found) return found;
            return null;
        }
        return Find(Monitors);
    }

    private async void AddApp_Click(object sender, RoutedEventArgs e)
    {
        try { await PickAppAsync(sender as Control); }
        catch (Exception ex) { new CrashLog().TryWrite(CrashSource.UiThread, ex); ShowStatus("The app list could not be opened."); }
    }
    private static Grid AppLabel(WorkspaceItem item, string label, double iconSize)
    {
        var row = new Grid { ColumnSpacing = 8 };
        row.ColumnDefinitions.Add(new() { Width = GridLength.Auto }); row.ColumnDefinitions.Add(new());
        var icon = new Grid { Width = iconSize, Height = iconSize, VerticalAlignment = VerticalAlignment.Center };
        var fallback = new FontIcon { Glyph = ItemDisplay.Glyph(item.Kind) };
        var image = new Image { Width = iconSize, Height = iconSize };
        IconSource.SetFallback(image, fallback); IconSource.SetPath(image, item.App?.ExePath ?? item.Path ?? "");
        IconSource.SetAumid(image, item.App?.Aumid ?? "");
        icon.Children.Add(fallback); icon.Children.Add(image); row.Children.Add(icon);
        var text = Text(label); Grid.SetColumn(text, 1); row.Children.Add(text); return row;
    }
    private void Previous_Click(object sender, RoutedEventArgs e) { if (desktop > 0) { desktop--; Render(); } }
    private void Next_Click(object sender, RoutedEventArgs e) { if (desktop + 1 < DesktopCount) { desktop++; Render(); } }
    private void AddDesktop_Click(object sender, RoutedEventArgs e)
    {
        if (workspace is null) return;
        desktop = DesktopCount; workspace.Model.Desktops.Add(new() { Index = desktop }); Save();
    }
    private void Monitors_SizeChanged(object sender, SizeChangedEventArgs e) { if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 1) Render(); }
    private void EditorContent_SizeChanged(object sender, SizeChangedEventArgs e) => ApplyLayout(e.NewSize.Width);
    // Right of the canvas when there is room; below it on a narrow editor. One control, no re-parenting.
    private void ApplyLayout(double width)
    {
        var layout = EditorPanelLayout.ForWidth(width);
        panelLayout = layout;
        EditorContent.ColumnSpacing = layout.PanelBeside ? EditorPanelLayout.Gap : 0;
        EditorContent.RowSpacing = layout.PanelBeside ? 0 : EditorPanelLayout.Gap;
        SearchColumn.Width = new GridLength(layout.PanelBeside ? layout.PanelWidth : 0);
        Grid.SetColumn(SearchPanel, layout.PanelBeside ? 1 : 0);
        Grid.SetRow(SearchPanel, layout.PanelBeside ? 0 : 1);
        Grid.SetColumnSpan(SearchPanel, layout.PanelBeside ? 1 : 2);
        SearchPanel.SetListHeight(layout.AppListHeight);
    }
    private void Editor_KeyDown(object sender, KeyRoutedEventArgs e)
    {
        bool control = (Microsoft.UI.Input.InputKeyboardSource.GetKeyStateForCurrentThread(VirtualKey.Control) & Windows.UI.Core.CoreVirtualKeyStates.Down) != 0;
        if (!control) return;
        if (e.Key == VirtualKey.Left && desktop > 0) { desktop--; Render(); e.Handled = true; }
        if (e.Key == VirtualKey.Right && desktop + 1 < DesktopCount) { desktop++; Render(); e.Handled = true; }
    }
}
