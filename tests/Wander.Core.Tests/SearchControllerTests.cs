using Wander.Core.Actions;
using Wander.Core.Companions;
using Wander.Core.FileSystem;
using Wander.Core.Listing;
using Wander.Core.Search;

namespace Wander.Core.Tests;

public class SearchControllerTests {
    // --- Test fixture entries ----------------------------------------
    // Mixed-case names so the case-insensitive contract gets exercised.
    private static FileSystemEntry Entry(string name) {
        return new FileSystemEntry(
            Name: name,
            FullPath: @"C:\folder\" + name,
            Kind: EntryKind.File,
            Size: 0,
            ModifiedUtc: DateTime.MinValue,
            IsHidden: false,
            IsReadOnly: false,
            IsSystem: false,
            LinksToDirectory: false);
    }

    private static readonly FileSystemEntry _apple = Entry("apple.txt");
    private static readonly FileSystemEntry _banana = Entry("BANANA.txt");
    private static readonly FileSystemEntry _pineapple = Entry("Pineapple.txt");
    private static readonly FileSystemEntry _pear = Entry("pear.md");


    /// <summary>
    /// Subscribe and await the next <c>FilteredChanged</c> emission. Times
    /// out to keep a misbehaving controller from hanging the test runner.
    /// </summary>
    private static async Task<IReadOnlyList<FileSystemEntry>> WaitForNextFilteredAsync(SearchController sc, TimeSpan? timeout = null) {
        return (await WaitForNextPassAsync(sc, timeout)).Rows;
    }

    /// <summary>The next emission with its flag: is it the first since the list was rearranged.</summary>
    private static async Task<(IReadOnlyList<FileSystemEntry> Rows, bool Rearranged)> WaitForNextPassAsync(SearchController sc, TimeSpan? timeout = null) {
        var tcs = new TaskCompletionSource<(IReadOnlyList<FileSystemEntry>, bool)>(TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(IReadOnlyList<FileSystemEntry> result, bool rearranged) {
            sc.FilteredChanged -= Handler;
            tcs.TrySetResult((result, rearranged));
        }
        sc.FilteredChanged += Handler;
        var winner = await Task.WhenAny(tcs.Task, Task.Delay(timeout ?? TimeSpan.FromSeconds(2)));
        if (winner != tcs.Task) {
            sc.FilteredChanged -= Handler;
            throw new TimeoutException("FilteredChanged did not fire in time");
        }
        return await tcs.Task;
    }


    // --- Basic projection --------------------------------------------

    /// <summary>
    /// No rows to filter: published before <c>SetSource</c> returns, with a
    /// filter set too. A listing that failed clears the source and then
    /// says why in the status line - a pass that landed later counted its
    /// empty list over the error.
    /// </summary>
    [Fact]
    public void AnEmptySource_IsPublishedAtOnce_UnderAFilterToo() {
        var sc = new SearchController();
        sc.Reset(RatingFilter.None.PickRank(3));
        IReadOnlyList<FileSystemEntry>? published = null;
        sc.FilteredChanged += (rows, _) => published = rows;

        sc.SetSource(Array.Empty<FileSystemEntry>());

        Assert.NotNull(published);
        Assert.Empty(published);
    }

    [Fact]
    public async Task AListenerThatThrows_IsReportedAtOnce() {
        // A panel failing inside its change notification: the pass is
        // fire-and-forget, and the owner has to hear of it now, not from
        // the finaliser minutes later.
        var sc = new SearchController();
        var reported = new TaskCompletionSource<Exception>(TaskCreationOptions.RunContinuationsAsynchronously);
        sc.FilteredChanged += (_, _) => throw new InvalidOperationException("panel");
        sc.PublishFailed += ex => reported.TrySetResult(ex);

        sc.SetSource(new[] { _apple });

        var winner = await Task.WhenAny(reported.Task, Task.Delay(TimeSpan.FromSeconds(2)));
        Assert.Same(reported.Task, winner);
        Assert.Equal("panel", (await reported.Task).Message);
    }

    [Fact]
    public async Task SetSource_EmptyQuery_PublishesEverything() {
        var sc = new SearchController();
        var next = WaitForNextFilteredAsync(sc);

        sc.SetSource(new[] { _apple, _banana, _pineapple });

        var result = await next;
        Assert.Equal(new[] { _apple, _banana, _pineapple }, result);
    }

    [Fact]
    public async Task Query_FiltersByCaseInsensitiveContains() {
        var sc = new SearchController();
        sc.SetSource(new[] { _apple, _banana, _pineapple, _pear });

        var next = WaitForNextFilteredAsync(sc);
        sc.Query = "apple";

        var result = await next;
        Assert.Equal(new[] { _apple, _pineapple }, result);
    }

    [Fact]
    public async Task Query_NoMatches_PublishesEmptyList() {
        var sc = new SearchController();
        sc.SetSource(new[] { _apple, _banana });

        var next = WaitForNextFilteredAsync(sc);
        sc.Query = "xyz";

        var result = await next;
        Assert.Empty(result);
    }

    [Fact]
    public async Task ClearingQuery_RepublishesEverything() {
        var sc = new SearchController();
        // Subscribe BEFORE SetSource so the synchronous empty-query push
        // can't slip past us into the void.
        var initial = WaitForNextFilteredAsync(sc);
        sc.SetSource(new[] { _apple, _banana });
        await initial;

        var withFilter = WaitForNextFilteredAsync(sc);
        sc.Query = "apple";
        await withFilter;

        var cleared = WaitForNextFilteredAsync(sc);
        sc.Query = "";
        var result = await cleared;
        Assert.Equal(new[] { _apple, _banana }, result);
    }


    // --- Type ----------------------------------------------------------

    [Fact]
    public async Task Filter_NameAndType_BothApply_FoldersAreNotOfAType() {
        var photo = Entry("apple.jpg");
        var folder = Entry("apple.png") with { Kind = EntryKind.Directory };
        var sc = new SearchController();
        sc.SetSource(new[] { _apple, photo, Entry("pear.png"), folder });

        var next = WaitForNextFilteredAsync(sc);
        sc.Filter("apple", TypeFilter.Of(FileTypeGroup.Images));

        Assert.Equal(new[] { photo }, await next);
        Assert.True(sc.HasQuery);
    }


    [Fact]
    public async Task Filter_NameToType_DoesNotFlashTheWholeFolder() {
        // Set one after the other, clearing the name first published the
        // folder unfiltered on the spot, and the type's pass replaced it a
        // moment later.
        var photo = Entry("pear.jpg");
        var sc = new SearchController();
        var initial = WaitForNextFilteredAsync(sc);
        sc.SetSource(new[] { _apple, photo });
        await initial;
        var named = WaitForNextFilteredAsync(sc);
        sc.Query = "apple";
        await named;

        var next = WaitForNextFilteredAsync(sc);
        sc.Filter("", TypeFilter.Of(FileTypeGroup.Images));

        Assert.Equal(new[] { photo }, await next);
    }


    [Fact]
    public void Reset_DropsTheType() {
        var sc = new SearchController();
        sc.Filter("", TypeFilter.Of(FileTypeGroup.Images));
        Assert.True(sc.HasQuery);

        sc.Reset();

        Assert.Same(TypeFilter.None, sc.Type);
        Assert.False(sc.HasQuery);
    }


    // --- HasQuery / PropertyChanged ----------------------------------

    [Fact]
    public void HasQuery_FlipsWithQuery() {
        var sc = new SearchController();
        Assert.False(sc.HasQuery);

        sc.Query = "x";
        Assert.True(sc.HasQuery);

        sc.Query = "";
        Assert.False(sc.HasQuery);
    }

    [Fact]
    public void Query_Setter_RaisesPropertyChanged() {
        var sc = new SearchController();
        var changes = new List<string?>();
        sc.PropertyChanged += (_, e) => changes.Add(e.PropertyName);

        sc.Query = "x";

        Assert.Contains(nameof(SearchController.Query), changes);
        Assert.Contains(nameof(SearchController.HasQuery), changes);
    }

    [Fact]
    public void Query_SameValue_DoesNotRaisePropertyChanged() {
        var sc = new SearchController();
        sc.Query = "x";
        int fired = 0;
        sc.PropertyChanged += (_, _) => fired++;

        sc.Query = "x";

        Assert.Equal(0, fired);
    }

    [Fact]
    public void Query_NullValue_NormalisedToEmpty() {
        var sc = new SearchController();
        sc.Query = null!;
        Assert.Equal("", sc.Query);
        Assert.False(sc.HasQuery);
    }


    // --- Reset --------------------------------------------------------

    [Fact]
    public async Task Reset_ClearsQuery_WithoutFiringFilteredAgain() {
        var sc = new SearchController();
        sc.SetSource(new[] { _apple });
        // Let the "apple" pass land before counting: subscribing while it is
        // still in flight measured the race, not Reset. Under load it drained
        // first and the test went green; run alone it always fired once.
        var settled = WaitForNextFilteredAsync(sc);
        sc.Query = "apple";
        await settled;

        int filteredFires = 0;
        sc.FilteredChanged += (_, _) => filteredFires++;

        sc.Reset();

        Assert.Equal("", sc.Query);
        Assert.False(sc.HasQuery);
        // Reset is the "folder is about to change, don't fire" path —
        // it cancels in-flight work and does NOT publish a new projection.
        Assert.Equal(0, filteredFires);
    }

    [Fact]
    public void Reset_OnAlreadyEmptyQuery_IsIdempotent() {
        var sc = new SearchController();
        var ex = Record.Exception(() => sc.Reset());
        Assert.Null(ex);
        Assert.Equal("", sc.Query);
    }


    // --- Source rotation ---------------------------------------------

    [Fact]
    public async Task SetSource_WithActiveQuery_RefiltersAgainstNewSource() {
        var sc = new SearchController();
        sc.SetSource(new[] { _apple, _banana });
        // The query setter races the SetSource above on the thread pool;
        // wait for the "apple" filter to settle before we rotate the source.
        var firstApple = WaitForNextFilteredAsync(sc);
        sc.Query = "apple";
        await firstApple;

        // Now hand in a new source; the active query reapplies.
        var next = WaitForNextFilteredAsync(sc);
        sc.SetSource(new[] { _pineapple, _pear });
        var result = await next;

        Assert.Equal(new[] { _pineapple }, result);
    }

    [Fact]
    public async Task RapidQueryChanges_OnlyLatestSurvives() {
        // A common keystroke race: type quickly, expect the final filter to
        // win. Earlier filters may be cancelled silently.
        var sc = new SearchController();
        var initial = WaitForNextFilteredAsync(sc);
        sc.SetSource(new[] { _apple, _banana, _pineapple, _pear });
        await initial;

        var lastResults = new List<IReadOnlyList<FileSystemEntry>>();
        sc.FilteredChanged += (r, _) => lastResults.Add(r);

        sc.Query = "a";
        sc.Query = "ap";
        sc.Query = "app";
        sc.Query = "appl";
        sc.Query = "apple";

        // Wait for the queue to drain; 500ms is way more than enough for
        // pure in-memory filtering on 4 items.
        await Task.Delay(500);

        // We never demand that exactly one fired, but the LAST one observed
        // must be the "apple" projection.
        Assert.NotEmpty(lastResults);
        var final = lastResults.Last();
        Assert.Equal(new[] { _apple, _pineapple }, final);
    }


    // --- Rating filter ------------------------------------------------

    private static FileSystemEntry Photo(string name, int? rank = null, int? color = null, EntryKind kind = EntryKind.File) {
        return new FileSystemEntry(
            Name: name,
            FullPath: @"C:\folder\" + name,
            Kind: kind,
            Size: 0,
            ModifiedUtc: DateTime.MinValue,
            IsHidden: false,
            IsReadOnly: false,
            IsSystem: false,
            LinksToDirectory: false,
            Rating: rank is null && color is null ? null : new SidecarRating(rank, color));
    }


    [Fact]
    public async Task RatingFilter_KeepsTheRankPicked() {
        var keep = Photo("keep.jpg", rank: 3);
        var drop = Photo("drop.jpg", rank: 1);
        var above = Photo("above.jpg", rank: 4);
        var unrated = Photo("unrated.jpg");
        var sc = new SearchController();
        sc.SetSource(new[] { keep, drop, above, unrated });

        var next = WaitForNextFilteredAsync(sc);
        sc.RatingFilter = RatingFilter.None.PickRank(3);

        Assert.Equal(new[] { keep }, await next);
    }

    [Fact]
    public async Task RatingFilter_KeepsFoldersRegardless() {
        // Hiding the way back out of a folder of three-star photos is not
        // what "show me three stars" asked for.
        var folder = Photo("selects", kind: EntryKind.Directory);
        var photo = Photo("a.jpg", rank: 1);
        var sc = new SearchController();
        sc.SetSource(new[] { folder, photo });

        var next = WaitForNextFilteredAsync(sc);
        sc.RatingFilter = RatingFilter.None.PickRank(3);

        Assert.Equal(new[] { folder }, await next);
    }

    [Fact]
    public async Task RatingFilter_AndTheNameFilter_BothApply() {
        var match = Photo("beach-1.jpg", rank: 5);
        var wrongName = Photo("forest-1.jpg", rank: 5);
        var wrongRank = Photo("beach-2.jpg", rank: 1);
        var sc = new SearchController();
        sc.SetSource(new[] { match, wrongName, wrongRank });
        sc.Query = "beach";

        var next = WaitForNextFilteredAsync(sc);
        sc.RatingFilter = RatingFilter.None.PickRank(5);

        Assert.Equal(new[] { match }, await next);
    }

    [Fact]
    public async Task RatingFilter_ClearedBackToNone_PublishesEverythingAgain() {
        var sc = new SearchController();
        sc.SetSource(new[] { Photo("a.jpg", rank: 5), Photo("b.jpg") });
        sc.RatingFilter = RatingFilter.None.PickRank(3);

        var next = WaitForNextFilteredAsync(sc);
        sc.RatingFilter = RatingFilter.None;

        Assert.Equal(2, (await next).Count);
        Assert.False(sc.HasRatingFilter);
    }

    [Fact]
    public async Task PinsOnly_KeepsThePinnedFilesAndFolders_Only() {
        var pinned = Photo("pinned.jpg") with { IsPinned = true };
        var plain = Photo("plain.jpg");
        var folder = Photo("selects", kind: EntryKind.Directory);
        var pinnedFolder = Photo("keep", kind: EntryKind.Directory) with { IsPinned = true };
        var sc = new SearchController();
        sc.SetSource(new[] { folder, pinnedFolder, pinned, plain });

        var next = WaitForNextFilteredAsync(sc);
        sc.RatingFilter = RatingFilter.None.TogglePins();

        Assert.Equal(new[] { pinnedFolder, pinned }, await next);
    }

    [Fact]
    public async Task PinsOnlyWithStars_BothApply() {
        var both = Photo("both.jpg", rank: 4) with { IsPinned = true };
        var starsOnly = Photo("stars.jpg", rank: 4);
        var pinOnly = Photo("pin.jpg", rank: 1) with { IsPinned = true };
        var sc = new SearchController();
        sc.SetSource(new[] { both, starsOnly, pinOnly });

        var next = WaitForNextFilteredAsync(sc);
        sc.RatingFilter = RatingFilter.None.PickRank(4).TogglePins();

        Assert.Equal(new[] { both }, await next);
    }

    [Fact]
    public async Task PinsOnly_APinTakenOff_TheRowDropsOut() {
        var a = Photo("a.jpg") with { IsPinned = true };
        var b = Photo("b.jpg") with { IsPinned = true };
        var sc = new SearchController();
        sc.SetSource(new[] { a, b });
        var first = WaitForNextFilteredAsync(sc);
        sc.RatingFilter = RatingFilter.None.TogglePins();
        await first;

        var next = WaitForNextFilteredAsync(sc);
        sc.Replace(new[] { a with { IsPinned = false } });

        Assert.Equal(new[] { b }, await next);
    }

    [Fact]
    public async Task APinSet_WithoutTheFilter_IsAReplacedRowOnly() {
        var a = Photo("a.jpg");
        var sc = new SearchController();
        sc.SetSource(new[] { a, Photo("b.jpg") });

        var changed = await WaitForItemsChangedAsync(sc, () => sc.Replace(new[] { a with { IsPinned = true } }));

        Assert.True(Assert.Single(changed).IsPinned);
    }

    [Fact]
    public void Reset_ClearsTheRatingFilterToo() {
        // Navigation calls Reset; a filter that survived the move would hide
        // rows in a folder the user has not looked at yet.
        var sc = new SearchController();
        sc.RatingFilter = RatingFilter.None.PickRank(4).PickColor(2);

        sc.Reset();

        Assert.Equal(RatingFilter.None, sc.RatingFilter);
        Assert.False(sc.HasRatingFilter);
    }

    [Fact]
    public void Reset_PutsTheNextFoldersFilter_WithoutFiltering() {
        // The filter a folder was left with comes back as it is walked into:
        // set, not applied - the next SetSource applies it to that folder's
        // rows, not to the rows of the folder being left.
        var sc = new SearchController();
        sc.SetSource(new[] { _apple, _banana });
        int passes = 0;
        sc.FilteredChanged += (_, _) => passes++;

        sc.Reset(RatingFilter.None.PickRank(3));

        Assert.Equal(RatingFilter.None.PickRank(3), sc.RatingFilter);
        Assert.True(sc.HasRatingFilter);
        Assert.Equal(0, passes);
    }

    [Fact]
    public void RatingFilter_RaisesItsProperties() {
        var sc = new SearchController();
        var seen = new List<string?>();
        sc.PropertyChanged += (_, e) => seen.Add(e.PropertyName);

        sc.RatingFilter = RatingFilter.None.PickRank(2);

        Assert.Contains(nameof(SearchController.RatingFilter), seen);
        Assert.Contains(nameof(SearchController.HasRatingFilter), seen);
    }


    // --- Rearranging: what the list is to follow ---------------------------

    [Fact]
    public async Task AFilterChange_IsReportedAsARearrangement_Once() {
        var sc = new SearchController();
        var initial = WaitForNextPassAsync(sc);
        sc.SetSource(new[] { Photo("a.jpg", rank: 5), Photo("b.jpg") });
        Assert.False((await initial).Rearranged);

        var filtered = WaitForNextPassAsync(sc);
        sc.RatingFilter = RatingFilter.None.PickRank(5);
        Assert.True((await filtered).Rearranged);

        // The watcher's next listing is not the user's doing.
        var relisted = WaitForNextPassAsync(sc);
        sc.SetSource(new[] { Photo("a.jpg", rank: 5), Photo("b.jpg"), Photo("c.jpg") });
        Assert.False((await relisted).Rearranged);
    }

    [Fact]
    public async Task ANameFilterTakenOff_IsARearrangement() {
        var sc = new SearchController();
        sc.SetSource(new[] { _apple, _banana });
        var typed = WaitForNextPassAsync(sc);
        sc.Query = "apple";
        await typed;

        var cleared = WaitForNextPassAsync(sc);
        sc.Query = "";

        var pass = await cleared;
        Assert.Equal(2, pass.Rows.Count);
        Assert.True(pass.Rearranged);
    }

    [Fact]
    public async Task RowsInANewOrder_AreARearrangement_WhenTheCallerSaysSo() {
        var sc = new SearchController();
        sc.SetSource(new[] { _apple, _banana });

        var next = WaitForNextPassAsync(sc);
        sc.SetSource(new[] { _banana, _apple }, rearranged: true);

        Assert.True((await next).Rearranged);
    }

    [Fact]
    public async Task Reset_DropsARearrangementNotYetShown() {
        // A filter changed and the folder was left before its pass landed:
        // the next folder's rows are an arrival, not something to follow.
        var sc = new SearchController();
        sc.RatingFilter = RatingFilter.None.PickRank(3);
        sc.Reset();

        var next = WaitForNextPassAsync(sc);
        sc.SetSource(new[] { _apple });

        Assert.False((await next).Rearranged);
    }


    // --- Replacing rows in place ----------------------------------------

    /// <summary>Subscribe and await the next <c>ItemsChanged</c> emission.</summary>
    private static async Task<IReadOnlyList<FileSystemEntry>> WaitForItemsChangedAsync(
        SearchController sc, Action act, TimeSpan? timeout = null) {
        var tcs = new TaskCompletionSource<IReadOnlyList<FileSystemEntry>>(
            TaskCreationOptions.RunContinuationsAsynchronously);
        void Handler(IReadOnlyList<FileSystemEntry> result) {
            sc.ItemsChanged -= Handler;
            tcs.TrySetResult(result);
        }
        sc.ItemsChanged += Handler;
        act();

        var winner = await Task.WhenAny(tcs.Task, Task.Delay(timeout ?? TimeSpan.FromSeconds(2)));
        if (winner != tcs.Task) {
            sc.ItemsChanged -= Handler;
            throw new TimeoutException("ItemsChanged did not fire in time");
        }

        return await tcs.Task;
    }


    [Fact]
    public async Task Replace_WithNoFilter_ReportsOnlyTheChangedRows() {
        // The whole point: a rating written into one sidecar must not cost
        // the folder its selection and its scroll position, so the rest of
        // the projection is not rebuilt at all.
        var sc = new SearchController();
        sc.SetSource(new[] { Photo("a.jpg"), Photo("b.jpg"), Photo("c.jpg") });

        var changed = await WaitForItemsChangedAsync(sc, () => sc.Replace(new[] { Photo("b.jpg", rank: 4) }));

        Assert.Single(changed);
        Assert.Equal("b.jpg", changed[0].Name);
        Assert.Equal(4, changed[0].Rating!.Rank);
        Assert.Equal(4, sc.Source.Single(e => e.Name == "b.jpg").Rating!.Rank);
    }

    [Fact]
    public async Task Replace_WhileFiltered_ButStillMatching_StaysCheap() {
        var sc = new SearchController();
        sc.SetSource(new[] { Photo("a.jpg", rank: 5), Photo("b.jpg", rank: 1) });
        sc.RatingFilter = RatingFilter.None.PickRank(4).ToggleRank(5);
        await Task.Delay(50);

        // 5 -> 4 keeps it inside the filter, so nothing has to be reprojected.
        var changed = await WaitForItemsChangedAsync(sc, () => sc.Replace(new[] { Photo("a.jpg", rank: 4) }));

        Assert.Single(changed);
    }

    [Fact]
    public async Task Replace_ThatDropsARowOutOfTheFilter_ReprojectsInstead() {
        // Here the list genuinely has to change, so the full pass is right.
        var sc = new SearchController();
        sc.SetSource(new[] { Photo("a.jpg", rank: 5), Photo("b.jpg", rank: 5) });
        sc.RatingFilter = RatingFilter.None.PickRank(5);
        await Task.Delay(50);

        var next = WaitForNextFilteredAsync(sc);
        sc.Replace(new[] { Photo("a.jpg", rank: 1) });

        var result = await next;
        Assert.Equal(new[] { "b.jpg" }, result.Select(e => e.Name));
    }

    [Fact]
    public void Replace_IgnoresRowsThatAreNotInTheSource() {
        var sc = new SearchController();
        sc.SetSource(new[] { Photo("a.jpg") });
        bool fired = false;
        sc.ItemsChanged += _ => fired = true;

        sc.Replace(new[] { Photo("gone.jpg", rank: 3) });

        Assert.False(fired);
    }

    [Fact]
    public void Replace_WithAnIdenticalRow_ChangesNothing() {
        // Our own write comes back round through the folder watcher, which
        // re-reads the row and hands it back. Rebuilding the row for a value
        // it already has would be a container rebuilt under the cursor for
        // nothing.
        var sc = new SearchController();
        sc.SetSource(new[] { Photo("a.jpg", rank: 3) });
        bool fired = false;
        sc.ItemsChanged += _ => fired = true;

        sc.Replace(new[] { Photo("a.jpg", rank: 3) });

        Assert.False(fired);
    }
}
