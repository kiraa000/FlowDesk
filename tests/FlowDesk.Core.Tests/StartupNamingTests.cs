using FlowDesk.Core.Calm;

namespace FlowDesk.Core.Tests;

public sealed class StartupNamingTests
{
    [Theory]
    [InlineData("Mozilla-Firefox-308046B0AF4A39CB", "Mozilla-Firefox")]
    [InlineData("MicrosoftEdgeAutoLaunch_0123456789ABCDEF0123456789ABCDEF", "MicrosoftEdgeAutoLaunch")]
    [InlineData("parsecd.exe - Shortcut.lnk", "parsecd")]
    [InlineData("Daily Notes.lnk", "Daily Notes")]
    [InlineData("HDRToggler.exe", "HDRToggler")]
    public void CleanRemovesInstallerSuffixes(string raw, string expected) =>
        Assert.Equal(expected, StartupNaming.Clean(raw));

    [Fact]
    public void FileDescriptionWinsWhenItIsNotJustTheExeName()
    {
        Assert.Equal("Mozilla Firefox", StartupNaming.Friendly(
            "Mozilla-Firefox-308046B0AF4A39CB", "Mozilla Firefox", "Firefox", @"C:\Apps\firefox.exe"));
        Assert.Equal("Firefox", StartupNaming.Friendly(
            "Mozilla-Firefox-308046B0AF4A39CB", null, "Firefox", @"C:\Apps\firefox.exe"));
    }

    [Fact]
    public void AnExeNameDescriptionFallsThroughToProductThenCleanedName()
    {
        Assert.Equal("HDR Toggler", StartupNaming.Friendly(
            "HDRToggler.exe", "HDRToggler", "HDR Toggler", @"C:\Apps\HDRToggler.exe"));
        Assert.Equal("HDRToggler", StartupNaming.Friendly(
            "HDRToggler.exe", "HDRToggler", "HDRToggler", @"C:\Apps\HDRToggler.exe"));
    }

    [Theory]
    [InlineData("rundll32.exe")]
    [InlineData("cmd.exe")]
    [InlineData("powershell.exe")]
    [InlineData("pwsh.exe")]
    [InlineData("wscript.exe")]
    [InlineData("cscript.exe")]
    [InlineData("mshta.exe")]
    [InlineData("conhost.exe")]
    [InlineData("explorer.exe")]
    [InlineData("javaw.exe")]
    [InlineData("java.exe")]
    [InlineData("python.exe")]
    [InlineData("pythonw.exe")]
    [InlineData("node.exe")]
    public void HostsIgnoreTheirOwnVersionTextAndKeepTheCleanedEntryName(string host)
    {
        string exe = @"C:\Windows\System32\" + host;
        Assert.True(StartupNaming.IsHost(host));
        Assert.True(StartupNaming.IsHost(exe));
        Assert.True(StartupNaming.IsHost(host.ToUpperInvariant()));
        Assert.Equal("My Startup App", StartupNaming.Friendly(
            "My Startup App", "Windows host process", "Microsoft® Windows® Operating System", exe));
    }

    [Theory]
    [InlineData("Microsoft® Windows® Operating System")]
    [InlineData("Microsoft Windows Operating System")]
    [InlineData("Microsoft™ Windows™ Operating System")]
    public void WindowsOperatingSystemProductIsNotAFriendlyName(string product) =>
        Assert.Equal("MyApp", StartupNaming.Friendly("MyApp", null, product, @"C:\Apps\MyApp.exe"));

    [Fact]
    public void OversizedOrControlVersionTextIsIgnored()
    {
        string exactlySixty = new('x', 60);
        string sixtyOne = new('x', 61);
        Assert.Equal(exactlySixty, StartupNaming.Friendly("Raw", exactlySixty, null, @"C:\Apps\app.exe"));
        Assert.Equal("Raw", StartupNaming.Friendly("Raw", sixtyOne, null, @"C:\Apps\app.exe"));
        Assert.Equal("Raw", StartupNaming.Friendly("Raw", "Bad\u0001Name", null, @"C:\Apps\app.exe"));
        Assert.Equal("Raw", StartupNaming.Friendly("Raw", null, sixtyOne, @"C:\Apps\app.exe"));
        Assert.Equal("Raw", StartupNaming.Friendly("Raw", null, "Bad\u0002Product", @"C:\Apps\app.exe"));
    }

    [Theory]
    [InlineData(@"""C:\Users\me\AppData\Local\Discord\Update.exe"" --processStart ""Discord.exe""", "Discord.exe")]
    [InlineData(@"C:\Apps\Update.exe --processStart Discord.exe", "Discord.exe")]
    [InlineData(@"C:\Apps\Update.exe --processStart=""My App.exe""", "My App.exe")]
    [InlineData(@"update.exe --processstart ""My App.exe""", "My App.exe")]
    [InlineData("update.exe --processStart", null)]
    [InlineData("update.exe", null)]
    public void SquirrelProcessStartNamesTheAppExe(string command, string? expected) =>
        Assert.Equal(expected, StartupNaming.SquirrelProcessName(command));

    [Fact]
    public void ASingleStartupFolderPathWithSpacesStaysWhole()
    {
        var token = StartupNaming.CommandToken(@"C:\Users\me\Startup\Daily Notes.lnk");
        Assert.Equal(@"C:\Users\me\Startup\Daily Notes.lnk", token.Path);
        Assert.Equal("Daily Notes", token.Name);
    }

    [Theory]
    [InlineData(@"""%ProgramFiles%\App\app.exe"" --profile ""a b""", true)]
    [InlineData(@"""C:\Apps\My App\tool.exe"" --flag ""a b""", true)]
    [InlineData("relative.exe", false)]
    public void CommandTokenExpandsQuotedAndPlainPaths(string command, bool fullyQualified)
    {
        var token = StartupNaming.CommandToken(command);
        Assert.Equal(fullyQualified, token.Path.Length > 0);
    }
}
