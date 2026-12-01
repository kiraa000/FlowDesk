namespace FlowDesk.Core.Apps;

/// <summary>The two app lists the picker and the workspace editor show, captured together.</summary>
public sealed record AppSourceLists(IReadOnlyList<AppChoice> Installed, IReadOnlyList<AppChoice> Open)
{
    public static AppSourceLists Empty { get; } = new([], []);
}

/// <summary>Resolve an already captured tab choice, never mutable UI state or an installed-list fallback.</summary>
public static class AppPickerSources
{
    public static Task<IReadOnlyList<AppChoice>> LoadAsync(string? source,
        Func<Task<IReadOnlyList<AppChoice>>> installed, Func<Task<IReadOnlyList<AppChoice>>> openNow) => source switch
    {
        "installed" => installed(),
        "open" => openNow(),
        _ => throw new InvalidOperationException("Choose an app source.")
    };

    /// <summary>Both sources in parallel for the combined editor panel; providers are the picker's own.</summary>
    public static async Task<AppSourceLists> LoadAllAsync(Func<Task<IReadOnlyList<AppChoice>>> installed,
        Func<Task<IReadOnlyList<AppChoice>>> openNow)
    {
        var installedTask = installed();
        var openTask = openNow();
        await Task.WhenAll(installedTask, openTask);
        return new(await installedTask, await openTask);
    }
}
