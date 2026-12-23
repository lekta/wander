using System.Text;
using Wander.Core.FileSystem;
using Wander.Core.Logging;
using Wander.Core.Operations;
using Wander.Core.Tests.Fakes;
using Wander.Core.Undo;

namespace Wander.Core.Tests;

/// <summary>
/// The .sfz path edit inside a move or copy batch: written after the move by
/// the actual place, undone in the move's step, refused - touching nothing -
/// when the file changed since.
/// </summary>
public class SfzRelinkOperationTests {
    private const string Sfz = @"C:\lib\Piano.sfz";
    private const string Moved = @"C:\dst\Piano.sfz";
    private const string Text = "<control>\r\ndefault_path=smp\\\r\n<region> sample=a.wav key=60\r\n";
    private const string Edited = "<control>\r\ndefault_path=..\\lib\\smp\\\r\n<region> sample=a.wav key=60\r\n";

    private readonly FakeFileSystem _fs = new();
    private readonly UndoService _undo = new();
    private readonly BatchExecutor _batch;


    public SfzRelinkOperationTests() {
        _batch = new BatchExecutor(_fs, new FakeRecycleBin(_fs), _undo, new OperationTracker(TimeSpan.Zero), NullLogger.Instance);
        _fs.Directories.Add(@"C:\lib");
        _fs.Directories.Add(@"C:\lib\smp");
        _fs.Directories.Add(@"C:\dst");
        _fs.Files[Sfz] = Bytes(Text);
        _fs.Files[@"C:\lib\smp\a.wav"] = new byte[] { 1 };
    }


    private static byte[] Bytes(string s) => Encoding.UTF8.GetBytes(s);


    private string At(string path) => Encoding.UTF8.GetString(_fs.Files[path]);


    [Fact]
    public void Move_EditsAtTheNewPlace_UndoGivesBackEveryByte() {
        var results = _batch.MoveMany(new[] { Sfz }, @"C:\dst", new FakeConflictResolver());

        Assert.Equal(BatchItemStatus.Ok, results.Single().Status);
        Assert.Equal(Edited, At(Moved));
        Assert.Equal(1, _undo.Depth);

        _undo.Undo();

        Assert.Equal(Bytes(Text), _fs.Files[Sfz]);
        Assert.False(_fs.Files.ContainsKey(Moved));
        Assert.Contains(@"C:\lib\smp\a.wav", _fs.Files.Keys);
    }


    [Fact]
    public void ChangedAfterTheMove_UndoRefuses_NothingTouched() {
        _batch.MoveMany(new[] { Sfz }, @"C:\dst", new FakeConflictResolver());
        _fs.Files[Moved] = Bytes("edited by hand");
        int calls = _fs.CallLog.Count;

        Assert.Throws<SfzChangedException>(() => _undo.Undo());

        Assert.Equal("edited by hand", At(Moved));
        Assert.False(_fs.Files.ContainsKey(Sfz));
        Assert.DoesNotContain(_fs.CallLog.Skip(calls), c => c.StartsWith("MoveEntry", StringComparison.Ordinal) || c.StartsWith("ReplaceAtomic", StringComparison.Ordinal));
    }


    [Fact]
    public void OldPlaceTaken_UndoRefuses_NothingTouched() {
        _batch.MoveMany(new[] { Sfz }, @"C:\dst", new FakeConflictResolver());
        _fs.Files[Sfz] = Bytes("new file");

        Assert.Throws<SfzChangedException>(() => _undo.Undo());

        Assert.Equal(Edited, At(Moved));
    }


    [Fact]
    public void UndoStoppedAfterTheBytes_IsTriedAgain() {
        // The bytes already went back, the move back did not: the next try accepts the old bytes.
        _batch.MoveMany(new[] { Sfz }, @"C:\dst", new FakeConflictResolver());
        _fs.Files[Moved] = Bytes(Text);

        _undo.Undo();

        Assert.Equal(Bytes(Text), _fs.Files[Sfz]);
    }


    [Fact]
    public void RenamedOnConflict_EditsTheActualFile() {
        _fs.Files[Moved] = Bytes("other");

        _batch.MoveMany(new[] { Sfz }, @"C:\dst", new FakeConflictResolver(ConflictResolution.Rename));

        Assert.Equal("other", At(Moved));
        string landed = _fs.Files.Keys.Single(k => k.StartsWith(@"C:\dst\Piano (", StringComparison.OrdinalIgnoreCase));
        Assert.Equal(Edited, At(landed));
    }


    [Fact]
    public void Copy_EditsTheCopy_OriginalUntouched_UndoRemovesTheCopy() {
        _batch.CopyMany(new[] { Sfz }, @"C:\dst", new FakeConflictResolver());

        Assert.Equal(Bytes(Text), _fs.Files[Sfz]);
        Assert.Equal(Edited, At(Moved));

        _undo.Undo();

        Assert.False(_fs.Files.ContainsKey(Moved));
        Assert.Equal(Bytes(Text), _fs.Files[Sfz]);
    }


    [Fact]
    public void FolderWithAReferenceOutside_IsEdited_AndUndone() {
        _fs.Directories.Add(@"C:\lib\Programs");
        _fs.Files[@"C:\lib\Programs\Harp.sfz"] = Bytes("<region> sample=../smp/a.wav\n");

        _batch.MoveMany(new[] { @"C:\lib\Programs" }, @"C:\dst", new FakeConflictResolver());

        Assert.Equal("<control>\ndefault_path=../../lib/Programs/\n<region> sample=../smp/a.wav\n", At(@"C:\dst\Programs\Harp.sfz"));

        _undo.Undo();

        Assert.Equal("<region> sample=../smp/a.wav\n", At(@"C:\lib\Programs\Harp.sfz"));
    }


    [Fact]
    public void Problem_DefaultCancelsTheBatch_NothingMoves() {
        _fs.Files[Sfz] = Bytes("#define $P smp\n<control>\ndefault_path=$P/\n<region> sample=a.wav\n");
        var resolver = new FakeConflictResolver();

        var results = _batch.MoveMany(new[] { Sfz, @"C:\lib\smp\a.wav" }, @"C:\dst", resolver);

        Assert.Single(resolver.RelinkAsked);
        Assert.All(results, r => Assert.Equal(BatchItemStatus.Cancelled, r.Status));
        Assert.True(_fs.Files.ContainsKey(Sfz));
        Assert.Equal(0, _undo.Depth);
    }


    [Fact]
    public void Problem_Agreed_MovesWithoutTheEdit() {
        byte[] text = Bytes("#define $P smp\n<control>\ndefault_path=$P/\n<region> sample=a.wav\n");
        _fs.Files[Sfz] = text;

        _batch.MoveMany(new[] { Sfz }, @"C:\dst", new FakeConflictResolver { WithoutRelink = true });

        Assert.Equal(text, _fs.Files[Moved]);
    }


    [Fact]
    public void WriteFails_FileMovedAsItWas_UndoMovesItBack() {
        _fs.ReplaceFailures.Add(Moved);

        var results = _batch.MoveMany(new[] { Sfz }, @"C:\dst", new FakeConflictResolver());

        Assert.Equal(BatchItemStatus.Ok, results.Single().Status);
        Assert.Equal(Bytes(Text), _fs.Files[Moved]);

        _undo.Undo();

        Assert.Equal(Bytes(Text), _fs.Files[Sfz]);
    }


    [Fact]
    public void NoSfz_NothingRead() {
        _fs.Files[@"C:\lib\x.txt"] = new byte[] { 1 };

        _batch.MoveMany(new[] { @"C:\lib\x.txt" }, @"C:\dst", new FakeConflictResolver());

        Assert.DoesNotContain(_fs.CallLog, c => c.StartsWith("Read", StringComparison.Ordinal) || c.StartsWith("ReplaceAtomic", StringComparison.Ordinal));
    }


    [Fact]
    public void RedirectedUndo_MovesBackIntoTheOtherFolder_WithTheOldBytes() {
        _fs.Files.Remove(Sfz);
        _fs.Files[Moved] = Bytes(Edited);
        _fs.Directories.Add(@"C:\other");
        IUndoableAction action = new SfzRelinkAction(_fs, new MoveAction(_fs, Sfz, Moved), Sfz,
            new[] { new SfzRewrite(Moved, Bytes(Text), Bytes(Edited)) });

        var redirected = action.Redirected(new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase) { [@"C:\lib"] = @"C:\other" });
        redirected.Undo();

        Assert.Equal(Bytes(Text), _fs.Files[@"C:\other\Piano.sfz"]);
        Assert.Equal(new[] { @"C:\other\Piano.sfz" }, redirected.PathsAfterUndo);
    }


    [Fact]
    public void SfzAndItsSamples_MovedAsSeparateItems_PlanTogether_NoEdit() {
        _batch.MoveMany(new[] { Sfz, @"C:\lib\smp" }, @"C:\dst", new FakeConflictResolver());

        Assert.Equal(Bytes(Text), _fs.Files[Moved]);
        Assert.Contains(@"C:\dst\smp\a.wav", _fs.Files.Keys);
    }
}
