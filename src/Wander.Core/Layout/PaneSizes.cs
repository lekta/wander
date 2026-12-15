namespace Wander.Core.Layout;

/// <summary>
/// How wide (or tall) a side pane comes back at when the window is not the
/// size it was when the pane was last dragged.
///
/// <para>
/// The case this exists for is a laptop after a monitor: a preview pane
/// left at 748 px of a 1925 px window came back at 748 px in a 1086 px
/// window, and the file list got thirty pixels. Rescaling by the width the
/// pane had of the window it was saved from keeps the proportion the user
/// chose; a window that is the size it was gets the pane back exactly, to
/// the pixel, because seventy per cent of the window may well be what they
/// wanted.
/// </para>
/// </summary>
public static class PaneSizes {
    /// <summary>
    /// Upper bound while the window size is not known at all - before the
    /// window is up. Once it is, the bound is the window less the reserve.
    /// </summary>
    public const double LegacyMax = 900;

    /// <summary>The least an unfolded panel of the left column is given.</summary>
    public const double PanelMin = 44;

    /// <summary>Window sizes this close together count as the same size.</summary>
    private const double SameWindow = 1;


    /// <param name="savedPane">The pane size that was persisted.</param>
    /// <param name="savedWindow">Window size at the time it was persisted; 0 when the file predates it.</param>
    /// <param name="currentWindow">Window size now.</param>
    /// <param name="min">Smallest the pane may be.</param>
    /// <param name="reserve">How much of the window has to be left for everything else.</param>
    public static double Restore(double savedPane, double savedWindow, double currentWindow, double min, double reserve) {
        if (currentWindow <= 0) {
            return Clamp(savedPane, min, LegacyMax);
        }
        if (savedWindow <= 0) {
            // A file from before the window size was kept beside the pane:
            // nothing to scale by, so the pane comes back as it was - but
            // never wider than leaves the rest its room. The fixed ceiling
            // that stood here let a 900 px pane into a 1086 px window, and
            // cut a wider one on a monitor that had the room (2026-09-18).
            return Clamp(savedPane, min, Math.Max(min, currentWindow - reserve));
        }
        if (Math.Abs(savedWindow - currentWindow) <= SameWindow) {
            return savedPane;
        }

        return Clamp(savedPane * currentWindow / savedWindow, min, Math.Max(min, currentWindow - reserve));
    }

    /// <summary>
    /// The left column: bookmarks, "Computer", pins, in that order. One
    /// unfolded panel fills - "Computer" when it is unfolded, else the
    /// bookmarks - and a folded one is its header, so folded headers under
    /// the filling panel stand at the bottom of the column (WINDOW,
    /// "Navigation and the tree"). The other unfolded panels keep the height their divider
    /// was left at, capped so the rows under them stay in the column. A
    /// divider is only between two unfolded panels. Bookmarks and
    /// "Computer" are never folded together (2026-10-09); asked for, the
    /// bookmarks come back, as on restore.
    /// </summary>
    /// <param name="height">The column's height.</param>
    /// <param name="divider">One divider's height.</param>
    /// <param name="bookmarksHeader">The bookmarks header's height - what the folded bookmarks take.</param>
    /// <param name="drivesHeader">The "Computer" header's height, the least that panel is given.</param>
    /// <param name="pinsHeader">The pins header's height - what the folded pins take, measured, not the panel's last height.</param>
    /// <param name="pinsHeight">The unfolded pins' height by their divider.</param>
    public static ColumnRows Column(bool bookmarks, bool drives, bool pinsShown, bool pinsExpanded,
        double height, double divider, double bookmarksHeader, double drivesHeader, double pinsHeader, double pinsHeight) {
        bookmarks = bookmarks || !drives;
        RowFit top = !bookmarks ? RowFit.Header : drives ? RowFit.Fixed : RowFit.Fill;
        RowFit middle = drives ? RowFit.Fill : RowFit.Header;
        RowFit pins = !pinsShown ? RowFit.None : pinsExpanded ? RowFit.Fixed : RowFit.Header;
        bool topDivider = bookmarks && drives;
        bool pinsDivider = pins == RowFit.Fixed && drives;
        double dividers = (topDivider ? divider : 0) + (pinsDivider ? divider : 0);

        double pinsMax = pins == RowFit.Fixed
            ? Math.Max(PanelMin, height - dividers - drivesHeader - (top == RowFit.Header ? bookmarksHeader : PanelMin))
            : double.PositiveInfinity;
        double pinsTake = pins switch {
            RowFit.Fixed => Math.Min(pinsHeight, pinsMax),
            RowFit.Header => pinsHeader,
            _ => 0,
        };
        double bookmarksMax = top == RowFit.Fixed
            ? Math.Max(0, height - dividers - drivesHeader - pinsTake)
            : double.PositiveInfinity;

        return new ColumnRows(top, middle, pins, topDivider, pinsDivider, bookmarksMax, pinsMax);
    }


    private static double Clamp(double value, double min, double max) => Math.Max(min, Math.Min(max, value));
}
