namespace FlowDesk.Core.Layout;

/// <summary>
/// Slot math for a MaxWidth page panel inside a scroll viewport. Kept pure so the wide-window
/// centring rule can be tested without a XAML tree.
/// </summary>
public static class PageScrollLayout
{
    public static double SlotWidth(double available, double maxWidth, double leftMargin, double rightMargin)
    {
        if (double.IsNaN(maxWidth) || double.IsInfinity(maxWidth)) return available;
        return Math.Min(available, Math.Max(0, maxWidth) + leftMargin + rightMargin);
    }

    public static double Left(double available, double slot) => Math.Max(0, (available - slot) / 2);
}
