namespace FlowDesk.Core.Palette;

public enum PaletteAnswerScrollAction { None, FollowEnd, Change }

/// <summary>One answer-pane scroll decision. <see cref="Offset"/> is the requested vertical offset
/// for <see cref="PaletteAnswerScrollAction.Change"/> and ignored otherwise.</summary>
public readonly record struct PaletteAnswerScrollPlan(PaletteAnswerScrollAction Action, double Offset)
{
    public static readonly PaletteAnswerScrollPlan None = new(PaletteAnswerScrollAction.None, 0);
    public static readonly PaletteAnswerScrollPlan FollowEnd = new(PaletteAnswerScrollAction.FollowEnd, 0);
    public static PaletteAnswerScrollPlan Change(double offset) => new(PaletteAnswerScrollAction.Change, offset);
}

public enum PaletteAnswerScrollPin { Idle, Pending, Reached, Cancelled }

/// <summary>
/// Decides how the answer pane scrolls while a reply is rendered. The first question of a conversation keeps
/// the old behaviour: follow the end only while the reader is already near it. A follow-up pins its own top
/// to the top of the view across several renders: the target is the smaller of the turn's top offset and the
/// current scrollable height, so it chases the bottom only until the reply is tall enough to reach the top,
/// and then never moves again. A reader-driven scroll cancels the pin until the next submission.
/// </summary>
public sealed class PaletteAnswerScrollPolicy
{
    /// <summary>Rounding allowance for a ChangeView that lands a fraction off its target.</summary>
    public const double Tolerance = 1;

    /// <summary>The pin state; exposed so the window can tell a real reader scroll from a settling layout.</summary>
    public PaletteAnswerScrollPin Pin { get; private set; } = PaletteAnswerScrollPin.Idle;
    private int turn = -1;

    /// <summary>Call once for each question/follow-up, before its first render.</summary>
    public void SubmissionStarted()
    {
        Pin = PaletteAnswerScrollPin.Idle;
        turn = -1;
    }

    /// <summary>Call when the reader scrolls the answer themselves (wheel, scrollbar, touch or keys).</summary>
    public void ReaderScrolled()
    {
        if (Pin == PaletteAnswerScrollPin.Pending) Pin = PaletteAnswerScrollPin.Cancelled;
    }

    /// <summary>
    /// One step of the answer scroll. <paramref name="completedTurns"/> is the number of finished turns in the
    /// conversation; the streaming turn is the next answer-thread child, so its index is the same.
    /// <paramref name="turnTop"/> is that child's top inside the scroll content (after layout),
    /// <paramref name="scrollableHeight"/> the current maximum offset and <paramref name="verticalOffset"/> the
    /// view's present offset. A follow-up is done once its top can sit at the view top and does.
    /// </summary>
    public PaletteAnswerScrollPlan Step(int completedTurns, double turnTop, double scrollableHeight, double verticalOffset, bool nearBottom)
    {
        if (completedTurns <= 0) return nearBottom ? PaletteAnswerScrollPlan.FollowEnd : PaletteAnswerScrollPlan.None;
        if (Pin is PaletteAnswerScrollPin.Cancelled or PaletteAnswerScrollPin.Reached) return PaletteAnswerScrollPlan.None;
        if (Pin == PaletteAnswerScrollPin.Idle || turn != completedTurns)
        {
            Pin = PaletteAnswerScrollPin.Pending;
            turn = completedTurns;
        }
        double scrollable = double.IsFinite(scrollableHeight) ? Math.Max(0, scrollableHeight) : 0;
        double top = double.IsFinite(turnTop) ? turnTop : 0;
        // Enough content sits below the turn to bring its top to the view top, and it already is there.
        if (top <= scrollable + Tolerance && Math.Abs(verticalOffset - top) <= Tolerance)
        {
            Pin = PaletteAnswerScrollPin.Reached;
            return PaletteAnswerScrollPlan.None;
        }
        return PaletteAnswerScrollPlan.Change(Math.Clamp(top, 0, scrollable));
    }
}
