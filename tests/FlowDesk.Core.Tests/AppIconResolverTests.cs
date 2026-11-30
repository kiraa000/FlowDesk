using FlowDesk.Core.Icons;

namespace FlowDesk.Core.Tests;

public sealed class AppIconResolverTests
{
    private sealed class FakeCatalog : IAppIconCatalog
    {
        public Func<string, AppIconIdentity?> FileResult { get; init; } = _ => null;
        public Func<string, IEnumerable<AppIconIdentity>> ShortcutResults { get; init; } = _ => [];
        public Func<string, IEnumerable<AppIconIdentity>> AppPathResults { get; init; } = _ => [];
        public Func<string, AppIconIdentity?> PackagedResult { get; init; } = _ => null;
        public List<string> Calls { get; } = [];

        public AppIconIdentity? File(string path)
        {
            Calls.Add("file:" + path);
            return FileResult(path);
        }

        public IEnumerable<AppIconIdentity> Shortcuts(string exeName)
        {
            Calls.Add("shortcuts:" + exeName);
            return ShortcutResults(exeName);
        }

        public IEnumerable<AppIconIdentity> AppPaths(string exeName)
        {
            Calls.Add("app-paths:" + exeName);
            return AppPathResults(exeName);
        }

        public AppIconIdentity? Packaged(string aumid)
        {
            Calls.Add("packaged:" + aumid);
            return PackagedResult(aumid);
        }
    }

    private static AppIconIdentity Id(string location, string version = "v") => new(location, version);

    [Theory]
    [InlineData(@"\\attacker\share\icon.exe")]
    [InlineData(@"//attacker/share/icon.exe")]
    [InlineData(@"\\?\UNC\attacker\share\icon.exe")]
    [InlineData(@"\\.\pipe\icon")]
    [InlineData(@"\\?\C:\apps\demo.exe")]
    public void Network_and_device_paths_are_never_probed(string path)
    {
        var catalog = new FakeCatalog { FileResult = p => Id(p, "file") };
        var candidates = new AppIconResolver(catalog).Candidates(new AppIconRequest(path)).ToList();

        Assert.DoesNotContain(catalog.Calls, c => c.StartsWith("file:", StringComparison.Ordinal));
        Assert.DoesNotContain(candidates, c => c.Location == path);
        Assert.True(AppIconResolver.IsRemoteOrDevicePath(path));
    }

    [Fact]
    public void Local_drive_and_shell_paths_are_not_remote()
    {
        Assert.False(AppIconResolver.IsRemoteOrDevicePath(@"C:\apps\demo.exe"));
        Assert.False(AppIconResolver.IsRemoteOrDevicePath(@"shell:AppsFolder\Pkg!App"));
        Assert.False(AppIconResolver.IsRemoteOrDevicePath("demo.exe"));
    }

    [Fact]
    public void Candidates_follow_full_path_then_shortcuts_then_app_paths_then_aumid()
    {
        var catalog = new FakeCatalog
        {
            FileResult = _ => Id(@"C:\apps\demo.exe", "file"),
            ShortcutResults = _ => [Id(@"C:\links\first.lnk", "shortcut"), Id(@"C:\links\second.lnk", "shortcut")],
            AppPathResults = _ => [Id(@"C:\app-paths\demo.exe", "app-path")],
            PackagedResult = aumid => Id("shell:AppsFolder\\" + aumid, "package"),
        };
        var resolver = new AppIconResolver(catalog);

        var candidates = resolver.Candidates(
            new AppIconRequest(@"C:\apps\demo.exe", "demo.exe", "Pkg_123!App")).ToList();

        Assert.Equal(
            new[] { @"C:\apps\demo.exe", @"C:\links\first.lnk", @"C:\links\second.lnk", @"C:\app-paths\demo.exe",
                "shell:AppsFolder\\Pkg_123!App" },
            candidates.Select(c => c.Location));
        Assert.Equal(
            new[] { "file:C:\\apps\\demo.exe", "shortcuts:demo.exe", "app-paths:demo.exe", "packaged:Pkg_123!App" },
            catalog.Calls);
    }

    [Fact]
    public void Exe_name_only_shortcut_is_found_without_a_running_process()
    {
        var catalog = new FakeCatalog
        {
            ShortcutResults = name => [Id(@"C:\links\" + name + ".lnk", "shortcut")],
        };
        var resolver = new AppIconResolver(catalog);

        var candidates = resolver.Candidates(new AppIconRequest(ExeName: "standalone.exe")).ToList();

        Assert.Single(candidates);
        Assert.Equal(@"C:\links\standalone.exe.lnk", candidates[0].Location);
        Assert.Equal(new[] { "shortcuts:standalone.exe", "app-paths:standalone.exe" }, catalog.Calls);
    }

    [Fact]
    public void Exe_name_is_derived_from_a_full_path()
    {
        var catalog = new FakeCatalog
        {
            FileResult = _ => null,
            ShortcutResults = name => [Id(@"C:\links\demo.lnk", "shortcut")],
        };
        var resolver = new AppIconResolver(catalog);

        var candidates = resolver.Candidates(new AppIconRequest(Path: @"C:\tools\Demo.exe")).ToList();

        Assert.Equal(@"C:\links\demo.lnk", Assert.Single(candidates).Location);
        Assert.Contains("shortcuts:Demo.exe", catalog.Calls);
        Assert.DoesNotContain(catalog.Calls, call => call == "shortcuts:");
    }

    [Fact]
    public void Missing_full_path_still_continues_to_name_based_candidates()
    {
        var catalog = new FakeCatalog
        {
            FileResult = _ => null,
            ShortcutResults = _ => [Id(@"C:\links\missing.lnk", "shortcut")],
            AppPathResults = _ => [Id(@"C:\app-paths\missing.exe", "app-path")],
        };
        var resolver = new AppIconResolver(catalog);

        var candidates = resolver.Candidates(
            new AppIconRequest(@"C:\gone\missing.exe", "missing.exe")).ToList();

        Assert.Equal(new[] { @"C:\links\missing.lnk", @"C:\app-paths\missing.exe" }, candidates.Select(c => c.Location));
        Assert.Equal("file:C:\\gone\\missing.exe", catalog.Calls[0]);
    }

    [Fact]
    public void Shell_apps_folder_path_is_resolved_as_an_aumid()
    {
        var catalog = new FakeCatalog
        {
            PackagedResult = aumid => Id("shell:AppsFolder\\" + aumid, "package"),
        };
        var resolver = new AppIconResolver(catalog);
        const string aumid = "Microsoft.WindowsCalculator_8wekyb3d8bbwe!App";

        var candidates = resolver.Candidates(
            new AppIconRequest(Path: "shell:AppsFolder\\" + aumid)).ToList();

        Assert.Equal("shell:AppsFolder\\" + aumid, Assert.Single(candidates).Location);
        Assert.Equal(new[] { "packaged:" + aumid }, catalog.Calls);
    }

    [Fact]
    public void Explicit_aumid_is_resolved_even_with_a_full_path_and_exe_name()
    {
        var catalog = new FakeCatalog
        {
            FileResult = _ => Id(@"C:\apps\demo.exe", "file"),
            PackagedResult = aumid => Id("shell:AppsFolder\\" + aumid, "package"),
        };
        var resolver = new AppIconResolver(catalog);

        var candidates = resolver.Candidates(
            new AppIconRequest(@"C:\apps\demo.exe", "demo.exe", "Contoso_9abc!Main")).ToList();

        Assert.Equal(new[] { "C:\\apps\\demo.exe", "shell:AppsFolder\\Contoso_9abc!Main" },
            candidates.Select(c => c.Location));
        Assert.Contains("packaged:Contoso_9abc!Main", catalog.Calls);
    }

    [Fact]
    public void Missing_app_yields_no_candidates_for_the_ui_fallback()
    {
        var catalog = new FakeCatalog();
        var resolver = new AppIconResolver(catalog);

        var candidates = resolver.Candidates(
            new AppIconRequest(@"C:\gone\missing.exe", "missing.exe", "Nope_1!App")).ToList();

        Assert.Empty(candidates);
    }

    [Fact]
    public void Duplicate_locations_are_removed_case_insensitively()
    {
        var catalog = new FakeCatalog
        {
            FileResult = _ => Id(@"C:\Apps\Demo.exe", "file"),
            ShortcutResults = _ => [Id(@"c:\apps\demo.exe", "shortcut"), Id(@"C:\LINKS\demo.lnk", "shortcut")],
            AppPathResults = _ => [Id(@"C:\APPS\DEMO.EXE", "app-path")],
            PackagedResult = aumid => Id("shell:appsFolder\\" + aumid, "package"),
        };
        var resolver = new AppIconResolver(catalog);

        var candidates = resolver.Candidates(new AppIconRequest(
            @"C:\apps\demo.exe", "demo.exe", "Pkg_1!App")).ToList();

        Assert.Equal(
            new[] { @"C:\Apps\Demo.exe", @"C:\LINKS\demo.lnk", "shell:appsFolder\\Pkg_1!App" },
            candidates.Select(c => c.Location));
    }
}
