using Wander.Core.FileSystem;
using Wander.Core.Logging;
using Wander.Core.Operations;
using Wander.Core.Tests.Fakes;
using Wander.Core.Undo;

namespace Wander.Core.Tests;

/// <summary>
/// Pillar two as one property: whatever chain of operations was done,
/// Ctrl+Z until the stack is empty gives back the tree there was - the
/// same files in the same places with the same bytes, and no folder or
/// file left over. The chains are generated (<see cref="Trials"/>): copies,
/// moves (another volume too), deletes to the bin, renames alone and in
/// groups, new folders and files, with every answer to a name taken.
/// <para>
/// Files and whole-folder moves only: the fakes copy and recycle a folder
/// as one name, without what is inside it.
/// </para>
/// </summary>
public class UndoModelTests {
    private static readonly string[] _folders = { @"C:\w\p", @"C:\w\q", @"C:\w\r", @"D:\far" };

    private static readonly ConflictResolution[] _answers = {
        ConflictResolution.Rename, ConflictResolution.Skip, ConflictResolution.Replace,
    };


    [Fact]
    public void AnyChainOfOperations_UndoneToTheEnd_IsTheTreeThereWas() {
        Trials.Run((random, size) => {
            var fs = new FakeFileSystem();
            var undo = new UndoService();
            var bin = new FakeRecycleBin(fs);
            var tracker = new OperationTracker(TimeSpan.Zero);
            var batch = new BatchExecutor(fs, bin, undo, tracker, NullLogger.Instance);
            var service = new FileOperationService(fs, bin, undo, tracker, NullLogger.Instance, _ => default);

            fs.Directories.Add(@"C:\w");
            byte next = 1;
            foreach (string folder in _folders) {
                fs.Directories.Add(folder);
                for (int i = 0; i < 3; i++) {
                    fs.Files[$@"{folder}\{(char)('a' + i)}.txt"] = new[] { next++, (byte)random.Next(256) };
                }
            }
            var filesBefore = new Dictionary<string, byte[]>(fs.Files, StringComparer.OrdinalIgnoreCase);
            var foldersBefore = new HashSet<string>(fs.Directories, StringComparer.OrdinalIgnoreCase);

            var done = new List<string>();
            int steps = 1 + size / 4;
            for (int step = 0; step < steps; step++) {
                string what = Step(random, fs, batch, service);
                done.Add(what);
            }

            string chain = Environment.NewLine + string.Join(Environment.NewLine, done);
            while (undo.CanUndo) {
                string step = undo.NextDescription ?? "";
                try {
                    undo.Undo();
                } catch (Exception ex) {
                    Assert.Fail($"undo of '{step}' threw {ex.GetType().Name}: {ex.Message} after:{chain}");
                }
            }

            foreach (var (path, bytes) in filesBefore) {
                Assert.True(fs.Files.TryGetValue(path, out byte[]? now), $"'{path}' is not back after:{chain}");
                Assert.True(now.AsSpan().SequenceEqual(bytes), $"'{path}' holds other bytes after:{chain}");
            }
            var extraFiles = fs.Files.Keys.Where(p => !filesBefore.ContainsKey(p)).ToList();
            Assert.True(extraFiles.Count == 0, $"left over: {string.Join(", ", extraFiles)} after:{chain}");
            var extraFolders = fs.Directories.Where(p => !foldersBefore.Contains(p)).ToList();
            Assert.True(extraFolders.Count == 0, $"folders left over: {string.Join(", ", extraFolders)} after:{chain}");
            var goneFolders = foldersBefore.Where(p => !fs.Directories.Contains(p)).ToList();
            Assert.True(goneFolders.Count == 0, $"folders not back: {string.Join(", ", goneFolders)} after:{chain}");
        });
    }


    /// <summary>One operation on whatever is there now; the line says what it was, for the failure message.</summary>
    private static string Step(Random random, FakeFileSystem fs, BatchExecutor batch, FileOperationService service) {
        var folders = fs.Directories.Where(d => d.Length > 4).OrderBy(d => d, StringComparer.Ordinal).ToList();
        string folder = random.Pick(folders);
        var files = fs.Files.Keys
            .Where(f => string.Equals(Path.GetDirectoryName(f), folder, StringComparison.OrdinalIgnoreCase))
            .OrderBy(f => f, StringComparer.Ordinal)
            .ToList();
        var some = files.Where(_ => random.Chance(0.5)).ToList();
        string target = random.Pick(folders);
        var answer = random.Pick(_answers);

        string what;
        Action run;
        switch (random.Next(8)) {
            case 0:
                what = $"copy [{string.Join(", ", some)}] -> {target} ({answer})";
                run = () => batch.CopyMany(some, target, new FakeConflictResolver(answer));
                break;
            case 1:
                what = $"move [{string.Join(", ", some)}] -> {target} ({answer})";
                run = () => batch.MoveMany(some, target, new FakeConflictResolver(answer));
                break;
            case 2:
                what = $"recycle [{string.Join(", ", some)}]";
                run = () => batch.DeleteManyAsync(some, permanent: false, CancellationToken.None).GetAwaiter().GetResult();
                break;
            case 3 when files.Count > 0:
                string one = random.Pick(files);
                string name = random.Chance(0.3) ? Path.GetFileName(random.Pick(files)) : $"n{random.Next(50)}.txt";
                what = $"rename {one} -> {name}";
                run = () => service.Rename(one, name);
                break;
            case 4 when some.Count > 1:
                // The first takes the second's name, the rest get new ones.
                var renames = some.Select((path, i) => (path, i == 0 ? Path.GetFileName(some[1]) : $"m{random.Next(50)}-{i}.txt")).ToList();
                what = $"rename many [{string.Join(", ", renames.Select(r => $"{r.path} -> {r.Item2}"))}]";
                run = () => service.RenameMany(renames);
                break;
            case 5:
                what = $"new folder in {folder}";
                run = () => service.CreateNewFolder(folder, "New folder");
                break;
            case 6:
                what = $"new file in {folder}";
                run = () => service.CreateFile(folder, "pasted.txt", new[] { (byte)random.Next(256) });
                break;
            default:
                if (folder.Length <= 6 || string.Equals(target, folder, StringComparison.OrdinalIgnoreCase)
                    || target.StartsWith(folder + "\\", StringComparison.OrdinalIgnoreCase)) {
                    return "(nothing)";
                }
                what = $"move folder {folder} -> {target} ({answer})";
                run = () => batch.MoveMany(new[] { folder }, target, new FakeConflictResolver(answer));
                break;
        }

        try {
            run();
        } catch (Exception ex) when (ex is IOException or ArgumentException or InvalidOperationException) {
            // An operation may refuse; what it left is judged at the end.
            what += $"  => refused: {ex.GetType().Name}: {ex.Message}";
        }

        return what;
    }
}
