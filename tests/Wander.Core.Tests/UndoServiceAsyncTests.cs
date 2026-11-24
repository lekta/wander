using Wander.Core.FileSystem;
using Wander.Core.Operations;
using Wander.Core.Undo;

namespace Wander.Core.Tests;

public class UndoServiceAsyncTests {
    private sealed class Step : IUndoableAction {
        private readonly List<string> _log;


        public Step(string name, List<string> log) {
            Description = name;
            _log = log;
        }


        public string Description { get; }

        public Action? OnUndo { get; set; }

        public IReadOnlyList<string> PathsAfterUndo => new[] { @"C:\back\" + Description };


        public void Undo() {
            OnUndo?.Invoke();
            _log.Add(Description);
        }
    }


    private static (UndoService Undo, OperationTracker Tracker, List<string> Log) Setup() {
        return (new UndoService(), new OperationTracker(TimeSpan.Zero), new List<string>());
    }

    /// <summary>File operations over the fake, whose wait for held files records its pauses instead of sleeping them.</summary>
    private static FileOperationService OpsOver(Fakes.FakeFileSystem fs, UndoService undo, OperationTracker tracker) {
        var held = new HeldPaths(new PathClaims(), newWait: () => new BusyWait(_ => { }));

        return new FileOperationService(fs, new Fakes.FakeRecycleBin(fs), undo, tracker, Logging.NullLogger.Instance, _ => VolumeKind.Fixed, held);
    }


    [Fact]
    public async Task TheStepAskedAbout_IsTheOneUndone_AnotherOnTop_IsARefusal() {
        // Audit 2026-11-18, T6: the question is put about the step peeked at
        // (Next); a step pushed while it was up would have taken its answer.
        var (undo, tracker, log) = Setup();
        var asked = new Step("asked", log);
        undo.Push(asked);
        var peeked = undo.Next!;
        undo.Push(new Step("pushed meanwhile", log));

        Assert.Null(await undo.UndoAsync(tracker, expected: peeked));
        Assert.Empty(log);
        Assert.Equal(2, undo.Depth);

        await undo.UndoAsync(tracker);
        var outcome = await undo.UndoAsync(tracker, expected: asked);
        Assert.Same(asked, outcome!.Undone);
        Assert.Equal(new[] { "pushed meanwhile", "asked" }, log);
    }

    [Fact]
    public async Task WhatTheUndoPutsBack_IsClaimed_WhileItRuns() {
        var (undo, tracker, log) = Setup();
        var claims = new PathClaims();
        var step = new Step("a", log);
        bool claimedDuring = false;
        step.OnUndo = () => claimedDuring = claims.IsClaimed(@"C:\back\a", ClaimKind.UserOperation);
        undo.Push(step);

        await undo.UndoAsync(tracker, default, claims);

        Assert.True(claimedDuring);
        Assert.Equal(0, claims.Count);
    }

    [Fact]
    public async Task EmptyStack_ReturnsNull() {
        var (undo, tracker, _) = Setup();

        Assert.Null(await undo.UndoAsync(tracker));
    }

    [Fact]
    public async Task SingleAction_IsUndone_AndReportedWhole() {
        var (undo, tracker, log) = Setup();
        var action = new Step("a", log);
        undo.Push(action);

        var outcome = await undo.UndoAsync(tracker);

        Assert.Same(action, outcome!.Undone);
        Assert.Null(outcome.Remaining);
        Assert.Empty(outcome.Failures);
        Assert.False(outcome.Cancelled);
        Assert.Equal(0, undo.Depth);
    }

    [Fact]
    public async Task Bundle_UnwindsLastStepFirst_AndShowsUpInTheTracker() {
        var (undo, tracker, log) = Setup();
        OperationSnapshot? seen = null;
        var steps = new[] { new Step("a", log), new Step("b", log), new Step("c", log) };
        steps[1].OnUndo = () => seen = tracker.Snapshot().Single();
        undo.Push(new CompositeAction("delete of 3 items", steps));

        var outcome = await undo.UndoAsync(tracker);

        Assert.Equal(new[] { "c", "b", "a" }, log);
        Assert.Equal(OperationVerbs.Undo, seen!.Verb);
        Assert.Equal(3, seen.Total);
        Assert.Equal(1, seen.Completed);
        Assert.Empty(tracker.Snapshot());
        Assert.Equal(3, outcome!.Undone!.PathsAfterUndo.Count);
    }

    [Fact]
    public async Task WhileItRuns_TheStackIsBusy() {
        var (undo, tracker, log) = Setup();
        bool? canUndoInside = null;
        var action = new Step("a", log) { OnUndo = () => canUndoInside = undo.CanUndo };
        undo.Push(new Step("older", log));
        undo.Push(action);

        await undo.UndoAsync(tracker);

        Assert.False(canUndoInside);
        Assert.True(undo.CanUndo);
    }

    [Fact]
    public async Task Cancelled_TheStepsNotReached_GoBackOnTheStack() {
        var (undo, tracker, log) = Setup();
        using var cts = new CancellationTokenSource();
        var steps = new[] { new Step("a", log), new Step("b", log), new Step("c", log) };
        steps[2].OnUndo = cts.Cancel;
        undo.Push(new CompositeAction("move of 3 items", steps));

        var outcome = await undo.UndoAsync(tracker, cts.Token);

        Assert.True(outcome!.Cancelled);
        Assert.Equal(new[] { "c" }, log);
        Assert.Equal(new[] { @"C:\back\c" }, outcome.Undone!.PathsAfterUndo);
        Assert.Equal(1, undo.Depth);
        Assert.Equal("move of 3 items", undo.NextDescription);

        // The next Ctrl+Z goes on from where this one stopped.
        var rest = await undo.UndoAsync(tracker);

        Assert.Equal(new[] { "c", "b", "a" }, log);
        Assert.False(rest!.Cancelled);
        Assert.Equal(0, undo.Depth);
    }

    [Fact]
    public async Task FailedStep_IsReportedAndLeftBehind_TheRestStillComesBack() {
        var (undo, tracker, log) = Setup();
        var steps = new[] { new Step("a", log), new Step("b", log), new Step("c", log) };
        steps[1].OnUndo = () => throw new IOException("not in the bin any more");
        undo.Push(new CompositeAction("delete of 3 items", steps));

        var outcome = await undo.UndoAsync(tracker);

        Assert.Equal(new[] { "c", "a" }, log);
        Assert.Same(steps[1], Assert.Single(outcome!.Failures).Step);
        Assert.Equal(new[] { @"C:\back\a", @"C:\back\c" }, outcome.Undone!.PathsAfterUndo);
        Assert.Null(outcome.Remaining);
        Assert.Equal(0, undo.Depth);
    }

    [Fact]
    public async Task AHeldFile_IsWaitedFor_AndTheUndoGoesThroughOnTheNextLook() {
        var (undo, tracker, _) = Setup();
        var fs = new Fakes.FakeFileSystem();
        fs.Files[@"C:\old\a.txt"] = new byte[1];
        var ops = OpsOver(fs, undo, tracker);
        ops.Move(@"C:\old\a.txt", @"D:\new\a.txt");
        fs.MoveInUseFor[@"D:\new\a.txt"] = 1;

        var outcome = await undo.UndoAsync(tracker, default, null, ops.UndoGate);

        Assert.NotNull(outcome!.Undone);
        Assert.Empty(outcome.Failures);
        Assert.True(fs.FileExists(@"C:\old\a.txt"));
        Assert.Equal(0, undo.Depth);
    }

    [Fact]
    public async Task AFileHeldPastTheBudget_Fails_AndStaysForTheNextCtrlZ() {
        var (undo, tracker, _) = Setup();
        var fs = new Fakes.FakeFileSystem();
        fs.Files[@"C:\old\a.txt"] = new byte[1];
        var ops = OpsOver(fs, undo, tracker);
        ops.Move(@"C:\old\a.txt", @"D:\new\a.txt");
        fs.MoveInUseFor[@"D:\new\a.txt"] = int.MaxValue;

        var outcome = await undo.UndoAsync(tracker, default, null, ops.UndoGate);

        Assert.Null(outcome!.Undone);
        Assert.True(FileInUse.Is(Assert.Single(outcome.Failures).Error));
        Assert.Equal(1, undo.Depth);

        // Let go: the next Ctrl+Z gets it back.
        fs.MoveInUseFor[@"D:\new\a.txt"] = 0;
        var again = await undo.UndoAsync(tracker, default, null, ops.UndoGate);

        Assert.NotNull(again!.Undone);
        Assert.Equal(0, undo.Depth);
    }

    [Fact]
    public async Task FailedSingleAction_UndoesNothing_AndDoesNotWedgeTheStack() {
        var (undo, tracker, log) = Setup();
        undo.Push(new Step("older", log));
        undo.Push(new Step("gone", log) { OnUndo = () => throw new IOException("gone") });

        var outcome = await undo.UndoAsync(tracker);

        Assert.Null(outcome!.Undone);
        Assert.Single(outcome.Failures);
        Assert.Equal("older", undo.NextDescription);
    }

    [Fact]
    public async Task UndoAsync_ACopyTheBinWillNotTake_StaysOnTheStack() {
        // Audit 2026-11-18, F6: Ctrl+Z of a copy onto a stick without a bin.
        // The step is not dropped; the app asks "delete for good?" after it.
        var (undo, tracker, _) = Setup();
        var fs = new Fakes.FakeFileSystem();
        fs.Directories.Add(@"E:\");
        fs.Files[@"C:\a\photo.jpg"] = new byte[] { 1 };
        var ops = OpsOver(fs, undo, tracker);
        await ops.CopyManyAsync(new[] { @"C:\a\photo.jpg" }, @"E:\", new Fakes.FakeConflictResolver());
        // The bin the step holds is the one OpsOver made: reach it through the step.
        var step = Assert.IsType<CreateAction>(undo.Next);
        ((Fakes.FakeRecycleBin)step.Bin).Unavailable.Add(@"E:\photo.jpg");

        var outcome = await undo.UndoAsync(tracker, default, null, ops.UndoGate);

        Assert.IsType<RecycleUnavailableException>(Assert.Single(outcome!.Failures).Error);
        Assert.Equal(1, undo.Depth);
        Assert.True(fs.Files.ContainsKey(@"E:\photo.jpg"));
    }

    [Fact]
    public async Task UndoAsync_AMoveBackAcrossVolumes_ShowsItsBytes_AndStopsOnCancel() {
        // Audit 2026-11-18, F8: 8 GB back to the other drive is a copy of
        // minutes. The bar moves by its bytes, and Cancel stops it in the
        // middle - the file stays where the move put it, the step stays.
        var (undo, tracker, _) = Setup();
        var fs = new Fakes.FakeFileSystem { CopyChunk = 10 };
        fs.Directories.Add(@"C:\a");
        fs.Directories.Add(@"D:\b");
        fs.Files[@"C:\a\film.mkv"] = new byte[100];
        var ops = OpsOver(fs, undo, tracker);
        ops.Move(@"C:\a\film.mkv", @"D:\b\film.mkv");

        using var cts = new CancellationTokenSource();
        long bytesSeen = 0;
        long totalSeen = 0;
        tracker.Changed += (_, _) => {
            foreach (var op in tracker.Snapshot()) {
                bytesSeen = Math.Max(bytesSeen, op.BytesDone);
                totalSeen = Math.Max(totalSeen, op.BytesTotal);
                if (op.BytesDone >= 30) {
                    cts.Cancel();
                }
            }
        };

        var outcome = await undo.UndoAsync(tracker, cts.Token, null, ops.UndoGate);

        Assert.True(outcome!.Cancelled);
        Assert.Equal(100, totalSeen);
        Assert.InRange(bytesSeen, 30, 99);
        Assert.True(fs.Files.ContainsKey(@"D:\b\film.mkv"));
        Assert.False(fs.Files.ContainsKey(@"C:\a\film.mkv"));
        Assert.Equal(1, undo.Depth);
    }
}
