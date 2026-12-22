using System.Reflection;
using FlowDesk.App.Services;
using FlowDesk.Core.Hotkeys;

namespace FlowDesk.App.Tests;

public sealed class DesktopHotkeyLogTests
{
    [Fact]
    public async Task DesktopBindingOutcomeIsLoggedWithForegroundAndDesktopState()
    {
        string directory = Path.Combine(Path.GetTempPath(), "flowdesk-hotkey-log-" + Guid.NewGuid().ToString("N"));
        try
        {
            var windows = DispatchProxy.Create<IWindowOps, DisabledShortcutSettingsTests.NoWindowCalls>();
            using var host = new HotkeyHost(windows, null, null, desktopHotkeyLogDirectory: directory);
            host.HandleBinding(HotkeyCatalog.Find("desktop-switch-2")!);
            string file = Path.Combine(directory, "desktop-hotkeys.log");
            string text = "";
            for (int i = 0; i < 100 && !text.Contains("event=desktop-hotkey", StringComparison.Ordinal); i++)
            {
                await Task.Delay(20);
                if (File.Exists(file)) text = await File.ReadAllTextAsync(file);
            }
            Assert.Contains("event=desktop-hotkey path=native binding=desktop-switch-2", text);
            Assert.Contains("foreground=", text);
            Assert.Contains("desktopsReady=no", text);
            Assert.Contains("desktopsNow=no", text);
            Assert.Contains("outcome=DesktopUnavailable", text);
            Assert.DoesNotContain(Environment.UserName, text);
        }
        finally
        {
            if (Directory.Exists(directory)) Directory.Delete(directory, true);
        }
    }
}
