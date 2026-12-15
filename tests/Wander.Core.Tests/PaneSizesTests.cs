using Wander.Core.Layout;

namespace Wander.Core.Tests;

public class PaneSizesTests {
    private const double Min = 120;
    private const double Reserve = 240;


    [Fact]
    public void TheSameWindow_GivesThePaneBackExactly() {
        // Seventy per cent of the window is a choice, not an accident.
        Assert.Equal(1348, PaneSizes.Restore(1348, 1925, 1925, Min, Reserve));
    }

    [Fact]
    public void AWindowOnePixelOff_StillCountsAsTheSame() {
        Assert.Equal(748, PaneSizes.Restore(748, 1925, 1924, Min, Reserve));
    }

    [Fact]
    public void AMonitorToALaptop_KeepsTheProportion() {
        // The case this exists for: 748 of 1925 came back as 748 of 1086.
        Assert.Equal(422, PaneSizes.Restore(748, 1925, 1086, Min, Reserve), 0);
    }

    [Fact]
    public void WithoutASavedWindow_ThePaneStaysAndTheListKeepsItsRoom() {
        // A file from before the window size was kept: nothing to scale by.
        Assert.Equal(748, PaneSizes.Restore(748, 0, 1086, Min, Reserve));
        Assert.Equal(1086 - Reserve, PaneSizes.Restore(4000, 0, 1086, Min, Reserve));
        Assert.Equal(Min, PaneSizes.Restore(10, 0, 1086, Min, Reserve));
        // A wide pane on a wide monitor is not cut to the old fixed ceiling.
        Assert.Equal(1000, PaneSizes.Restore(1000, 0, 2560, Min, Reserve));
    }

    [Fact]
    public void WithoutAWindowAtAll_TheFixedCeilingStands() {
        Assert.Equal(PaneSizes.LegacyMax, PaneSizes.Restore(4000, 1925, 0, Min, Reserve));
    }

    [Fact]
    public void TheShareStopsAtTheReserve() {
        // 900 of 1000 is 450 of 500, and 500 has to keep 240 for the list.
        Assert.Equal(260, PaneSizes.Restore(900, 1000, 500, Min, Reserve));
    }

    [Fact]
    public void TheShareStopsAtTheMinimum() {
        Assert.Equal(Min, PaneSizes.Restore(130, 1925, 800, Min, Reserve));
    }

    [Fact]
    public void AWindowTooNarrowForBoth_LeavesThePaneAtItsMinimum() {
        // Reserve wins over min nowhere: the pane cannot go below min, and
        // what is left over is the list's problem, not the rule's.
        Assert.Equal(Min, PaneSizes.Restore(300, 1925, 200, Min, Reserve));
    }

    [Fact]
    public void AGrowingWindow_GivesThePaneItsShare() {
        Assert.Equal(400, PaneSizes.Restore(200, 1000, 2000, Min, Reserve));
    }


    // --- The left column (WINDOW, "Navigation and the tree") ---

    private const double Header = 26;
    private const double Divider = 6;


    public static TheoryData<bool, bool, bool, bool> Combinations() {
        var data = new TheoryData<bool, bool, bool, bool>();
        foreach (bool bookmarks in new[] { true, false }) {
            foreach (bool drives in new[] { true, false }) {
                // (shown, expanded): closed, folded, unfolded.
                foreach (var (shown, expanded) in new[] { (false, false), (true, false), (true, true) }) {
                    data.Add(bookmarks, drives, shown, expanded);
                }
            }
        }

        return data;
    }

    [Theory]
    [MemberData(nameof(Combinations))]
    public void TheColumn_IsFilledToTheBottom_InEveryCombination(bool bookmarks, bool drives, bool pinsShown, bool pinsExpanded) {
        // Every height the column can be, down to one far too small for the
        // saved heights: one panel fills, whatever the rest take, so there
        // is never room left under the last header, and nothing is pushed
        // out past the bottom.
        foreach (double height in new[] { 900.0, 400, 250 }) {
            foreach (double saved in new[] { 120.0, 900 }) {
                var rows = PaneSizes.Column(bookmarks, drives, pinsShown, pinsExpanded,
                    height, Divider, Header, Header, Header, saved);
                var fits = new[] { rows.Bookmarks, rows.Drives, rows.Pins };

                Assert.Single(fits, fit => fit == RowFit.Fill);
                // A divider only between two unfolded panels.
                Assert.Equal(rows.BookmarksDivider, Unfolded(rows.Bookmarks) && Unfolded(rows.Drives));
                Assert.Equal(rows.PinsDivider, Unfolded(rows.Drives) && Unfolded(rows.Pins));

                // The rest leave the filling panel at least its least height.
                int fill = Array.IndexOf(fits, RowFit.Fill);
                double others = Take(rows.Bookmarks, saved, rows.BookmarksMax) + Take(rows.Drives, 0, 0)
                    + Take(rows.Pins, saved, rows.PinsMax)
                    + (rows.BookmarksDivider ? Divider : 0) + (rows.PinsDivider ? Divider : 0);
                double fillMin = fill == 1 ? Header : PaneSizes.PanelMin;
                Assert.True(height - others >= fillMin, $"{height}, saved {saved}: the others take {others}");
            }
        }
    }

    [Fact]
    public void FoldedPins_UnderAFoldedComputer_StandAtTheBottom() {
        // The finding of 2026-12-15: the bookmarks fill, "Computer" and the
        // pins are two headers under them, and nothing caps the bookmarks.
        var rows = PaneSizes.Column(true, false, true, false, 700, Divider, Header, Header, Header, 300);

        Assert.Equal((RowFit.Fill, RowFit.Header, RowFit.Header), (rows.Bookmarks, rows.Drives, rows.Pins));
        Assert.Equal(double.PositiveInfinity, rows.BookmarksMax);
        Assert.False(rows.BookmarksDivider || rows.PinsDivider);
    }

    [Fact]
    public void FoldedPins_CapTheBookmarksByTheirHeader_NotByTheirOldHeight() {
        // The bookmarks at their divider's height, "Computer" filling: the
        // folded pins take their header, measured, whatever they took unfolded.
        var rows = PaneSizes.Column(true, true, true, false, 400, Divider, Header, Header, Header, 300);

        Assert.Equal((RowFit.Fixed, RowFit.Fill, RowFit.Header), (rows.Bookmarks, rows.Drives, rows.Pins));
        Assert.Equal(400 - Divider - Header - Header, rows.BookmarksMax);
    }

    [Fact]
    public void BothFolded_IsNotAState_TheBookmarksComeBack() {
        var rows = PaneSizes.Column(false, false, true, true, 700, Divider, Header, Header, Header, 300);

        Assert.Equal((RowFit.Fill, RowFit.Header, RowFit.Fixed), (rows.Bookmarks, rows.Drives, rows.Pins));
        Assert.Equal(700 - Header - PaneSizes.PanelMin, rows.PinsMax);
    }


    [Fact]
    public void UnfoldedPins_UnderFoldedBookmarks_LeaveRoomForTheirHeader() {
        // The bookmarks' header is in the column too (review 2026-12-15).
        var rows = PaneSizes.Column(false, true, true, true, 400, Divider, Header, Header, Header, 900);

        Assert.Equal(400 - Divider - Header - Header, rows.PinsMax);
    }


    private static bool Unfolded(RowFit fit) => fit is RowFit.Fixed or RowFit.Fill;

    /// <summary>What a row other than the filling one takes, as WPF's grid gives it.</summary>
    private static double Take(RowFit fit, double saved, double max) => fit switch {
        RowFit.Header => Header,
        RowFit.Fixed => Math.Max(PaneSizes.PanelMin, Math.Min(saved, max)),
        _ => 0,
    };
}
