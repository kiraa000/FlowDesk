namespace FlowDesk.Core.Palette;

/// <summary>Short, safe text for a ShellExecute launch failure. 1223 is a cancelled UAC/shell prompt
/// and stays silent; only real launch failures get a message.</summary>
public static class PaletteLaunchRules
{
    public const string NotFound = "That app could not be found. It may have been uninstalled.";
    public const string Failed = "Windows could not open that app.";

    public static string? FailureMessage(int nativeErrorCode) => nativeErrorCode switch
    {
        1223 => null,
        2 or 3 => NotFound,
        _ => Failed
    };
}
