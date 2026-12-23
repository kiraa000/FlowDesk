using FlowDesk.App.Services;

namespace FlowDesk.App.Tests;

public sealed class PaletteInstalledAppRefreshTests
{
    private static string Source(params string[] path) => File.ReadAllText(Path.Combine(
        new[] { AppContext.BaseDirectory, "AppSources" }.Concat(path).ToArray()));

    [Fact]
    public async Task Cache_reuses_one_build_until_invalidated()
    {
        int builds = 0;
        var cache = new SingleFlightCache<int>(() => Task.FromResult(++builds));
        Assert.Equal(1, await cache.Get());
        Assert.Equal(1, await cache.Get());
        Assert.Equal(1, builds);
        cache.Invalidate();
        Assert.Equal(2, await cache.Get());
    }

    [Fact]
    public async Task Invalidating_a_replaced_task_does_not_drop_the_newer_build()
    {
        var firstSource = new TaskCompletionSource<int>();
        var secondSource = new TaskCompletionSource<int>();
        int builds = 0;
        var cache = new SingleFlightCache<int>(() => ++builds == 1 ? firstSource.Task : secondSource.Task);
        var first = cache.Get();
        cache.Invalidate();
        var second = cache.Get();
        cache.InvalidateIf(first);
        Assert.Same(second, cache.Get());
        firstSource.SetResult(1); secondSource.SetResult(2);
        Assert.Equal(2, await second);
    }

    [Theory]
    [InlineData(0, false, true)]
    [InlineData(3, true, true)]
    [InlineData(3, false, false)]
    public void Empty_or_early_scan_rebuilds_next_time(int count, bool folderUnavailable, bool expected) =>
        Assert.Equal(expected, PaletteShellIndex.ShouldRebuildAfterRead(count, folderUnavailable));

    [Fact]
    public void Watcher_refresh_invalidates_the_installed_app_cache()
    {
        string index = Source("Services", "PaletteShellIndex.cs");
        string refresh = index.Split("private Task RefreshAppsAsync()", StringSplitOptions.None)[1]
            .Split("private async Task RefreshSafeAsync", StringSplitOptions.None)[0];
        Assert.Contains("installedApps.Invalidate();", refresh);
        Assert.Contains("SingleFlightCache<IReadOnlyList<AppChoice>> installedApps", index);
        Assert.DoesNotContain("Lazy<Task<IReadOnlyList<AppChoice>>>", index);
    }

    [Fact]
    public void Shortcuts_only_scan_marks_the_apps_folder_for_a_retry()
    {
        string source = Source("Services", "ShellInstalledAppSource.cs");
        Assert.Contains("AppsFolderUnavailable = true;", source);
        Assert.Contains("if (count == 0) AppsFolderUnavailable = true;", source);
    }
}
