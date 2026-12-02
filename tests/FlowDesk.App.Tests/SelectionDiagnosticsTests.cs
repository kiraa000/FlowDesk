using System.Globalization;
using FlowDesk.App.Services;
using FlowDesk.Core.Palette;

namespace FlowDesk.App.Tests;

public sealed class SelectionDiagnosticsTests
{
    [Fact]
    public void FormatKeepsOnlyTheStageAndElapsedMilliseconds()
    {
        string line = SelectionDiagnostics.Format(SelectionStage.NativeFocusResolved, 12.6);
        Assert.Equal("NativeFocusResolved 13ms", line);
        Assert.Equal(2, line.Split(' ').Length);
        Assert.DoesNotContain(CultureInfo.CurrentCulture.NumberFormat.NumberDecimalSeparator, line);
    }
    [Fact]
    public void MarkWritesOnlyWithTheOptInVariable()
    {
        Directory.CreateDirectory(TestPaths.Root);
        string path = Path.Combine(TestPaths.Root, "selection-log-" + Guid.NewGuid().ToString("N") + ".log");
        Environment.SetEnvironmentVariable("FLOWDESK_SELECTION_DIAGNOSTICS_LOG", null);
        new SelectionDiagnostics().Mark(SelectionStage.UiaStart);
        Assert.False(File.Exists(path));
        Environment.SetEnvironmentVariable("FLOWDESK_SELECTION_DIAGNOSTICS_LOG", path);
        try
        {
            new SelectionDiagnostics().Mark(SelectionStage.UiaStart);
            string line = Assert.Single(File.ReadAllLines(path));
            Assert.StartsWith("UiaStart ", line, StringComparison.Ordinal);
            Assert.EndsWith("ms", line, StringComparison.Ordinal);
        }
        finally
        {
            Environment.SetEnvironmentVariable("FLOWDESK_SELECTION_DIAGNOSTICS_LOG", null);
            try { File.Delete(path); } catch (IOException) { }
        }
    }
    [Fact]
    public void SameSelectionIgnoresOnlyTheLineEndingDifference()
    {
        Assert.True(SelectionTextRules.Same("first\r\nsecond", "first\nsecond"));
        Assert.False(SelectionTextRules.Same("first\nsecond", "first\nsecond changed"));
        Assert.False(SelectionTextRules.Same("first\nsecond", "First\nsecond"));
    }
}
