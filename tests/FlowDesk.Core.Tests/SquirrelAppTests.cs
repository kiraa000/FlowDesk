using System.Text.Json;
using FlowDesk.Core.Apps;
using FlowDesk.Core.Model;
using FlowDesk.Core.Restore;
using FlowDesk.Core.Storage;

namespace FlowDesk.Core.Tests;

public sealed class SquirrelAppTests
{
    private static readonly string Root = Path.Combine(TestPaths.Root, "squirrel-app");

    private static string Fixture(string appFile = "Discord.exe", string version = "app-1.0.0")
    {
        string root = Path.Combine(Root, "squirrel-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path.Combine(root, version));
        File.WriteAllText(Path.Combine(root, version, appFile), "");
        File.WriteAllText(Path.Combine(root, "Update.exe"), "");
        return root;
    }

    private static WorkspaceItem Item(AppRef app, int desktop, int zone)
    {
        var item = new WorkspaceItem
        {
            Kind = ItemKind.App, Name = "Discord", App = app, OneWindowAcrossDesktops = OneWindowMode.On,
        };
        item.Window = new SavedWindow { Rect = new(0, 0, 100, 100), Zone = new(desktop, "A", ZonePreset.Halves, zone) };
        return item;
    }

    [Fact]
    public void Picker_and_capture_paths_share_one_identity_and_group()
    {
        string root = Fixture();
        try
        {
            string versioned = Path.Combine(root, @"app-1.0.0\Discord.exe");
            string update = Path.Combine(root, "Update.exe");
            var captured = new AppRef { ExePath = versioned, Arguments = "--profile Work" };
            var picked = Assert.Single(AppCatalog.Build([
                new AppShortcut("Discord", update,
                    "--processStart \"Discord.exe\" --process-start-args \"--profile Work\"")])).Item.App!;
            var direct = Assert.Single(AppCatalog.Build([
                new AppShortcut("Discord", versioned, "--profile Work")])).Item.App!;

            Assert.Equal(versioned, picked.ExePath);        // the app exe, not the wrapper
            Assert.Equal("--profile Work", picked.Arguments); // only the app's own flags
            Assert.Equal(captured.Key, picked.Key);
            Assert.Equal(captured.Key, direct.Key);
            // A later Squirrel version folder is the same app.
            Assert.Equal(captured.Key, new AppRef { ExePath = Path.Combine(root, @"app-9.0.0\Discord.exe"),
                Arguments = "--profile Work" }.Key);

            var group = Assert.Single(RoamingWindows.Groups(new Workspace
            {
                Items = [Item(captured, 0, 0), Item(picked, 1, 1)],
            }));
            Assert.Equal(2, group.Count);
        }
        finally { Directory.Delete(root, true); }
    }

    [Theory]
    [InlineData("--profile \"Work Stuff\"")]
    [InlineData(@"C:\dir\")]
    [InlineData("--flag \"a b\" --dir C:\\dir\\")]
    [InlineData("plain")]
    [InlineData("")]
    public void Wrapper_round_trips_the_apps_own_arguments(string own)
    {
        string root = Fixture();
        try
        {
            string versioned = Path.Combine(root, @"app-1.0.0\Discord.exe");
            string update = Path.Combine(root, "Update.exe");
            string wrapper = SquirrelApp.WrapperArguments("Discord.exe", own);

            Assert.Equal(own, SquirrelApp.OwnArguments(update, wrapper));
            var normalized = SquirrelApp.Normalize(new AppRef { ExePath = update, Arguments = wrapper });
            Assert.Equal(versioned, normalized.ExePath);
            Assert.Equal(own.Length == 0 ? null : own, normalized.Arguments);
            Assert.Equal(normalized.Key, new AppRef { ExePath = versioned, Arguments = own }.Key);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Trailing_backslash_is_doubled_before_the_closing_quote()
    {
        // CommandLineToArgvW: a backslash before the closing quote must be doubled or it escapes it.
        Assert.EndsWith("--process-start-args \"C:\\dir\\\\\"", SquirrelApp.WrapperArguments("Discord.exe", @"C:\dir\"));
        Assert.Equal("\"--flag \\\"a b\\\"\"", SquirrelApp.QuoteArgument("--flag \"a b\""));
    }

    [Fact]
    public void Legacy_wrapper_with_a_single_escaped_quote_keeps_the_trailing_backslash()
    {
        string root = Fixture();
        try
        {
            string versioned = Path.Combine(root, @"app-1.0.0\Discord.exe");
            string update = Path.Combine(root, "Update.exe");
            // The 1.4.0 wrapper escaped only quotes: "C:\dir\" closes early.
            const string legacy = "--processStart \"Discord.exe\" --process-start-args \"C:\\dir\\\"";
            var normalized = SquirrelApp.Normalize(new AppRef { ExePath = update, Arguments = legacy });
            Assert.Equal(versioned, normalized.ExePath);
            Assert.Equal(@"C:\dir\", normalized.Arguments);
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void Old_saved_wrapper_rows_load_canonical_and_unresolved_ones_stay_launchable()
    {
        string root = Fixture();
        string folder = Path.Combine(Root, "load-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        try
        {
            string versioned = Path.Combine(root, @"app-1.0.0\Discord.exe");
            string update = Path.Combine(root, "Update.exe");
            const string wrapper = "--processStart \"Discord.exe\" --process-start-args \"--profile Work Stuff\"";
            var data = new FlowDeskData
            {
                Workspaces =
                {
                    new Workspace
                    {
                        Name = "Old",
                        Items =
                        [
                            new WorkspaceItem { Kind = ItemKind.App, Name = "Discord",
                                App = new AppRef { ExePath = update, Arguments = wrapper } },
                            new WorkspaceItem { Kind = ItemKind.App, Name = "Gone",
                                App = new AppRef { ExePath = Path.Combine(root, "removed", "Update.exe"),
                                    Arguments = "--processStart \"Gone.exe\" --process-start-args \"--keep me\"" } },
                        ],
                    },
                },
            };
            var store = new JsonStore(folder);
            File.WriteAllText(store.FilePath, JsonSerializer.Serialize(data, JsonStore.Options));
            var loaded = store.Load(out var recovered);

            Assert.Null(recovered);
            var oldApp = loaded.Workspaces[0].Items[0].App!;
            Assert.Equal(versioned, oldApp.ExePath);
            Assert.Equal("--profile Work Stuff", oldApp.Arguments);
            var missing = loaded.Workspaces[0].Items[1].App!;
            Assert.Equal(Path.Combine(root, "removed", "Update.exe"), missing.ExePath);
            Assert.Equal("--processStart \"Gone.exe\" --process-start-args \"--keep me\"", missing.Arguments);
        }
        finally { Directory.Delete(root, true); Directory.Delete(folder, true); }
    }
}
