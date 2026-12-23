namespace Settlement.Presentation.Interface;

/// <summary>Which of the big panels are shown.</summary>
public readonly record struct PanelsShown(bool Side, bool Pinned, bool Selection);

/// <summary>
/// Keeps the big panels off each other (stage R12c): a side panel stands at the left edge, the
/// selection at the right one, the pinned panel beside the selection. Pure function.
/// </summary>
public static class PanelLayout
{
    /// <param name="width">Width of the screen in interface pixels.</param>
    /// <param name="side">Width of the open side panel, null = none open; likewise the others.</param>
    /// <param name="sideNewer">The side panel was opened after the present selection was made.</param>
    /// <param name="gap">Room at the edges and between two panels.</param>
    public static PanelsShown Fit(double width, double? side, double? pinned, double? selection, bool sideNewer, double gap)
    {
        bool Fits(params double?[] panels)
        {
            var open = panels.Where(p => p is not null).ToList();
            return open.Sum(p => p!.Value) + gap * (open.Count + 1) <= width;
        }
        // The pinned panel gives way first: it comes back when there is room again.
        if (Fits(side, pinned, selection)) return new(side is not null, pinned is not null, selection is not null);
        if (Fits(side, selection)) return new(side is not null, false, selection is not null);
        // No room for two: the newer one stays, with the pinned panel if that fits.
        return sideNewer
            ? new(true, pinned is not null && Fits(side, pinned), false)
            : new(false, pinned is not null && Fits(pinned, selection), true);
    }
}
