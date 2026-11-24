using Wander.Core.FileSystem;
using Wander.Core.Logging;
using Wander.Core.Operations;
using Wander.Core.Shell;
using Wander.Core.Tests.Fakes;
using Wander.Core.Undo;

namespace Wander.Core.Tests;

/// <summary>"Create shortcut" through the pipeline (audit 2026-11-18, T1): the guard, the names, one undo step.</summary>
public class ShortcutMakerTests {
    private const string Folder = @"D:\desk";


    private static (ShortcutMaker Maker, FakeFileSystem Fs, FakeShortcuts Links, FakeRecycleBin Bin, UndoService Undo, OperationTracker Tracker) Setup() {
        var fs = new FakeFileSystem();
        fs.Directories.Add(Folder);
        fs.Files[@"D:\photos\a.jpg"] = new byte[] { 1 };
        fs.Files[@"D:\photos\b.jpg"] = new byte[] { 2 };
        var links = new FakeShortcuts(fs);
        var bin = new FakeRecycleBin(fs);
        var undo = new UndoService();
        var tracker = new OperationTracker(TimeSpan.Zero);
        var maker = new ShortcutMaker(links, fs, bin, undo, tracker, NullLogger.Instance);

        return (maker, fs, links, bin, undo, tracker);
    }


    [Fact]
    public async Task IntoTheWindowsTree_Refused_AndNothingMade() {
        var (maker, fs, links, _, undo, _) = Setup();
        string system = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32");
        fs.Directories.Add(system);

        await Assert.ThrowsAsync<IOException>(() => maker.CreateAsync(new[] { @"D:\photos\a.jpg" }, system, CancellationToken.None));

        Assert.Empty(links.Made);
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public async Task ATakenName_GetsTheNextNumber_AndNothingIsOverwritten() {
        var (maker, fs, links, _, _, _) = Setup();
        // Nothing is registered for the text in tests: the key comes back,
        // with the name in it.
        string taken = Path.Combine(Folder, "ShortcutName.lnk");
        fs.Files[taken] = new byte[] { 9 };

        var results = await maker.CreateAsync(new[] { @"D:\photos\a.jpg" }, Folder, CancellationToken.None);

        var result = Assert.Single(results);
        Assert.Equal(BatchItemStatus.Ok, result.Status);
        Assert.Equal(Path.Combine(Folder, "ShortcutName (1).lnk"), result.FinalDestination);
        Assert.Equal(new byte[] { 9 }, fs.Files[taken]);
    }

    [Fact]
    public async Task AllOfThem_AreOneUndoStep_ThatTakesEveryShortcutAway() {
        var (maker, fs, links, bin, undo, tracker) = Setup();

        var results = await maker.CreateAsync(new[] { @"D:\photos\a.jpg", @"D:\photos\b.jpg" }, Folder, CancellationToken.None);

        Assert.All(results, r => Assert.Equal(BatchItemStatus.Ok, r.Status));
        Assert.Equal(2, links.Made.Count);
        Assert.Equal(1, undo.Depth);
        Assert.Single(tracker.Finished);

        undo.Undo();

        Assert.All(links.Made, made => Assert.Contains($"Recycle:{made}", bin.CallLog));
        Assert.All(links.Made, made => Assert.False(fs.FileExists(made)));
    }

    [Fact]
    public async Task OneThatFails_IsFailed_TheRestAreMade() {
        var (maker, _, links, _, undo, _) = Setup();
        links.FailFor.Add(@"D:\photos\a.jpg");

        var results = await maker.CreateAsync(new[] { @"D:\photos\a.jpg", @"D:\photos\b.jpg" }, Folder, CancellationToken.None);

        Assert.Equal(new[] { BatchItemStatus.Failed, BatchItemStatus.Ok }, results.Select(r => r.Status));
        Assert.Single(links.Made);
        Assert.Equal(1, undo.Depth);
    }


    /// <summary>Writes a shortcut as a file of the fake disk; refuses a taken path, as the platform does.</summary>
    private sealed class FakeShortcuts : IShortcutService {
        private readonly FakeFileSystem _fs;

        public FakeShortcuts(FakeFileSystem fs) {
            _fs = fs;
        }


        public List<string> Made { get; } = new();

        public HashSet<string> FailFor { get; } = new(StringComparer.OrdinalIgnoreCase);


        public void Create(string targetPath, string shortcutPath) {
            if (FailFor.Contains(targetPath)) {
                throw new IOException($"Cannot link {targetPath}");
            }
            if (_fs.FileExists(shortcutPath) || _fs.DirectoryExists(shortcutPath)) {
                throw new IOException($"'{shortcutPath}' already exists");
            }
            _fs.Files[shortcutPath] = new byte[] { 0x4C };
            Made.Add(shortcutPath);
        }

        public string? Resolve(string shortcutPath) => null;
    }
}
