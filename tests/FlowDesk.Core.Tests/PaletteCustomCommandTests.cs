using FlowDesk.Core.Palette;

namespace FlowDesk.Core.Tests;

public sealed class PaletteCustomCommandTests
{
    private static CustomCommandDefinition Url => new("yt", "YouTube", "yt youtube", CustomTargetKind.Url, "https://www.youtube.com/results?search_query={query}");
    [Fact] public async Task TypingOnlyBuildsRowsAndEnterRunsExactlyTheEncodedPlan()
    {
        var settings = new CustomCommandSettings { Entries = [Url] }; int runs = 0; CustomCommandLaunch? executed = null;
        var source = new CustomCommandSource(() => settings, plan => { runs++; executed = plan; return Task.CompletedTask; });
        var row = Assert.Single(source.Query("yt lofi & jazz"));
        Assert.Equal(0, runs); Assert.Contains("lofi%20%26%20jazz", row.Item.Subtitle);
        await row.Item.Actions[0].Run(); Assert.Equal(1, runs); Assert.Equal("https://www.youtube.com/results?search_query=lofi%20%26%20jazz", executed?.Target);
    }
    [Theory] [InlineData("w")] [InlineData("f")] [InlineData("b")] [InlineData("AI")] [InlineData("help")] [InlineData("?")] [InlineData("bad/name")]
    public void BuiltInAndInvalidKeywordsAreRejected(string word) => Assert.NotNull(CustomCommandRules.Validate(Url with { Keywords = word }, []));
    [Fact] public void KeywordsAreUniqueIgnoringCaseButEditingSameIdentityIsAllowed()
    {
        Assert.Null(CustomCommandRules.Validate(Url, [Url]));
        Assert.NotNull(CustomCommandRules.Validate(Url with { Id = "other", Keywords = "YT" }, [Url]));
        Assert.NotNull(CustomCommandRules.Validate(Url with { Keywords = "yt YT" }, []));
    }
    [Fact] public void NameUrlPathAndExistenceValidationAreInlineFriendly()
    {
        Assert.NotNull(CustomCommandRules.Validate(Url with { Name = " " }, []));
        Assert.NotNull(CustomCommandRules.Validate(Url with { Target = "javascript:alert(1)" }, []));
        Assert.NotNull(CustomCommandRules.Validate(Url with { Kind = CustomTargetKind.File, Target = "relative.txt" }, []));
        Assert.NotNull(CustomCommandRules.Validate(Url with { Kind = CustomTargetKind.File, Target = @"D:\missing.txt" }, [], _ => false));
        Assert.NotNull(CustomCommandRules.Validate(Url with { Kind = CustomTargetKind.PowerShellScript, Target = @"D:\script.cmd" }, []));
        Assert.NotNull(CustomCommandRules.Validate(Url with { RunAsAdmin = true }, []));
    }
    [Fact] public void ScriptsAreVisibleNoProfileFileInvocationsWithoutPolicyOverride()
    {
        var script = Url with { Kind = CustomTargetKind.PowerShellScript, Target = @"D:\my scripts\test.ps1", Arguments = "-Name \"{query}\"" };
        var plan = CustomCommandRules.Build(script, "sample");
        Assert.Equal("powershell.exe", plan.Target); Assert.Equal("-NoProfile -File \"D:\\my scripts\\test.ps1\" -Name \"sample\"", plan.Arguments);
        Assert.False(plan.RunAsAdmin); Assert.DoesNotContain("ExecutionPolicy", plan.Arguments);
        Assert.True(CustomCommandRules.Build(script with { RunAsAdmin = true }, "").RunAsAdmin);
    }
    [Fact] public void ProgramArgumentsAreSubstitutedWithoutUrlEncoding()
    {
        var program = Url with { Kind = CustomTargetKind.Program, Target = @"D:\tools\app.exe", Arguments = "--find \"{query}\"" };
        Assert.Equal("--find \"two words\"", CustomCommandRules.Build(program, "two words").Arguments);
    }
    [Fact] public void ProgramAndScriptLaunchUseTheTargetFolderWhenItExists()
    {
        string folder = Environment.SystemDirectory;
        var program = Url with { Kind = CustomTargetKind.Program, Target = Path.Combine(folder, "tool.exe") };
        Assert.Equal(folder, CustomCommandRules.Build(program, "").WorkingDirectory);
        var script = Url with { Kind = CustomTargetKind.PowerShellScript, Target = Path.Combine(folder, "tool.ps1") };
        Assert.Equal(folder, CustomCommandRules.Build(script, "").WorkingDirectory);
    }
    [Fact] public void OtherKindsAndMissingFoldersKeepNoWorkingDirectory()
    {
        string missing = Path.Combine(Environment.SystemDirectory, "flowdesk-missing-" + Guid.NewGuid().ToString("N"));
        Assert.Null(CustomCommandRules.Build(Url with { Kind = CustomTargetKind.Program, Target = Path.Combine(missing, "tool.exe") }, "").WorkingDirectory);
        Assert.Null(CustomCommandRules.Build(Url with { Kind = CustomTargetKind.Folder, Target = Environment.SystemDirectory }, "").WorkingDirectory);
        Assert.Null(CustomCommandRules.Build(Url with { Kind = CustomTargetKind.File, Target = Path.Combine(Environment.SystemDirectory, "notepad.exe") }, "").WorkingDirectory);
        Assert.Null(CustomCommandRules.Build(Url, "").WorkingDirectory);
    }
    [Fact] public void QueryWithSpacesIsOneQuotedArgument()
    {
        var program = Url with { Kind = CustomTargetKind.Program, Target = @"D:\tools\app.exe", Arguments = "--find {query}" };
        string arguments = CustomCommandRules.Build(program, "two words").Arguments;
        Assert.Equal("--find \"two words\"", arguments);
        Assert.Equal(new[] { "--find", "two words" }, SplitWindowsArguments(arguments));
    }
    [Theory] [InlineData("--name \"{query}\"")] [InlineData("--name {query}")]
    public void QueriesWithQuotesAndTrailingBackslashesRoundTrip(string template)
    {
        var program = Url with { Kind = CustomTargetKind.Program, Target = @"D:\tools\app.exe", Arguments = template };
        string query = "a\"b\\";
        string arguments = CustomCommandRules.Build(program, query).Arguments;
        Assert.Equal(new[] { "--name", query }, SplitWindowsArguments(arguments));
    }
    [Fact] public void QueryInsideLongerQuotedArgumentIsNotQuotedAgain()
    {
        var program = Url with { Kind = CustomTargetKind.Program, Target = @"D:\tools\app.exe", Arguments = "--title \"Results for {query}\"" };
        string arguments = CustomCommandRules.Build(program, "two words").Arguments;
        Assert.Equal("--title \"Results for two words\"", arguments);
        Assert.Equal(new[] { "--title", "Results for two words" }, SplitWindowsArguments(arguments));
    }
    [Fact] public void QueryWithAQuoteInsideLongerQuotedArgumentRoundTrips()
    {
        var program = Url with { Kind = CustomTargetKind.Program, Target = @"D:\tools\app.exe", Arguments = "\"prefix {query} suffix\"" };
        string arguments = CustomCommandRules.Build(program, "a\"b\\").Arguments;
        Assert.Equal(new[] { "prefix a\"b\\ suffix" }, SplitWindowsArguments(arguments));
    }
    [Fact] public void EmptyQueryIsOneEmptyArgumentInQuotedAndPlainTemplates()
    {
        var program = Url with { Kind = CustomTargetKind.Program, Target = @"D:\tools\app.exe" };
        Assert.Equal("--name \"\"", CustomCommandRules.Build(program with { Arguments = "--name \"{query}\"" }, "").Arguments);
        Assert.Equal("--find \"\"", CustomCommandRules.Build(program with { Arguments = "--find {query}" }, "").Arguments);
    }
    [Fact] public void SubstitutedQueryIsNeverExpandedAgain()
    {
        var program = Url with { Kind = CustomTargetKind.Program, Target = @"D:\tools\app.exe", Arguments = "--find {query}" };
        Assert.Equal(new[] { "--find", "{query}" }, SplitWindowsArguments(CustomCommandRules.Build(program, "{query}").Arguments));
    }
    [Fact] public void UnknownVersionIsInertAndInvalidEntriesCannotLaunch()
    {
        var settings = new CustomCommandSettings { Version = 2, Entries = [Url] };
        var source = new CustomCommandSource(() => settings, _ => throw new Exception("Must not run"));
        Assert.Empty(source.Query("yt test"));
        settings.Version = 1; settings.Entries = [Url with { Target = "invalid" }]; Assert.Empty(source.Query("yt test"));
    }
    [Theory] [InlineData("word", "\"word\"")] [InlineData("a\"b", "\"a\\\"b\"")] [InlineData("D:\\folder\\", "\"D:\\folder\\\\\"")]
    public void WindowsArgumentQuotePreservesQuotesAndTrailingBackslashes(string input, string expected) => Assert.Equal(expected, CustomCommandRules.Quote(input));

    [Theory]
    [InlineData(@"\\server\share\program.exe")]
    [InlineData(@"\\?\UNC\server\share\program.exe")]
    [InlineData(@"\\?\D:\program.exe")]
    [InlineData("//server/share/program.exe")]
    public void NetworkAndDeviceCommandTargetsAreRejectedWithThePlainReason(string target)
        => Assert.Equal("Network paths are not supported.",
            CustomCommandRules.Validate(Url with { Kind = CustomTargetKind.Program, Target = target }, []));

    // CommandLineToArgvW-shaped splitter: 2n backslashes before a quote mean n slashes and a delimiter,
    // 2n+1 mean n slashes and a literal quote, and doubled trailing slashes stay literal.
    private static string[] SplitWindowsArguments(string line)
    {
        var result = new List<string>(); var current = new System.Text.StringBuilder();
        bool quoted = false, started = false;
        for (int at = 0; at < line.Length;)
        {
            char c = line[at];
            if (!quoted && char.IsWhiteSpace(c))
            {
                if (started) { result.Add(current.ToString()); current.Clear(); started = false; }
                at++; continue;
            }
            started = true;
            if (c == '\\')
            {
                int slashes = 0;
                while (at < line.Length && line[at] == '\\') { slashes++; at++; }
                if (at < line.Length && line[at] == '"')
                {
                    current.Append('\\', slashes / 2);
                    if (slashes % 2 == 1) { current.Append('"'); at++; }
                    else { quoted = !quoted; at++; }
                }
                else current.Append('\\', slashes);
                continue;
            }
            if (c == '"') { quoted = !quoted; at++; continue; }
            current.Append(c); at++;
        }
        if (started) result.Add(current.ToString());
        return result.ToArray();
    }
}
