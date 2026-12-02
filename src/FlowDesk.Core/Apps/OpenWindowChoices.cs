using FlowDesk.Core.Capture;
using FlowDesk.Core.Model;
using FlowDesk.Core.Windows;

namespace FlowDesk.Core.Apps;

/// <summary>Which open windows the "Open now" lists offer, and how they are labelled.</summary>
public static class OpenWindowChoices
{
    /// <summary>
    /// Apps with a known program, and File Explorer windows with a readable folder (captured as Folder items,
    /// so a filter on <c>Item.App</c> alone never offered File Explorer). Suspended or unidentified windows
    /// carry a Problem and are left out.
    /// </summary>
    /// <param name="includeFolders">False for pickers that need a program (Focus mode, placement rules, commands).</param>
    public static bool Offerable(CaptureCandidate candidate, bool includeFolders = true) =>
        candidate.Problem is null
        && (candidate.Item.App is not null
            || (includeFolders && candidate.Item is { Kind: ItemKind.Folder, Path.Length: > 0 }));

    /// <summary>"Desktop 3" for a window known to be on another virtual desktop; null on the current one or unknown.</summary>
    public static string? OtherDesktop(WindowInfo window) =>
        window.IsOnCurrentDesktop != false ? null
        : window.DesktopIndex is int index ? $"Desktop {index + 1}" : "another desktop";
}
