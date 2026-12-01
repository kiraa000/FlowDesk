// Onboarding tour: the eight steps and the movement rules, with no WinUI dependency.
// The shell owns the TeachingTip and page navigation; this class only decides where the tour is.
namespace FlowDesk.App.Tour;

/// <summary>The page a tour step needs before its target exists.</summary>
public enum TourPage { Workspaces, Focus, Settings }

/// <summary>
/// One teaching tip step. A null <see cref="TargetId"/> means a centred tip;
/// <see cref="FallbackBody"/> is used when the target is the empty-state button instead.
/// </summary>
public sealed record TourStep(string Id, string Title, string Body, TourPage? Page, string? TargetId,
    string? FallbackBody = null);

/// <summary>
/// Plain C# tour state machine: Start, Next, Back and Skip/Finish. Back stops at the first step,
/// Next finishes on the last step, and both skipping and finishing raise <see cref="Finished"/>.
/// </summary>
public sealed class TourStateMachine
{
    public static IReadOnlyList<TourStep> CreateSteps() =>
    [
        new("welcome", "Welcome to FlowDesk",
            "FlowDesk saves your open apps, files and websites as a workspace and brings them back in one click. " +
            "This short tour shows the main places you will use.", null, null),
        new("new-workspace", "Create a workspace",
            "Start here: create a new workspace. Choose a layout for each monitor, then drag apps onto the zones.",
            TourPage.Workspaces, "NewWorkspace"),
        new("open-workspace", "Open a workspace",
            "Open relaunches the workspace's apps and puts every window back where it was. " +
            "Switch between workspaces as often as you like.", TourPage.Workspaces, "OpenWorkspace",
            "No workspace exists yet. Create a workspace here; Open will bring it back later."),
        new("layouts", "Arrange windows",
            "Choose a layout for each monitor inside a workspace. Arrange open windows applies Full, Halves, Thirds, Main + side or Grid to windows that are open now.",
            TourPage.Workspaces, "ArrangeWindows"),
        new("focus", "Focus sessions",
            "Focus closes distracting apps for 25, 50 or 90 minutes while keeping your allowed apps open.",
            TourPage.Focus, "FocusNav"),
        new("palette", "Command palette",
            "Open the command palette with its shortcut and type to switch windows, find files, run a command or search the web. " +
            "Start with a prefix such as w for windows or f for files; the palette lists the available prefixes.",
            TourPage.Settings, "PaletteOptions"),
        new("quick-look-calm", "Quick Look, hot corners and Calm Windows",
            "Quick Look previews the file selected in File Explorer when you press Space. Hot corners run an action when you rest in a screen corner. " +
            "Calm Windows turns off Windows suggestions you do not want. All three are opt-in; find them in Settings and on the Calm Windows page.",
            TourPage.Settings, "CalmNav"),
        new("settings", "Make it yours",
            "Settings has appearance, startup, the command palette, Quick Look and hot corners, the data folder, and this tour. " +
            "Calm Windows has its own page in the navigation pane. You can replay the tour from Settings at any time.", TourPage.Settings, null),
    ];

    private readonly List<TourStep> steps;

    public TourStateMachine() : this(CreateSteps()) { }

    public TourStateMachine(IReadOnlyList<TourStep> steps)
    {
        ArgumentNullException.ThrowIfNull(steps);
        if (steps.Count == 0) throw new ArgumentException("A tour needs at least one step.", nameof(steps));
        this.steps = [.. steps];
    }

    /// <summary>Raised whenever the current step or the running state changes.</summary>
    public event Action? Changed;

    /// <summary>Raised once when the tour is finished or skipped.</summary>
    public event Action? Finished;

    public IReadOnlyList<TourStep> Steps => steps;
    public int TotalSteps => steps.Count;
    public int StepIndex { get; private set; }
    public int StepNumber => StepIndex + 1;
    public TourStep Current => steps[StepIndex];
    public bool IsRunning { get; private set; }
    public bool IsFirst => StepIndex == 0;
    public bool IsLast => StepIndex == steps.Count - 1;
    public string StepLabel => $"Step {StepNumber} of {TotalSteps}";

    /// <summary>Shows the first step (also restarts a finished or running tour).</summary>
    public void Start()
    {
        StepIndex = 0;
        IsRunning = true;
        Changed?.Invoke();
    }

    public void Next()
    {
        if (!IsRunning) return;
        if (IsLast) Complete();
        else { StepIndex++; Changed?.Invoke(); }
    }

    public void Back()
    {
        if (!IsRunning || IsFirst) return;
        StepIndex--;
        Changed?.Invoke();
    }

    /// <summary>Ends the tour early; the caller persists <c>TourCompleted</c> on <see cref="Finished"/>.</summary>
    public void Skip() => Complete();

    private void Complete()
    {
        if (!IsRunning) return;
        IsRunning = false;
        Changed?.Invoke();
        Finished?.Invoke();
    }
}
