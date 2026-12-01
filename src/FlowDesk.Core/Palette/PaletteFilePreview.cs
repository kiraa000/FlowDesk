namespace FlowDesk.Core.Palette;

/// <summary>
/// Ctrl+Y previews only a real local file result. Folders, missing files and every non-file row
/// stay inert so Space still types in the search box and Enter still opens the selection.
/// </summary>
public static class PaletteFilePreviewRules
{
    public const string Hint = "Ctrl+Y · Preview";

    public static bool CanPreview(CommandKind kind, string? path,
        Func<string, bool> fileExists, Func<string, bool> directoryExists)
    {
        if (kind != CommandKind.File || string.IsNullOrWhiteSpace(path)) return false;
        if (!Path.IsPathFullyQualified(path)) return false;
        // Local drive paths only: a remote or device path may block or ask for credentials.
        if (path.Length < 3 || !char.IsAsciiLetter(path[0]) || path[1] != ':' || path[2] is not ('\\' or '/')) return false;
        return fileExists(path) && !directoryExists(path);
    }

    public static bool ShouldPreview(bool ctrl, bool wasKeyDown, CommandKind kind, string? path,
        Func<string, bool> fileExists, Func<string, bool> directoryExists) =>
        ctrl && !wasKeyDown && CanPreview(kind, path, fileExists, directoryExists);

    /// <summary>
    /// The footer hint for a selected row. File rows are shortened to keep Ctrl+Y visible in the
    /// narrow palette footer; every other row keeps its normal hint.
    /// </summary>
    public static string FooterHint(CommandKind kind, string? path, string current,
        Func<string, bool> fileExists, Func<string, bool> directoryExists) =>
        CanPreview(kind, path, fileExists, directoryExists) ? "Enter · Open   " + Hint : current;
}
