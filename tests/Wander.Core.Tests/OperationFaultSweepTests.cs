using Wander.Core.FileSystem;
using Wander.Core.Logging;
using Wander.Core.Operations;
using Wander.Core.Tests.Fakes;
using Wander.Core.Undo;

namespace Wander.Core.Tests;

/// <summary>
/// Every operation, with every one of its writes failing in turn
/// (<see cref="FaultPlan"/>): the disk filled up, the drive was pulled, the
/// process was killed - at a point nobody chose. Two things must hold
/// wherever the failure lands:
/// <list type="number">
///   <item>nothing is lost - every file that was there is still on the disk or in the bin;</item>
///   <item>Ctrl+Z until the stack is empty puts every file back where it was, with what was in it.</item>
/// </list>
/// A case is the whole sweep of one operation; the message of a failure
/// names the write that was failed.
/// </summary>
public class OperationFaultSweepTests {
    private const string Src = @"C:\src";
    private const string Dst = @"C:\dst";
    private const string Far = @"D:\far";

    private static readonly string[] _sources = { Src + @"\a.txt", Src + @"\b.txt", Src + @"\c.txt" };


    // --- Copy ----------------------------------------------------------

    [Fact]
    public void Copy_NoConflicts() {
        Sweep(w => w.Batch.CopyMany(_sources, Dst, new FakeConflictResolver()), exactAfterUndo: true);
    }

    [Fact]
    public void Copy_KeepBoth() {
        Sweep(w => w.Batch.CopyMany(_sources, Dst, new FakeConflictResolver(ConflictResolution.Rename)), conflicts: true, exactAfterUndo: true);
    }

    [Fact]
    public void Copy_Skip() {
        Sweep(w => w.Batch.CopyMany(_sources, Dst, new FakeConflictResolver(ConflictResolution.Skip)), conflicts: true, exactAfterUndo: true);
    }

    [Fact]
    public void Copy_Replace() {
        Sweep(w => w.Batch.CopyMany(_sources, Dst, new FakeConflictResolver(ConflictResolution.Replace)), conflicts: true, exactAfterUndo: true);
    }


    // --- Move ----------------------------------------------------------

    [Fact]
    public void Move_NoConflicts() {
        Sweep(w => w.Batch.MoveMany(_sources, Dst, new FakeConflictResolver()));
    }

    [Fact]
    public void Move_KeepBoth() {
        Sweep(w => w.Batch.MoveMany(_sources, Dst, new FakeConflictResolver(ConflictResolution.Rename)), conflicts: true);
    }

    [Fact]
    public void Move_Replace() {
        Sweep(w => w.Batch.MoveMany(_sources, Dst, new FakeConflictResolver(ConflictResolution.Replace)), conflicts: true);
    }

    [Fact]
    public void Move_ToAnotherVolume() {
        Sweep(w => w.Batch.MoveMany(_sources, Far, new FakeConflictResolver()));
    }

    [Fact]
    public void Move_ToAnotherVolume_Replace() {
        Sweep(w => w.Batch.MoveMany(_sources, Far, new FakeConflictResolver(ConflictResolution.Replace)), conflicts: true);
    }

    [Fact]
    public void Move_Folder() {
        Sweep(w => w.Batch.MoveMany(new[] { Src }, Dst, new FakeConflictResolver()));
    }


    // --- Delete, rename, create ------------------------------------------

    [Fact]
    public void Delete_ToTheBin() {
        Sweep(w => w.Batch.DeleteManyAsync(_sources, permanent: false, CancellationToken.None).GetAwaiter().GetResult());
    }

    [Fact]
    public void Rename_One() {
        Sweep(w => w.Service.Rename(_sources[0], "z.txt"));
    }

    [Fact]
    public void Rename_ManyTradingNames() {
        Sweep(w => w.Service.RenameMany(new[] { (_sources[0], "b.txt"), (_sources[1], "a.txt"), (_sources[2], "d.txt") }));
    }

    [Fact]
    public void Create_FolderAndFile() {
        Sweep(w => {
            string folder = w.Service.CreateNewFolder(Dst, "new");
            w.Service.CreateFile(folder, "note.txt", new byte[] { 42 });
        }, exactAfterUndo: true);
    }


    // --- The sweep -----------------------------------------------------

    /// <param name="operation">What is swept.</param>
    /// <param name="conflicts">The targets already hold files of the same names.</param>
    /// <param name="exactAfterUndo">
    /// After the undo the tree is the one before, file for file. Without
    /// it only "every file is back" is asked: a move that failed between
    /// its copy and its delete may leave the copy, and that is not a loss.
    /// </param>
    private static void Sweep(Action<World> operation, bool conflicts = false, bool exactAfterUndo = false) {
        // A run without a fault: how many writes there are to fail.
        var clean = new World(conflicts);
        operation(clean);
        int writes = clean.Plan.Writes;
        Assert.True(writes > 0, "the operation made no write - nothing is swept");

        var problems = new List<string>();
        for (int k = 1; k <= writes; k++) {
            var world = new World(conflicts);
            var before = world.Snapshot();
            world.Plan.FailAt = k;
            string escaped = "";
            try {
                operation(world);
            } catch (Exception ex) {
                // Refusing loudly is allowed; what is on the disk is judged below.
                escaped = $" (left as {ex.GetType().Name})";
            }
            world.Plan.FailAt = 0;
            string at = $"write {k} of {writes} failed [{world.Plan.Failed}]{escaped}";

            foreach (var lost in world.Lost(before)) {
                problems.Add($"{at}: LOST {lost}");
            }

            while (world.Undo.CanUndo) {
                try {
                    world.Undo.Undo();
                } catch (Exception ex) {
                    problems.Add($"{at}: undo threw {ex.GetType().Name}: {ex.Message}");
                }
            }

            var after = world.Snapshot();
            foreach (var (path, bytes) in before) {
                if (!after.TryGetValue(path, out byte[]? now)) {
                    problems.Add($"{at}: after undo '{path}' is not back");
                } else if (!now.AsSpan().SequenceEqual(bytes)) {
                    problems.Add($"{at}: after undo '{path}' holds other bytes");
                }
            }
            if (exactAfterUndo) {
                foreach (string extra in after.Keys.Where(p => !before.ContainsKey(p))) {
                    problems.Add($"{at}: after undo '{extra}' is left over");
                }
            }
        }

        Assert.True(problems.Count == 0, string.Join(Environment.NewLine, problems.Prepend($"{problems.Count} problem(s):")));
    }


    /// <summary>A small tree, the services over it, and the plan that fails their writes.</summary>
    private sealed class World {
        public World(bool conflicts) {
            Fs = new FakeFileSystem();
            Bin = new FakeRecycleBin(Fs);
            Plan = new FaultPlan();
            Undo = new UndoService();

            foreach (string dir in new[] { Src, Dst, Far }) {
                Fs.Directories.Add(dir);
            }
            // Every file its own bytes: "is it still somewhere" is asked by content.
            byte next = 1;
            foreach (string source in _sources) {
                Fs.Files[source] = new[] { next++, next++ };
            }
            if (conflicts) {
                foreach (string folder in new[] { Dst, Far }) {
                    Fs.Files[folder + @"\a.txt"] = new[] { next++, next++ };
                    Fs.Files[folder + @"\b.txt"] = new[] { next++, next++ };
                }
            }

            var fs = new FaultyFileSystem(Fs, Plan);
            var bin = new FaultyRecycleBin(Bin, Plan);
            var tracker = new OperationTracker(TimeSpan.Zero);
            Batch = new BatchExecutor(fs, bin, Undo, tracker, NullLogger.Instance);
            Service = new FileOperationService(fs, bin, Undo, tracker, NullLogger.Instance, _ => default);
        }


        public FakeFileSystem Fs { get; }

        public FakeRecycleBin Bin { get; }

        public FaultPlan Plan { get; }

        public UndoService Undo { get; }

        public BatchExecutor Batch { get; }

        public FileOperationService Service { get; }


        public Dictionary<string, byte[]> Snapshot() {
            return new Dictionary<string, byte[]>(Fs.Files, StringComparer.OrdinalIgnoreCase);
        }

        /// <summary>The files of <paramref name="before"/> whose bytes are neither on the disk nor in the bin.</summary>
        public IEnumerable<string> Lost(Dictionary<string, byte[]> before) {
            var kept = Fs.Files.Values.Concat(Bin.HeldFiles).Select(Convert.ToHexString).ToHashSet();

            return before.Where(f => !kept.Contains(Convert.ToHexString(f.Value))).Select(f => f.Key);
        }
    }
}
