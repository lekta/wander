namespace Wander.Core.Layout;

/// <summary>What one panel of the left column takes of its height.</summary>
public enum RowFit {
    /// <summary>Closed: the row is empty.</summary>
    None,

    /// <summary>Folded: its header and nothing more.</summary>
    Header,

    /// <summary>Unfolded, at the height its divider was left at.</summary>
    Fixed,

    /// <summary>Unfolded, taking whatever height the others leave.</summary>
    Fill,
}

/// <summary>
/// The three panels of the left column, top to bottom, as
/// <see cref="PaneSizes.Column"/> lays them out: how each row fits, which
/// dividers are up and how tall the two fixed rows may grow before they
/// push the rows under them out of the column.
/// </summary>
public readonly record struct ColumnRows(
    RowFit Bookmarks,
    RowFit Drives,
    RowFit Pins,
    bool BookmarksDivider,
    bool PinsDivider,
    double BookmarksMax,
    double PinsMax);
