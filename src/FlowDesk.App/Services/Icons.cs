using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using FlowDesk.Core.Icons;
using Microsoft.UI.Xaml.Controls;
using Microsoft.UI.Xaml.Media;
using Microsoft.UI.Xaml.Media.Imaging;
using Windows.Storage.Streams;

namespace FlowDesk.App.Services;

public static class Icons
{
    private sealed class ImageRequest
    {
        public readonly IconRequestVersion Version = new();
        public AppIconRequest? Identity;
    }
    private static readonly ConditionalWeakTable<Image, ImageRequest> Requests = new();
    private static readonly ConditionalWeakTable<IconSourceElement, ImageRequest> IconElementRequests = new();
    private static readonly Lazy<ShellWorker> Worker = new(() => new());

    public static async Task LoadAsync(Image image, string? path, string? exeName = null, string? aumid = null)
    {
        var state = Requests.GetValue(image, static _ => new ImageRequest());
        var identity = new AppIconRequest(path, exeName, aumid);
        bool unchanged = identity == state.Identity;
        state.Identity = identity;
        long request = state.Version.Begin();
        if (!unchanged) image.Source = null; // Never leave a previous row's artwork visible.
        IconSource.UpdateFallback(image);
        if (string.IsNullOrWhiteSpace(path) && string.IsNullOrWhiteSpace(exeName) && string.IsNullOrWhiteSpace(aumid)) return;
        try
        {
            var bytes = await Worker.Value.Load(identity).WaitAsync(TimeSpan.FromSeconds(10));
            if (!state.Version.IsCurrent(request)) return;
            if (bytes is null)
            { state.Identity = null; image.Source = null; IconSource.UpdateFallback(image); return; }
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
            }
            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            if (state.Version.IsCurrent(request))
            { image.Source = bitmap; IconSource.UpdateFallback(image); }
        }
        catch (Exception)
        {
            if (state.Version.IsCurrent(request))
            {
                state.Identity = null; image.Source = null; IconSource.UpdateFallback(image);
            } // Allow a later binding to retry.
            /* Labelled Fluent fallback remains visible on Shell/decoder failures. */
        }
    }

    // SettingsCard.HeaderIcon takes an IconElement, so the same resolver feeds an IconSourceElement.
    // The per-tool glyph is shown until a real exe icon resolves, and again if it never does.
    public static async Task LoadAsync(IconSourceElement element, string? path, string? exeName = null, string? aumid = null, string? glyph = null)
    {
        var state = IconElementRequests.GetValue(element, static _ => new ImageRequest());
        var identity = new AppIconRequest(path, exeName, aumid);
        bool unchanged = identity == state.Identity;
        bool hasRealIcon = element.IconSource is ImageIconSource;
        state.Identity = identity;
        long request = state.Version.Begin();
        if (!unchanged || !hasRealIcon) element.IconSource = FallbackIcon(glyph);
        if (unchanged && hasRealIcon) return;
        if (string.IsNullOrWhiteSpace(path) && string.IsNullOrWhiteSpace(exeName) && string.IsNullOrWhiteSpace(aumid)) return;
        try
        {
            var bytes = await Worker.Value.Load(identity).WaitAsync(TimeSpan.FromSeconds(10));
            if (!state.Version.IsCurrent(request)) return;
            if (bytes is null)
            { state.Identity = null; element.IconSource = FallbackIcon(glyph); return; }
            using var stream = new InMemoryRandomAccessStream();
            using (var writer = new DataWriter(stream.GetOutputStreamAt(0)))
            {
                writer.WriteBytes(bytes);
                await writer.StoreAsync();
            }
            stream.Seek(0);
            var bitmap = new BitmapImage();
            await bitmap.SetSourceAsync(stream);
            if (state.Version.IsCurrent(request))
            { element.IconSource = new ImageIconSource { ImageSource = bitmap }; }
        }
        catch (Exception)
        {
            if (state.Version.IsCurrent(request)) { state.Identity = null; element.IconSource = FallbackIcon(glyph); }
        }
    }

    private static FontIconSource FallbackIcon(string? glyph) => new()
    {
        Glyph = glyph ?? "",
        FontFamily = new FontFamily("Segoe Fluent Icons"),
        FontSize = 16
    };

    private sealed class ShellWorker
    {
        private readonly BlockingCollection<(AppIconRequest Request, TaskCompletionSource<byte[]?> Completion)> queue = new(512);
        public ShellWorker()
        {
            var thread = new Thread(Run) { IsBackground = true, Name = "FlowDesk app icons" };
            thread.SetApartmentState(ApartmentState.STA);
            thread.Start();
        }
        public Task<byte[]?> Load(AppIconRequest request)
        {
            var completion = new TaskCompletionSource<byte[]?>(TaskCreationOptions.RunContinuationsAsynchronously);
            // A pathological Shell extension may stall; the UI still never waits to enqueue.
            if (!queue.TryAdd((request, completion))) completion.SetResult(null);
            return completion.Task;
        }
        private void Run()
        {
            int initialized = -1;
            try
            {
                initialized = OleInitialize(0);
                Marshal.ThrowExceptionForHR(initialized);
                var resolver = new AppIconResolver(new ShellIconCatalog());
                var cache = new AppIconCache(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "FlowDesk", "cache", "app-icons"), validate: ShellIconRenderer.IsValid);
                while (!queue.IsCompleted)
                {
                    if (!queue.TryTake(out var work, 20)) { Pump(); continue; }
                    var (request, completion) = work;
                    byte[]? result = null;
                    try
                    {
                        foreach (var candidate in resolver.Candidates(request))
                        {
                            result = cache.Get(candidate, () => ShellIconRenderer.Render(candidate.Location));
                            if (result is not null) break;
                        }
                    }
                    catch (Exception) { /* Fail this row, not the shared Shell worker. */ }
                    completion.TrySetResult(result);
                    Pump();
                }
            }
            catch (Exception) { /* Initialization failure must complete pending callers, not strand them. */ }
            finally
            {
                queue.CompleteAdding();
                while (queue.TryTake(out var work)) work.Completion.TrySetResult(null);
                if (initialized >= 0) OleUninitialize();
            }
        }
        private static void Pump()
        {
            while (PeekMessageW(out var message, 0, 0, 0, 1))
            { TranslateMessage(ref message); DispatchMessageW(ref message); }
        }
        [StructLayout(LayoutKind.Sequential)] private struct Message
        { public nint Window; public uint Id; public nuint WParam; public nint LParam; public uint Time; public int X, Y; public uint Private; }
        [DllImport("user32.dll")] private static extern bool PeekMessageW(out Message message, nint window, uint min, uint max, uint remove);
        [DllImport("user32.dll")] private static extern bool TranslateMessage(ref Message message);
        [DllImport("user32.dll")] private static extern nint DispatchMessageW(ref Message message);
        [DllImport("ole32.dll")] private static extern int OleInitialize(nint reserved);
        [DllImport("ole32.dll")] private static extern void OleUninitialize();
    }
}
