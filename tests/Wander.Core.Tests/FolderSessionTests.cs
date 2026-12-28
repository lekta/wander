using Wander.Core.Companions;
using Wander.Core.FileSystem;
using Wander.Core.Listing;
using Wander.Core.Persistence;

namespace Wander.Core.Tests;

/// <summary>
/// The invariants of "the folder being looked at" — the ones that used to be
/// checkable only by hand (MANUAL-CHECKS, «Скорость и отзывчивость»), now
/// pinned where a regression trips them before the app is even launched.
/// </summary>
public class FolderSessionTests {

    private static FileSystemEntry Row(string name, params string[] companions) {
        return new FileSystemEntry(
            Name: name,
            FullPath: @"C:\folder\" + name,
            Kind: EntryKind.File,
            Size: 0,
            ModifiedUtc: DateTime.MinValue,
            IsHidden: false,
            IsReadOnly: false,
            IsSystem: false,
            LinksToDirectory: false,
            Companions: companions.Length == 0 ? null : companions.Select(c => @"C:\folder\" + c).ToArray());
    }

    /// <summary>A session listing C:\folder - the folder the watcher's changes are about.</summary>
    private static FolderSession Watching() {
        var session = new FolderSession();
        session.BeginListing(@"C:\folder", out _);

        return session;
    }

    private static string[] Paths(params string[] names) {
        return names.Select(n => @"C:\folder\" + n).ToArray();
    }


    // --- Epochs: who is answering about the folder on screen -------------

    [Fact]
    public void NavigationDuringAnUnfinishedListing_MakesTheFirstAnswerStale() {
        // The regression class "optimising the load broke navigation": the
        // user walks on before the first folder finished listing, and the
        // late answer must not land on the folder they moved to.
        var session = new FolderSession();

        int first = session.BeginListing(@"C:\slow", out _);
        int second = session.BeginListing(@"C:\next", out _);

        Assert.False(session.IsCurrent(first));
        Assert.True(session.IsCurrent(second));
    }

    [Fact]
    public void RelistingTheSameFolder_AlsoMakesTheFirstAnswerStale() {
        // Same folder is not "same listing": an F5 during a slow load must
        // win over the load it replaced, or the rows go backwards in time.
        var session = new FolderSession();

        int first = session.BeginListing(@"C:\folder", out _);
        int second = session.BeginListing(@"C:\folder", out _);

        Assert.False(session.IsCurrent(first));
        Assert.True(session.IsCurrent(second));
    }

    [Fact]
    public void SearchTakingTheListOver_DropsEveryListingInFlight() {
        var session = new FolderSession();
        int listing = session.BeginListing(@"C:\folder", out _);

        session.InvalidateListings();

        Assert.False(session.IsCurrent(listing));
    }

    /// <summary>Audit 2026-11-18, P1: a listing overtaken by the next folder fails late - the folder now on screen keeps its rows.</summary>
    [Fact]
    public void ALateFailureOfAnOvertakenListing_ChangesNothing() {
        var session = new FolderSession();
        int slow = session.BeginListing(@"\\server\share", out _);
        session.BeginListing(@"C:\next", out _);
        session.NoteListed(@"C:\next");

        Assert.False(session.NoteListingGone(slow));
        Assert.Equal(@"C:\next", session.ListedPath);
    }

    /// <summary>Audit 2026-11-18, P1: the current listing failing - its folder is gone - leaves no rows belonging to anything.</summary>
    [Fact]
    public void TheCurrentListingFailing_IsTaken() {
        var session = new FolderSession();
        session.BeginListing(@"C:\folder", out _);
        session.NoteListed(@"C:\folder");
        int again = session.BeginListing(@"C:\folder", out _);

        Assert.True(session.NoteListingGone(again));
        Assert.Null(session.ListedPath);
        Assert.Equal(again, session.Epoch);
    }

    [Fact]
    public void WalkingIntoADifferentFolder_IsAnArrival() {
        // The view mode is chosen for an arrival, not for every F5.
        var session = new FolderSession();
        session.BeginListing(@"C:\one", out _);
        session.NoteListed(@"C:\one");

        session.BeginListing(@"C:\two", out bool arriving);

        Assert.True(arriving);
        Assert.Null(session.ListedPath);
    }

    [Fact]
    public void RelistingTheFolderOnScreen_IsNotAnArrival() {
        var session = new FolderSession();
        session.BeginListing(@"C:\one", out _);
        session.NoteListed(@"C:\one");

        session.BeginListing(@"C:\ONE", out bool arriving);

        Assert.False(arriving);
        Assert.Equal(@"C:\one", session.ListedPath);
    }


    // --- The arrival intent: one slot, replaced, applied once -------------

    [Fact]
    public void SettingAnIntent_ReplacesThePendingOne() {
        // Two callers, one slot: the second caller wins because it spoke
        // later — a decision, not an accident of line order.
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Rows(@"C:\folder", new[] { @"C:\folder\a.txt" }));
        session.SetArrival(ArrivalIntent.Rows(@"C:\folder", new[] { @"C:\folder\b.txt" }));

        var decision = session.DecideArrival(@"C:\folder", new[] { Row("a.txt"), Row("b.txt") });

        Assert.Equal(ArrivalOutcome.SelectRows, decision.Outcome);
        Assert.Equal(@"C:\folder\b.txt", decision.Rows.Single().FullPath);
    }

    [Fact]
    public void NavigatingSomewhereElse_DropsTheIntent() {
        // An intent that outlived its folder would select something the
        // user is no longer looking at.
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Rows(@"C:\folder", new[] { @"C:\folder\a.txt" }));

        session.OnNavigating(@"C:\elsewhere", selectedPath: null);

        Assert.Null(session.Arrival);
    }

    [Fact]
    public void NavigatingWhereTheIntentPoints_KeepsIt() {
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Rows(@"C:\folder", new[] { @"C:\folder\a.txt" }));

        session.OnNavigating(@"C:\FOLDER", selectedPath: null);

        Assert.NotNull(session.Arrival);
    }

    [Fact]
    public void SomebodyElsesListing_LeavesTheIntentWaiting() {
        // The listing that landed is not the intent's folder: neither apply
        // nor consume — its own listing is still coming.
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Rows(@"C:\target", new[] { @"C:\target\a.txt" }));

        var decision = session.DecideArrival(@"C:\other", new[] { Row("a.txt") });

        Assert.Equal(ArrivalOutcome.None, decision.Outcome);
        Assert.NotNull(session.Arrival);
    }

    [Fact]
    public void AnEmptyListing_IsNotAnAnswer() {
        // The gap between leaving one folder and the next one listing:
        // consuming the intent on the empty in-between is what used to stop
        // "up one level" highlighting the folder it came out of.
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Rows(@"C:\folder", new[] { @"C:\folder\a.txt" }));

        var decision = session.DecideArrival(@"C:\folder", Array.Empty<FileSystemEntry>());

        Assert.Equal(ArrivalOutcome.None, decision.Outcome);
        Assert.NotNull(session.Arrival);
    }

    [Fact]
    public void SelectingTheFolderItself_WorksOnAnEmptyListing() {
        // A folder is never a row in its own listing — emptiness is no
        // obstacle, and the intent is consumed.
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Folder(@"C:\folder"));

        var decision = session.DecideArrival(@"C:\folder", Array.Empty<FileSystemEntry>());

        Assert.Equal(ArrivalOutcome.SelectFolder, decision.Outcome);
        Assert.Equal(@"C:\folder", decision.FolderPath);
        Assert.Null(session.Arrival);
    }

    [Fact]
    public void RowsThatLeftTheFolder_ConsumeTheIntentWithNothingFound() {
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Rows(@"C:\folder", new[] { @"C:\folder\gone.txt" }));

        var decision = session.DecideArrival(@"C:\folder", new[] { Row("a.txt") });

        Assert.Equal(ArrivalOutcome.NothingFound, decision.Outcome);
        Assert.Null(session.Arrival);
    }

    [Fact]
    public void NothingFound_StillCarriesTheAskToTakeTheKeyboard() {
        // The window's first folder: no row asked for, or the asked one gone.
        var none = new FolderSession();
        none.SetArrival(ArrivalIntent.Rows(@"C:\folder", Array.Empty<string>(), takeFocus: true));
        var gone = new FolderSession();
        gone.SetArrival(ArrivalIntent.Rows(@"C:\folder", new[] { @"C:\folder\gone.txt" }, takeFocus: true));

        var nothingAsked = none.DecideArrival(@"C:\folder", new[] { Row("a.txt") });
        var nothingLeft = gone.DecideArrival(@"C:\folder", new[] { Row("a.txt") });

        Assert.Equal(ArrivalOutcome.NothingFound, nothingAsked.Outcome);
        Assert.True(nothingAsked.TakeFocus);
        Assert.Equal(ArrivalOutcome.NothingFound, nothingLeft.Outcome);
        Assert.True(nothingLeft.TakeFocus);
    }

    [Fact]
    public void TheIntentIsConsumedByItsListing_NotByTheNextOne() {
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Rows(@"C:\folder", new[] { @"C:\folder\a.txt" }));

        var first = session.DecideArrival(@"C:\folder", new[] { Row("a.txt") });
        var second = session.DecideArrival(@"C:\folder", new[] { Row("a.txt") });

        Assert.Equal(ArrivalOutcome.SelectRows, first.Outcome);
        Assert.Equal(ArrivalOutcome.None, second.Outcome);
    }

    // --- The last session's place (2026-09-25) ----------------------------

    [Fact]
    public void LastPlace_SelectsItsFileAndPutsItsTopRowFirst() {
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Place(
            @"C:\folder", @"C:\folder\c.jpg", Paths("b.jpg", "c.jpg", "d.jpg"), top: @"C:\folder\b.jpg"));

        var decision = session.DecideArrival(@"C:\folder", new[] { Row("a.jpg"), Row("b.jpg"), Row("c.jpg"), Row("d.jpg") });

        Assert.Equal(ArrivalOutcome.SelectRows, decision.Outcome);
        Assert.Equal(@"C:\folder\c.jpg", decision.Rows.Single().FullPath);
        Assert.Equal(@"C:\folder\b.jpg", decision.Top);
    }

    [Fact]
    public void LastPlace_FileGone_TheRowThatTookItsPlaceIsSelected() {
        // Deleted between the sessions: the next one as the rows stood,
        // the one before when it was the last - the list's own rule.
        var gone = new FolderSession();
        gone.SetArrival(ArrivalIntent.Place(
            @"C:\folder", @"C:\folder\c.jpg", Paths("b.jpg", "c.jpg", "d.jpg", "e.jpg"), top: @"C:\folder\b.jpg"));
        var last = new FolderSession();
        last.SetArrival(ArrivalIntent.Place(@"C:\folder", @"C:\folder\e.jpg", Paths("d.jpg", "e.jpg"), top: null));

        var next = gone.DecideArrival(@"C:\folder", new[] { Row("a.jpg"), Row("b.jpg"), Row("e.jpg") });
        var before = last.DecideArrival(@"C:\folder", new[] { Row("a.jpg"), Row("d.jpg") });

        Assert.Equal(@"C:\folder\e.jpg", next.Rows.Single().FullPath);
        Assert.Equal(@"C:\folder\b.jpg", next.Top);
        Assert.Equal(@"C:\folder\d.jpg", before.Rows.Single().FullPath);
    }

    [Fact]
    public void LastPlace_NothingAroundItLeft_TheFolderFromItsTop() {
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Place(
            @"C:\folder", @"C:\folder\c.jpg", Paths("b.jpg", "c.jpg"), top: @"C:\folder\a.jpg"));

        var decision = session.DecideArrival(@"C:\folder", new[] { Row("a.jpg"), Row("x.jpg") });

        Assert.Equal(ArrivalOutcome.NothingFound, decision.Outcome);
        Assert.Null(decision.Top);
    }

    [Fact]
    public void LastPlace_NothingSelected_OnlyTheScrollComesBack() {
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Place(@"C:\folder", row: null, Array.Empty<string>(), top: @"C:\folder\b.jpg"));

        var decision = session.DecideArrival(@"C:\folder", new[] { Row("a.jpg"), Row("b.jpg") });

        Assert.Equal(ArrivalOutcome.NothingFound, decision.Outcome);
        Assert.Equal(@"C:\folder\b.jpg", decision.Top);
    }

    [Fact]
    public void RenameOpensOnlyOnTheRowItWasAskedFor() {
        // A listing that lands for some other reason must not open an
        // editor under the user's hands.
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Rows(
            @"C:\folder", new[] { @"C:\folder\made.txt" }, renameTarget: @"C:\folder\made.txt"));

        var decision = session.DecideArrival(@"C:\folder", new[] { Row("made.txt") });

        Assert.Equal(@"C:\folder\made.txt", decision.RenameTarget);
    }

    [Fact]
    public void RenameDoesNotOpen_WhenAnotherRowLandedFirst() {
        // The editor was requested for a row the listing did not bring
        // back first — opening it on a different row would edit the wrong
        // file.
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Rows(
            @"C:\folder",
            new[] { @"C:\folder\b.txt", @"C:\folder\a.txt" },
            renameTarget: @"C:\folder\b.txt"));

        // The listing only contains a.txt — found[0] is not the rename
        // target, so no editor.
        var decision = session.DecideArrival(@"C:\folder", new[] { Row("a.txt") });

        Assert.Equal(ArrivalOutcome.SelectRows, decision.Outcome);
        Assert.Null(decision.RenameTarget);
    }


    // --- Planning the default arrival -------------------------------------

    [Fact]
    public void GoingUp_HighlightsTheFolderWeCameOutOf() {
        // What makes Backspace a way to look around rather than a way to
        // lose your place.
        var session = new FolderSession();
        session.BeginListing(@"C:\parent\child", out _);
        session.NoteListed(@"C:\parent\child");

        session.OnNavigating(@"C:\parent", selectedPath: null);

        var intent = session.Arrival;
        Assert.NotNull(intent);
        Assert.Equal(@"C:\parent\child", intent!.Paths.Single());
    }

    [Fact]
    public void WalkingBackIn_LandsOnTheRememberedRow() {
        var session = new FolderSession();
        session.BeginListing(@"C:\folder", out _);
        session.NoteListed(@"C:\folder");

        // Leaving: the selection is noted. Coming back: it is the plan.
        session.OnNavigating(@"C:\elsewhere", selectedPath: @"C:\folder\b.txt");
        session.NoteListed(@"C:\elsewhere");
        session.OnNavigating(@"C:\folder", selectedPath: null);

        var intent = session.Arrival;
        Assert.NotNull(intent);
        Assert.Equal(@"C:\folder\b.txt", intent!.Paths.Single());
    }

    [Fact]
    public void ACallerWhoKnewBetter_IsLeftAlone() {
        // A rename knows the new name; the default plan must not overwrite
        // it with "whatever was selected".
        var session = new FolderSession();
        session.BeginListing(@"C:\parent\child", out _);
        session.NoteListed(@"C:\parent\child");
        session.SetArrival(ArrivalIntent.Rows(@"C:\parent", new[] { @"C:\parent\renamed.txt" }));

        session.OnNavigating(@"C:\parent", selectedPath: null);

        Assert.Equal(@"C:\parent\renamed.txt", session.Arrival!.Paths.Single());
    }

    [Fact]
    public void SelectionMemory_IsBounded() {
        // A long session walks through a lot of folders; the oldest memory
        // goes, and the newest sixty-four stay.
        var session = new FolderSession();

        for (int i = 0; i < 70; i++) {
            session.NoteListed($@"C:\folder{i}");
            session.OnNavigating(@"C:\elsewhere", selectedPath: $@"C:\folder{i}\row.txt");
        }

        session.NoteListed(@"C:\elsewhere");
        session.OnNavigating(@"C:\folder0", selectedPath: null);
        Assert.Null(session.Arrival);

        session.OnNavigating(@"C:\folder69", selectedPath: null);
        Assert.NotNull(session.Arrival);
    }


    // --- A place in each folder (2026-10-09) --------------------------------

    /// <summary>Left at d.txt with c.txt on top: walking back in - by any way - puts both back, the keyboard where it is.</summary>
    [Fact]
    public void WithPlaces_WalkingBackIn_LandsOnTheWholePlace() {
        var session = new FolderSession { RestoresPlace = true };
        session.NoteListed(@"C:\folder");
        var left = ListPlace.Of(Paths("a.txt", "b.txt", "c.txt", "d.txt"), @"C:\folder\d.txt", @"C:\folder\c.txt");

        session.OnNavigating(@"C:\elsewhere", @"C:\folder\d.txt", left);
        session.NoteListed(@"C:\elsewhere");
        session.OnNavigating(@"C:\folder", selectedPath: null);

        var intent = session.Arrival!;
        Assert.Equal(new[] { @"C:\folder\d.txt" }, intent.Paths);
        Assert.Equal(@"C:\folder\c.txt", intent.Top);
        Assert.NotNull(intent.StoodAmong);
        Assert.False(intent.TakeFocus);
    }

    /// <summary>A panel row asks for the folder itself; with places kept, the place left there wins.</summary>
    [Fact]
    public void WithPlaces_APanelRow_GivesWayToThePlace() {
        var session = new FolderSession { RestoresPlace = true };
        session.NoteListed(@"C:\folder");
        session.OnNavigating(@"C:\elsewhere", @"C:\folder\b.txt", ListPlace.Of(Paths("a.txt", "b.txt"), @"C:\folder\b.txt", null));
        session.NoteListed(@"C:\elsewhere");

        session.SetArrival(ArrivalIntent.Folder(@"C:\folder"));
        session.OnNavigating(@"C:\folder", selectedPath: null);

        Assert.Equal(ArrivalAction.SelectRows, session.Arrival!.Action);
        Assert.Equal(new[] { @"C:\folder\b.txt" }, session.Arrival.Paths);
    }

    /// <summary>Without places: the panel row's folder itself, and the file left on - no row on top - by the history.</summary>
    [Fact]
    public void WithoutPlaces_ThePanelRowAndTheFileAlone_AsBefore() {
        var session = new FolderSession();
        session.NoteListed(@"C:\folder");
        session.OnNavigating(@"C:\elsewhere", @"C:\folder\b.txt", ListPlace.Of(Paths("a.txt", "b.txt"), @"C:\folder\b.txt", @"C:\folder\a.txt"));
        session.NoteListed(@"C:\elsewhere");

        session.SetArrival(ArrivalIntent.Folder(@"C:\folder"));
        session.OnNavigating(@"C:\folder", selectedPath: null);
        Assert.Equal(ArrivalAction.SelectFolderItself, session.Arrival!.Action);

        session.SetArrival(ArrivalIntent.Rows(@"C:\elsewhere", Array.Empty<string>()));
        session.OnNavigating(@"C:\folder", selectedPath: null);
        Assert.Equal(new[] { @"C:\folder\b.txt" }, session.Arrival!.Paths);
        Assert.Null(session.Arrival.Top);
    }

    /// <summary>Up highlights the folder come out of, as always; with places, on the row the parent was left with on top.</summary>
    [Fact]
    public void WithPlaces_GoingUp_KeepsTheParentsRowOnTop() {
        var session = new FolderSession { RestoresPlace = true };
        session.NoteListed(@"C:\parent");
        session.OnNavigating(@"C:\parent\child", null, ListPlace.Of(new[] { @"C:\parent\a", @"C:\parent\child" }, @"C:\parent\child", @"C:\parent\a"));
        session.NoteListed(@"C:\parent\child");

        session.OnNavigating(@"C:\parent", selectedPath: null);

        Assert.Equal(new[] { @"C:\parent\child" }, session.Arrival!.Paths);
        Assert.Equal(@"C:\parent\a", session.Arrival.Top);
    }

    [Fact]
    public void Filter_ComesBackWithItsFolder_OnlyWhenKept() {
        var session = new FolderSession();
        var stars = RatingFilter.None.PickRank(3);
        session.NoteListed(@"C:\folder");
        session.OnNavigating(@"C:\elsewhere", null, filter: stars);

        Assert.Equal(RatingFilter.None, session.FilterFor(@"C:\folder"));

        session.RestoresFilter = true;
        Assert.Equal(stars, session.FilterFor(@"C:\FOLDER"));
        Assert.Equal(RatingFilter.None, session.FilterFor(@"C:\elsewhere"));
    }

    [Fact]
    public void PinsOnly_ComesBackWithItsFolder() {
        var session = new FolderSession { RestoresFilter = true };
        var pins = RatingFilter.None.PickRank(2).TogglePins();
        session.NoteListed(@"C:\folder");
        session.OnNavigating(@"C:\elsewhere", null, filter: pins);

        Assert.Equal(pins, session.FilterFor(@"C:\folder"));
    }

    /// <summary>The next session starts with what this one remembered, the folder left last first.</summary>
    [Fact]
    public void Places_RoundTrip_NewestFirst() {
        var session = new FolderSession { RestoresPlace = true };
        foreach (string folder in new[] { @"C:\one", @"C:\two", @"C:\one" }) {
            session.NoteListed(folder);
            session.RememberSelection(folder + @"\row.txt");
        }

        var next = new FolderSession { RestoresPlace = true };
        next.LoadPlaces(session.Places);

        Assert.Equal(new[] { @"C:\one", @"C:\two" }, next.Places.Select(p => p.Folder));
        next.NoteListed(@"C:\elsewhere");
        next.OnNavigating(@"C:\two", selectedPath: null);
        Assert.Equal(new[] { @"C:\two\row.txt" }, next.Arrival!.Paths);
    }

    /// <summary>A folder moved: its place moves with it, rows on top included.</summary>
    [Fact]
    public void AMovedFolder_TakesItsPlaceAlong() {
        var session = new FolderSession { RestoresPlace = true };
        session.NoteListed(@"C:\folder");
        session.OnNavigating(@"C:\elsewhere", null, ListPlace.Of(Paths("a.txt", "b.txt"), @"C:\folder\b.txt", @"C:\folder\a.txt"));
        session.NoteListed(@"C:\elsewhere");

        session.RewriteMemory(@"C:\folder", @"D:\moved");
        session.OnNavigating(@"D:\moved", selectedPath: null);

        Assert.Equal(new[] { @"D:\moved\b.txt" }, session.Arrival!.Paths);
        Assert.Equal(@"D:\moved\a.txt", session.Arrival.Top);
    }

    /// <summary>
    /// A folder moved onto the name of one remembered and gone since: one
    /// place under that name, the moved folder's - two of them in the order
    /// made <see cref="FolderSession.Places"/> throw once the older one was
    /// pushed out, at every write of the state.
    /// </summary>
    [Theory]
    [InlineData(@"C:\gone", @"C:\folder")]
    [InlineData(@"C:\folder", @"C:\gone")]
    public void AFolderMovedOntoARememberedName_LeavesOnePlace(string leftFirst, string leftSecond) {
        var session = new FolderSession { RestoresPlace = true };
        foreach (string folder in new[] { leftFirst, leftSecond }) {
            session.NoteListed(folder);
            session.RememberSelection(folder + @"\" + Path.GetFileName(folder) + ".txt");
        }

        session.RewriteMemory(@"C:\folder", @"C:\gone");

        var place = Assert.Single(session.Places);
        Assert.Equal(@"C:\gone", place.Folder);
        Assert.Equal(@"C:\gone\folder.txt", place.Place!.Row);

        // Enough folders since to push every place above out.
        for (int i = 0; i < 70; i++) {
            session.NoteListed($@"C:\later{i}");
            session.RememberSelection($@"C:\later{i}\row.txt");
        }

        Assert.Equal(64, session.Places.Count);
        Assert.DoesNotContain(session.Places, p => p.Folder == @"C:\gone");
    }


    // --- The watcher tick: idempotent, and never losing a change ----------

    [Fact]
    public void AQuietTick_IsIdle_HoweverManyTimesItFires() {
        var session = new FolderSession();
        var rows = new[] { Row("a.txt") };

        Assert.Equal(WatchOutcome.Idle, session.DecideWatchTick(busy: false, rows).Outcome);
        Assert.Equal(WatchOutcome.Idle, session.DecideWatchTick(busy: false, rows).Outcome);
    }

    [Fact]
    public void MetadataChange_RefreshesTheRow_NotTheFolder() {
        // The project rule made testable: a sidecar written beside a photo
        // must not cost the folder its rows.
        var session = Watching();
        var photo = Row("IMG_1.CR3", "IMG_1.CR3.pp3");
        session.NoteChange(new DirectoryChange(@"C:\folder\IMG_1.CR3.pp3", Structural: false));

        var decision = session.DecideWatchTick(busy: false, rows: new[] { photo, Row("other.txt") });

        Assert.Equal(WatchOutcome.RefreshRows, decision.Outcome);
        Assert.Equal(new[] { photo }, decision.Rows);
    }

    [Fact]
    public void CompositionChange_Relists_AndTellsTheTrees() {
        var session = Watching();
        session.NoteChange(new DirectoryChange(@"C:\folder\new.txt", Structural: true));

        var decision = session.DecideWatchTick(busy: false, rows: Array.Empty<FileSystemEntry>());

        Assert.Equal(WatchOutcome.Relist, decision.Outcome);
        Assert.True(decision.RefreshTrees);
    }

    [Fact]
    public void AReplacedFile_IsReportedStale_EvenThoughTheFolderIsRelisted() {
        // A picture deleted and another one copied in under its name. The
        // listing is rebuilt, but the path is the same one - so whatever is
        // cached against that path has to be named, or the tile goes on
        // showing the picture that was deleted.
        var session = Watching();
        session.NoteChange(new DirectoryChange(@"C:\folder\photo.jpg", Structural: true));

        var decision = session.DecideWatchTick(busy: false, rows: Array.Empty<FileSystemEntry>());

        Assert.Equal(WatchOutcome.Relist, decision.Outcome);
        Assert.Equal(new[] { @"C:\folder\photo.jpg" }, decision.Stale);
    }

    [Fact]
    public void AnEditedFile_IsReportedStale_AlongsideItsRowRefresh() {
        var session = Watching();
        var photo = Row("IMG_1.CR3");
        session.NoteChange(new DirectoryChange(@"C:\folder\IMG_1.CR3", Structural: false));

        var decision = session.DecideWatchTick(busy: false, rows: new[] { photo });

        Assert.Equal(WatchOutcome.RefreshRows, decision.Outcome);
        Assert.Equal(new[] { @"C:\folder\IMG_1.CR3" }, decision.Stale);
    }

    [Fact]
    public void AQuietTick_NamesNothingStale() {
        var session = Watching();

        Assert.Null(session.DecideWatchTick(busy: false, rows: Array.Empty<FileSystemEntry>()).Stale);
    }

    [Fact]
    public void AChangedFileNobodyShows_Relists_WithoutBotheringTheTrees() {
        // The listing does not know the file; only a fresh listing can say
        // what it is. Nothing says the panels are affected.
        var session = Watching();
        session.NoteChange(new DirectoryChange(@"C:\folder\unknown.tmp", Structural: false));

        var decision = session.DecideWatchTick(busy: false, rows: new[] { Row("a.txt") });

        Assert.Equal(WatchOutcome.Relist, decision.Outcome);
        Assert.False(decision.RefreshTrees);
    }

    [Fact]
    public void ABusyTick_HoldsTheChanges_AndALaterTickAnswersThem() {
        // A rename editor or our own operation postpones the answer; it
        // must not eat it.
        var session = Watching();
        var rows = new[] { Row("a.txt") };
        session.NoteChange(new DirectoryChange(@"C:\folder\a.txt", Structural: false));

        Assert.Equal(WatchOutcome.Hold, session.DecideWatchTick(busy: true, rows).Outcome);
        Assert.Equal(WatchOutcome.RefreshRows, session.DecideWatchTick(busy: false, rows).Outcome);
    }

    [Fact]
    public void AnsweredChanges_AreNotAnsweredTwice() {
        var session = Watching();
        var rows = new[] { Row("a.txt") };
        session.NoteChange(new DirectoryChange(@"C:\folder\a.txt", Structural: false));

        session.DecideWatchTick(busy: false, rows);

        Assert.Equal(WatchOutcome.Idle, session.DecideWatchTick(busy: false, rows).Outcome);
    }

    [Fact]
    public void AnUnwatchedFolder_ForgetsItsPendingChanges() {
        var session = Watching();
        session.NoteChange(new DirectoryChange(@"C:\folder\a.txt", Structural: false));

        session.ForgetPendingChanges();

        Assert.Equal(
            WatchOutcome.Idle,
            session.DecideWatchTick(busy: false, rows: Array.Empty<FileSystemEntry>()).Outcome);
    }

    /// <summary>L-5, decision B7: a rename another program made is handed to the re-listing, old name to new.</summary>
    [Fact]
    public void ARenameElsewhere_IsHandedToTheRelisting() {
        var session = Watching();
        session.NoteChange(new DirectoryChange(@"C:\folder\b.txt", Structural: true) { OldPath = @"C:\folder\a.txt" });

        var decision = session.DecideWatchTick(busy: false, new[] { Row("a.txt") });

        Assert.Equal(WatchOutcome.Relist, decision.Outcome);
        Assert.Equal(new[] { (@"C:\folder\a.txt", @"C:\folder\b.txt") }, decision.Renames);
    }

    /// <summary>Audit 2026-11-18, P2: a change in the folder left - noted before the watcher moved on - is not about this one.</summary>
    [Fact]
    public void AChangeInAnotherFolder_IsDropped() {
        var session = Watching();
        session.NoteChange(new DirectoryChange(@"C:\other\a.txt", Structural: true) { OldPath = @"C:\other\b.txt" });

        Assert.Equal(WatchOutcome.Idle, session.DecideWatchTick(busy: false, Array.Empty<FileSystemEntry>()).Outcome);
    }

    /// <summary>Audit 2026-11-18, P2: the watcher losing track says nothing about where - it is answered whatever the folder.</summary>
    [Fact]
    public void TheWatcherLosingTrack_IsAlwaysAnswered() {
        var session = Watching();
        session.NoteChange(DirectoryChange.Unknown);

        Assert.Equal(WatchOutcome.Relist, session.DecideWatchTick(busy: false, Array.Empty<FileSystemEntry>()).Outcome);
    }

    /// <summary>Audit 2026-11-18, P2: what was noted about the folder left - its renames too - does not ride into the next one.</summary>
    [Fact]
    public void ListingAnotherFolder_ForgetsWhatWasNoted() {
        var session = Watching();
        session.NoteChange(new DirectoryChange(@"C:\folder\b.txt", Structural: true) { OldPath = @"C:\folder\a.txt" });

        session.BeginListing(@"C:\next", out _);

        Assert.Equal(WatchOutcome.Idle, session.DecideWatchTick(busy: false, Array.Empty<FileSystemEntry>()).Outcome);
    }

    /// <summary>Audit 2026-11-18, P2: listing the same folder again keeps what the watcher noted - it is answered after.</summary>
    [Fact]
    public void ListingTheSameFolderAgain_KeepsWhatWasNoted() {
        var session = Watching();
        session.NoteChange(new DirectoryChange(@"C:\folder\b.txt", Structural: true));

        session.BeginListing(@"C:\FOLDER\", out _);

        Assert.Equal(WatchOutcome.Relist, session.DecideWatchTick(busy: false, Array.Empty<FileSystemEntry>()).Outcome);
    }

    /// <summary>Audit 2026-11-18, P2: a change at a drive's root is the root's.</summary>
    [Fact]
    public void AChangeAtADriveRoot_IsTheRoots() {
        var session = new FolderSession();
        session.BeginListing(@"D:\", out _);
        session.NoteChange(new DirectoryChange(@"D:\a.txt", Structural: true));

        Assert.Equal(WatchOutcome.Relist, session.DecideWatchTick(busy: false, Array.Empty<FileSystemEntry>()).Outcome);
    }

    /// <summary>L-11: a tick while a name is edited or a rename is on its way holds the rename too, for the tick after.</summary>
    [Fact]
    public void ABusyTick_HoldsTheRenames_ForTheNextOne() {
        var session = Watching();
        session.NoteChange(new DirectoryChange(@"C:\folder\b.txt", Structural: true) { OldPath = @"C:\folder\a.txt" });

        Assert.Equal(WatchOutcome.Hold, session.DecideWatchTick(busy: true, Array.Empty<FileSystemEntry>()).Outcome);

        Assert.Single(session.DecideWatchTick(busy: false, Array.Empty<FileSystemEntry>()).Renames!);
    }


    // --- An operation's intent, and a folder that moved -----------------------------------

    /// <summary>L-8, N8: an operation's intent for another folder is not kept - it would take the selection the next time anyone walked in.</summary>
    [Fact]
    public void AnOperationsIntent_ForAnotherFolder_IsNotKept() {
        var session = new FolderSession();
        session.BeginListing(@"C:\folder", out _);
        session.NoteListed(@"C:\folder");

        Assert.False(session.SetArrivalHere(ArrivalIntent.Rows(@"C:\folder\sub", new[] { @"C:\folder\sub\x.txt" }, takeFocus: true)));
        Assert.Null(session.Arrival);

        Assert.True(session.SetArrivalHere(ArrivalIntent.Rows(@"C:\folder", new[] { @"C:\folder\x.txt" })));
        Assert.NotNull(session.Arrival);
    }

    /// <summary>F-1: the folder on screen moved - it is still the one listed, and walking back into it lands where the user was.</summary>
    [Fact]
    public void AMovedFolder_KeepsItsListingAndItsMemory() {
        var session = new FolderSession();
        session.BeginListing(@"C:\folder", out _);
        session.NoteListed(@"C:\folder");
        session.RememberSelection(@"C:\folder\a.txt");

        session.RewriteMemory(@"C:\folder", @"D:\moved");

        session.BeginListing(@"D:\moved", out bool arriving);
        Assert.False(arriving);
        session.NoteListed(@"D:\moved");
        session.OnNavigating(@"D:\elsewhere", null);
        session.OnNavigating(@"D:\moved", null);
        Assert.Equal(new[] { @"D:\moved\a.txt" }, session.Arrival!.Paths);
    }

    /// <summary>F-1: a pending intent inside the moved folder follows it.</summary>
    [Fact]
    public void AMovedFolder_TakesThePendingIntentAlong() {
        var session = new FolderSession();
        session.SetArrival(ArrivalIntent.Rows(@"C:\folder", new[] { @"C:\folder\a.txt" }, renameTarget: @"C:\folder\a.txt"));

        session.RewriteMemory(@"C:\folder", @"D:\moved");

        Assert.Equal(@"D:\moved", session.Arrival!.ForFolder);
        Assert.Equal(new[] { @"D:\moved\a.txt" }, session.Arrival.Paths);
        Assert.Equal(@"D:\moved\a.txt", session.Arrival.RenameTarget);
    }
}
