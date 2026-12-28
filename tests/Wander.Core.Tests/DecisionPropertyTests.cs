using Wander.Core.FileSystem;
using Wander.Core.Layout;
using Wander.Core.Listing;
using Wander.Core.Tests.Fakes;

namespace Wander.Core.Tests;

/// <summary>
/// The decision machines of Core against generated inputs
/// (<see cref="Trials"/>): not "this case gives that answer" but "whatever
/// comes in, this holds". The example tests next to each class say what
/// the answer is; these say it is never nonsense.
/// </summary>
public class DecisionPropertyTests {
    private const string Folder = @"C:\f";

    private static readonly string[] _extensions = { ".txt", ".jpg", ".CR3", "", ".tar.gz" };


    // --- ListingDiff ---------------------------------------------------

    [Fact]
    public void ListingDiff_ThePlanLandsOnTheIncomingListing() {
        Trials.Run((random, size) => {
            var current = Listing(random, size * 3);
            var incoming = Changed(random, current);

            var plan = ListingDiff.Compute(current, incoming);

            var rows = Replay(current, incoming, plan);
            Assert.Equal(incoming.Select(e => e.FullPath), rows.Select(e => e.FullPath));
            for (int i = 0; i < rows.Count; i++) {
                Assert.True(rows[i].SaysTheSameAs(incoming[i]), $"row {i} '{rows[i].Name}' is stale");
            }
        });
    }

    [Fact]
    public void ListingDiff_TheSameListing_IsNoEdit() {
        Trials.Run((random, size) => {
            var current = Listing(random, size * 3);
            if (current.Count == 0) {
                return;
            }

            var plan = ListingDiff.Compute(current, current.ToList());

            Assert.False(plan.Wholesale);
            Assert.Empty(plan.Edits);
        });
    }

    [Fact]
    public void ListingDiff_ARowThatStays_KeepsItsObject() {
        // What the diff is for: a row nothing happened to is the same
        // object after the replay, so its container and the selection live.
        Trials.Run((random, size) => {
            var current = Listing(random, size * 3);
            var incoming = Changed(random, current, rewrite: false);
            var plan = ListingDiff.Compute(current, incoming);
            if (plan.Wholesale) {
                return;
            }

            var rows = Replay(current, incoming, plan);

            var before = current.ToDictionary(e => e.FullPath, StringComparer.OrdinalIgnoreCase);
            foreach (var row in rows) {
                if (before.TryGetValue(row.FullPath, out var was)) {
                    Assert.Same(was, row);
                }
            }
        });
    }


    // --- EntryComparers --------------------------------------------------

    [Fact]
    public void EntryComparers_AreAnOrder() {
        // List.Sort throws "IComparer.Compare() method returns inconsistent
        // results" on a comparer that is not one - in the listing, on the
        // user's folder.
        Trials.Run((random, size) => {
            var entries = Listing(random, size + 2, sameKeys: true);
            var comparer = EntryComparers.Build(Options(random));

            foreach (var a in entries) {
                Assert.Equal(0, comparer.Compare(a, a));
                foreach (var b in entries) {
                    int ab = Math.Sign(comparer.Compare(a, b));
                    Assert.Equal(-ab, Math.Sign(comparer.Compare(b, a)));
                    foreach (var c in entries) {
                        if (ab <= 0 && comparer.Compare(b, c) <= 0) {
                            Assert.True(comparer.Compare(a, c) <= 0, $"{a.Name} <= {b.Name} <= {c.Name}, and yet {a.Name} > {c.Name}");
                        }
                    }
                }
            }
        }, trials: 60);
    }

    [Fact]
    public void EntryComparers_TheOrderDoesNotDependOnTheOrderGiven() {
        Trials.Run((random, size) => {
            var entries = Listing(random, size * 2, sameKeys: true);
            var options = Options(random);

            var once = EntryComparers.Sort(entries, options);
            var shuffled = EntryComparers.Sort(entries.OrderBy(_ => random.Next()).ToList(), options);

            Assert.Equal(once.Select(e => e.FullPath), shuffled.Select(e => e.FullPath));
            Assert.Equal(once.Select(e => e.FullPath), EntryComparers.Sort(once, options).Select(e => e.FullPath));
            if (options.GroupFoldersFirst) {
                int lastFolder = once.ToList().FindLastIndex(e => e.Kind == EntryKind.Directory);
                int firstFile = once.ToList().FindIndex(e => e.Kind != EntryKind.Directory);
                Assert.True(firstFile < 0 || lastFolder < firstFile, "a folder stands below a file");
            }
        });
    }


    // --- UniqueNames -----------------------------------------------------

    [Fact]
    public void UniqueNames_TheNameGivenIsFree_AndInTheSameFolder() {
        Trials.Run((random, size) => {
            var taken = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            string stem = random.Pick(new[] { "clip", "a.b", "x (2)", "IMG_0001" });
            string extension = random.Pick(_extensions);
            for (int i = 0; i < size; i++) {
                taken.Add(random.Chance(0.3) ? stem + extension : $"{stem} ({random.Next(0, 12)}){extension}");
            }
            string desired = Path.Combine(Folder, stem + extension);

            string given = UniqueNames.Resolve(desired, p => taken.Contains(Path.GetFileName(p)), _ => taken);

            Assert.Equal(Folder, Path.GetDirectoryName(given));
            Assert.DoesNotContain(Path.GetFileName(given), taken);
            if (!taken.Contains(stem + extension)) {
                Assert.Equal(desired, given);
            }
        });
    }


    // --- PathRewrite -----------------------------------------------------

    [Fact]
    public void PathRewrite_ThereAndBack_IsTheSamePath() {
        Trials.Run((random, size) => {
            string oldRoot = @"C:\" + string.Join('\\', Segments(random, 1 + size % 4));
            string newRoot = @"D:\" + string.Join('\\', Segments(random, 1 + random.Next(3)));
            string path = random.Chance(0.2) ? oldRoot : oldRoot + '\\' + string.Join('\\', Segments(random, 1 + random.Next(4)));

            string? moved = PathRewrite.Under(path, random.Chance(0.5) ? oldRoot + '\\' : oldRoot, newRoot);

            Assert.NotNull(moved);
            Assert.Equal(path, PathRewrite.Under(moved, newRoot, oldRoot), ignoreCase: true);
            // A neighbour that only starts with the same letters is not inside.
            Assert.Null(PathRewrite.Under(oldRoot + "-old\\x", oldRoot, newRoot));
        });
    }


    // --- TileLayout ------------------------------------------------------

    [Fact]
    public void TileLayout_WhatShows_IsInTheVisibleRange() {
        Trials.Run((random, size) => {
            var layout = Layout(random, size);
            double offset = layout.Clamp(random.NextDouble() * (layout.ExtentHeight + 50) - 25);

            var (first, last) = layout.VisibleRange(offset);

            Assert.True(first >= 0 && last < layout.ItemCount && first <= last + 1);
            for (int i = 0; i < layout.ItemCount; i++) {
                var cell = layout.CellAt(i);
                if (cell.Bottom > offset && cell.Y < offset + layout.ViewportHeight) {
                    Assert.True(i >= first && i <= last, $"item {i} shows at offset {offset} and is outside {first}..{last}");
                }
            }
        });
    }

    [Fact]
    public void TileLayout_Revealed_IsOnScreenWhole_WhenItFits() {
        Trials.Run((random, size) => {
            var layout = Layout(random, size);
            if (layout.ItemCount == 0) {
                return;
            }
            int index = random.Next(layout.ItemCount);
            double from = layout.Clamp(random.NextDouble() * layout.ExtentHeight);

            double offset = layout.OffsetToReveal(index, from);

            Assert.InRange(offset, 0, layout.MaxVerticalOffset);
            var cell = layout.CellAt(index);
            if (layout.CellHeight <= layout.ViewportHeight) {
                Assert.True(cell.Y >= offset - 1e-6 && cell.Bottom <= offset + layout.ViewportHeight + 1e-6,
                    $"item {index} at {cell.Y}..{cell.Bottom} is cut by {offset}..{offset + layout.ViewportHeight}");
                // Already whole on screen - nothing moves.
                Assert.Equal(offset, layout.OffsetToReveal(index, offset));
            }
        });
    }

    [Fact(Skip = "Found 2026-12-28, waits for a decision: a tile taller than the viewport is revealed by its top, then by its bottom, then by its top - OffsetToReveal never settles")]
    public void TileLayout_Revealed_StaysPut_WhenTheTileIsTallerThanTheViewport() {
        var layout = new TileLayout(viewportWidth: 300, viewportHeight: 100, cellWidth: 100, cellHeight: 250, itemCount: 30);

        double once = layout.OffsetToReveal(7, 0);

        Assert.Equal(once, layout.OffsetToReveal(7, once));
    }

    [Fact]
    public void TileLayout_TheAnchorHeld_StillShows_AfterAReflow() {
        Trials.Run((random, size) => {
            var before = Layout(random, size);
            if (before.ItemCount == 0 || before.ViewportHeight < 1) {
                return;
            }
            double offset = before.Clamp(random.NextDouble() * before.ExtentHeight);
            if (before.AnchorAt(offset, keyboard: -1, selected: Array.Empty<int>()) is not { } anchor) {
                return;
            }
            // Another width, the same items: the columns reflow.
            var after = new TileLayout(
                before.ViewportWidth * (0.5 + random.NextDouble()), before.ViewportHeight, before.CellWidth, before.CellHeight, before.ItemCount);

            double held = after.Hold(anchor);

            Assert.InRange(held, 0, after.MaxVerticalOffset);
            var cell = after.CellAt(anchor.Index);
            Assert.True(cell.Bottom > held - 1e-6 && cell.Y < held + after.ViewportHeight + 1e-6,
                $"the anchor {anchor.Index} left the screen: cell {cell.Y}..{cell.Bottom}, offset {held}");
        });
    }


    // --- Generators ------------------------------------------------------

    private static FileSystemEntry Entry(string name, bool folder, long size, int day) {
        return new FileSystemEntry(
            name, Path.Combine(Folder, name), folder ? EntryKind.Directory : EntryKind.File, folder ? null : size,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc).AddDays(day), false, false, false, false);
    }

    /// <summary>Up to <paramref name="count"/> rows with names of their own; <paramref name="sameKeys"/> makes sizes and dates collide.</summary>
    private static List<FileSystemEntry> Listing(Random random, int count, bool sameKeys = false) {
        var rows = new List<FileSystemEntry>();
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        int spread = sameKeys ? 3 : 1000;
        for (int i = 0; i < count; i++) {
            bool folder = random.Chance(0.2);
            string name = $"{(char)('a' + random.Next(6))}{random.Next(count * 2)}{(folder ? "" : random.Pick(_extensions))}";
            if (names.Add(name)) {
                rows.Add(Entry(name, folder, random.Next(spread), random.Next(spread)));
            }
        }

        return rows;
    }

    /// <summary>The listing after something happened to the folder: rows gone, new ones, some moved, some rewritten.</summary>
    private static List<FileSystemEntry> Changed(Random random, List<FileSystemEntry> current, bool rewrite = true) {
        var incoming = new List<FileSystemEntry>();
        foreach (var row in current) {
            if (random.Chance(0.15)) {
                continue;
            }
            incoming.Add(rewrite && random.Chance(0.15) ? row with { Size = (row.Size ?? 0) + 1 } : row);
        }
        int arrivals = random.Next(4);
        for (int i = 0; i < arrivals; i++) {
            incoming.Insert(random.Next(incoming.Count + 1), Entry($"new{i}-{random.Next(1000)}.txt", false, 1, 1));
        }
        int moves = random.Next(3);
        for (int i = 0; i < moves && incoming.Count > 1; i++) {
            var row = incoming[random.Next(incoming.Count)];
            incoming.Remove(row);
            incoming.Insert(random.Next(incoming.Count + 1), row);
        }
        if (random.Chance(0.05)) {
            incoming.Reverse();
        }

        return incoming;
    }

    /// <summary>The plan replayed as the view model replays it.</summary>
    private static List<FileSystemEntry> Replay(
        IReadOnlyList<FileSystemEntry> current, IReadOnlyList<FileSystemEntry> incoming, ListingDiffPlan plan) {
        if (plan.Wholesale) {
            return new List<FileSystemEntry>(incoming);
        }

        var rows = new List<FileSystemEntry>(current);
        foreach (var edit in plan.Edits) {
            switch (edit.Kind) {
                case ListingEditKind.RemoveAt:
                    rows.RemoveAt(edit.Index);
                    break;
                case ListingEditKind.Insert:
                    rows.Insert(edit.Index, edit.Entry!);
                    break;
                case ListingEditKind.Move:
                    var moved = rows[edit.Index];
                    rows.RemoveAt(edit.Index);
                    rows.Insert(edit.ToIndex, moved);
                    break;
                case ListingEditKind.Replace:
                    rows[edit.Index] = edit.Entry!;
                    break;
            }
        }

        return rows;
    }

    private static SortOptions Options(Random random) {
        return new SortOptions(random.Pick(Enum.GetValues<SortKey>()), random.Chance(0.5), random.Chance(0.5));
    }

    private static IEnumerable<string> Segments(Random random, int count) {
        for (int i = 0; i < count; i++) {
            yield return random.Pick(new[] { "photos", "Photos 2026", "a", "x.y", "raw" }) + random.Next(3);
        }
    }

    private static TileLayout Layout(Random random, int size) {
        return new TileLayout(
            viewportWidth: random.Next(0, 1600), viewportHeight: random.Next(0, 900),
            cellWidth: 40 + random.Next(300), cellHeight: 40 + random.Next(300), itemCount: random.Next(size * 12));
    }
}
