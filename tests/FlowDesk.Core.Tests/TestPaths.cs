namespace FlowDesk.Core.Tests;

/// <summary>
/// Root for every disposable test file. Set FLOWDESK_TEST_TEMP to override it; otherwise use the
/// workspace scratch disk when present, then the OS temp folder so the public tests run anywhere.
/// </summary>
internal static class TestPaths
{
    private static readonly string WorkspaceRoot = Path.Combine(@"D:\", "Workspace");

    public static string Root { get; } =
        Environment.GetEnvironmentVariable("FLOWDESK_TEST_TEMP") is { Length: > 0 } custom ? custom
        : Directory.Exists(Path.Combine(WorkspaceRoot, "_tmp")) ? Path.Combine(WorkspaceRoot, "_tmp", "flowdesk-tests")
        : Path.Combine(Path.GetTempPath(), "FlowDesk.Tests");
}
