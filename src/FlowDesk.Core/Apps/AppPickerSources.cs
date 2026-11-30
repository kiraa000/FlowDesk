namespace FlowDesk.Core.Apps;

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
}
