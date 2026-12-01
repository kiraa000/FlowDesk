namespace FlowDesk.Core.Placement;

/// <summary>Where a matching app's window goes on its chosen monitor (fractions of the WORK area).</summary>
public enum PlacementZone
{
    Full,
    LeftHalf,
    RightHalf,
    TopHalf,
    BottomHalf,
    TopLeftQuarter,
    TopRightQuarter,
    BottomLeftQuarter,
    BottomRightQuarter,
    LeftThird,
    CenterThird,
    RightThird,
}

/// <summary>A persisted rule: this app always opens in this zone on this monitor.</summary>
public sealed class PlacementRule
{
    /// <summary>Stable app identity from <see cref="Model.AppKeys"/>, matched against live windows.</summary>
    public string AppKey { get; set; } = "";
    /// <summary>Executable path at the time the rule was made; used for display and diagnostics only.</summary>
    public string ExePath { get; set; } = "";
    public string DisplayName { get; set; } = "";
    /// <summary>Stable monitor id when the driver provides one; otherwise empty and the index is used.</summary>
    public string MonitorId { get; set; } = "";
    /// <summary>0-based position of the monitor in the current left-to-right order.</summary>
    public int MonitorIndex { get; set; }
    public PlacementZone Zone { get; set; }
    public bool Enabled { get; set; } = true;

    public PlacementRule Clone() => (PlacementRule)MemberwiseClone();
}
