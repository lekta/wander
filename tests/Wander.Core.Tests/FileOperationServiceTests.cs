using Wander.Core.FileSystem;
using Wander.Core.Logging;
using Wander.Core.Operations;
using Wander.Core.Tests.Fakes;
using Wander.Core.Undo;

namespace Wander.Core.Tests;

public class FileOperationServiceTests {
    // --- Paths reused across cases ------------------------------------
    private const string FileA = @"C:\a.txt";
    private const string FileB = @"C:\b.txt";
    private const string FileMissing = @"C:\missing";
    private const string DirSrc = @"C:\src";
    private const string DirDst = @"C:\dst";
    private const string DirX = @"C:\dir";
    private const string XGenericTarget = @"C:\x";

    private const string FileBRenamed = @"C:\b.txt";  // alias for the rename test
    private const string RenamedNewName = "b.txt";
    private const string RenamedRevertName = "a.txt";

    private const string BaseFolder = @"C:\base";
    private const string NewFolderName = "new";
    private const string NewFolderPath = @"C:\base\new";


    private static (FileOperationService Ops, FakeFileSystem Fs, FakeRecycleBin Bin, UndoService Undo) Setup() {
        var fs = new FakeFileSystem();
        var bin = new FakeRecycleBin(fs);
        var undo = new UndoService();
        var tracker = new OperationTracker();
        var ops = new FileOperationService(fs, bin, undo, tracker, NullLogger.Instance, _ => VolumeKind.Fixed);
        return (ops, fs, bin, undo);
    }


    [Fact]
    public async Task CopyFromARemovableVolume_IsVerified_ByTheVolumeKindGiven() {
        // Audit 2026-11-18, T5: the kind of the source's volume came from the
        // locator, and without a provider the copy off a flash drive went
        // unchecked; it is a parameter now.
        var fs = new FakeFileSystem();
        var ops = new FileOperationService(
            fs, new FakeRecycleBin(fs), new UndoService(), new OperationTracker(), NullLogger.Instance,
            path => path.StartsWith(@"E:\", StringComparison.OrdinalIgnoreCase) ? VolumeKind.Removable : VolumeKind.Fixed);
        fs.Files[@"E:\DCIM\a.jpg"] = new byte[10];
        fs.Files[FileA] = new byte[10];
        fs.Directories.Add(DirDst);

        var results = await ops.CopyManyAsync(new[] { @"E:\DCIM\a.jpg", FileA }, DirDst, new FakeConflictResolver());

        Assert.Equal(new[] { true, false }, results.Select(r => r.Verified));
    }

    [Fact]
    public void Copy_File_CallsCopyFile() {
        var (ops, fs, _, _) = Setup();
        fs.Files[FileA] = new byte[] { 1, 2, 3 };

        ops.Copy(FileA, FileB);

        Assert.Contains($"CopyFile:{FileA}->{FileB}:False", fs.CallLog);
    }

    [Fact]
    public void Copy_Directory_CallsCopyDirectory() {
        var (ops, fs, _, _) = Setup();
        fs.Directories.Add(DirSrc);

        ops.Copy(DirSrc, DirDst);

        Assert.Contains($"CopyDirectory:{DirSrc}->{DirDst}:False", fs.CallLog);
    }

    [Fact]
    public void Copy_MissingSource_Throws() {
        var (ops, _, _, _) = Setup();

        Assert.Throws<FileNotFoundException>(() => ops.Copy(FileMissing, XGenericTarget));
    }

    [Fact]
    public void Delete_File_RoutesToRecycleBin() {
        var (ops, fs, bin, _) = Setup();
        fs.Files[FileA] = new byte[0];

        ops.Delete(FileA);

        Assert.Contains($"Recycle:{FileA}", bin.CallLog);
        Assert.DoesNotContain($"DeleteFile:{FileA}", fs.CallLog);
    }

    [Fact]
    public void Delete_Directory_RoutesToRecycleBin() {
        var (ops, fs, bin, _) = Setup();
        fs.Directories.Add(DirX);

        ops.Delete(DirX);

        Assert.Contains($"Recycle:{DirX}", bin.CallLog);
        Assert.DoesNotContain($"DeleteDirectory:{DirX}:True", fs.CallLog);
    }

    [Fact]
    public void PermanentDelete_File_BypassesRecycleBin() {
        var (ops, fs, bin, _) = Setup();
        fs.Files[FileA] = new byte[0];

        ops.PermanentDelete(FileA);

        Assert.Contains($"DeleteFile:{FileA}", fs.CallLog);
        Assert.Empty(bin.CallLog);
    }

    [Fact]
    public void PermanentDelete_Directory_BypassesRecycleBin() {
        var (ops, fs, bin, _) = Setup();
        fs.Directories.Add(DirX);

        ops.PermanentDelete(DirX);

        Assert.Contains($"DeleteTreeForGood:{DirX}", fs.CallLog);
        Assert.Empty(bin.CallLog);
    }

    [Fact]
    public void PermanentDelete_Directory_WithReadOnlyInside_GoesWhole() {
        var (ops, fs, _, _) = Setup();
        fs.Directories.Add(DirX);
        string inside = Path.Combine(DirX, "ro.txt");
        fs.Files[inside] = new byte[] { 1 };
        fs.ReadOnly.Add(inside);

        ops.PermanentDelete(DirX);

        Assert.False(fs.DirectoryExists(DirX));
        Assert.False(fs.FileExists(inside));
    }

    [Fact]
    public void PermanentDelete_KeepsUnrelatedHistory() {
        var (ops, fs, _, undo) = Setup();
        fs.Files[FileA] = new byte[0];
        fs.Files[FileB] = new byte[0];

        ops.Rename(FileA, "renamed.txt");
        Assert.Equal(1, undo.Depth);

        ops.PermanentDelete(FileB);
        Assert.Equal(1, undo.Depth);
        Assert.True(undo.CanUndo);
    }

    [Fact]
    public void PermanentDelete_ForgetsTheChainThatLedToIt() {
        // Renamed, then moved, then deleted for good: neither step has
        // anything left to undo. The rename before and after stay.
        var (ops, fs, _, undo) = Setup();
        fs.Files[FileA] = new byte[0];
        fs.Files[FileB] = new byte[0];
        fs.Directories.Add(DirDst);
        ops.Rename(FileB, "first.txt");
        ops.Rename(FileA, "renamed.txt");
        ops.Move(@"C:\renamed.txt", @"C:\dst\renamed.txt");
        ops.CreateFolder(BaseFolder, NewFolderName);

        ops.PermanentDelete(@"C:\dst\renamed.txt");

        Assert.Equal(2, undo.Depth);
        Assert.Equal($"Create '{NewFolderName}'", undo.NextDescription);
        undo.Undo();
        Assert.Equal("Rename to 'first.txt'", undo.NextDescription);
    }

    [Fact]
    public void Move_CallsMoveEntry() {
        var (ops, fs, _, _) = Setup();
        fs.Files[FileA] = new byte[0];

        ops.Move(FileA, FileB);

        Assert.Contains($"MoveEntry:{FileA}->{FileB}", fs.CallLog);
    }

    [Fact]
    public void Rename_EmptyName_Throws() {
        var (ops, _, _, _) = Setup();

        Assert.Throws<ArgumentException>(() => ops.Rename(FileA, " "));
    }

    [Theory]
    [InlineData(@"..\a.txt")]
    [InlineData(@"E:\a.txt")]
    [InlineData("a/b")]
    [InlineData("CON")]
    public void Rename_ANameThatIsNoName_IsRefused_AndNothingMoves(string newName) {
        // Pasted into F2: a separator, a drive or a device is not a name,
        // and Path.Combine would take the file somewhere else.
        var (ops, fs, _, undo) = Setup();
        fs.Files[FileA] = new byte[0];

        var refused = Assert.Throws<InvalidNameException>(() => ops.Rename(FileA, newName));

        Assert.Equal(newName, refused.Name);
        Assert.True(fs.Files.ContainsKey(FileA));
        Assert.DoesNotContain(fs.CallLog, line => line.StartsWith("Rename:", StringComparison.Ordinal));
        Assert.Equal(0, undo.Depth);
    }

    [Theory]
    [InlineData(@"..\Ship.png")]
    [InlineData(@"E:\Ship.png")]
    [InlineData("a/b")]
    [InlineData("CON")]
    public void RenameMany_ANameThatIsNoName_IsRefused_AndTheCompanionsStay(string newName) {
        var (ops, fs, _, undo) = Setup();
        fs.Files[MainAsset] = new byte[0];
        fs.Files[MetaAsset] = new byte[0];

        Assert.Throws<InvalidNameException>(() => ops.RenameMany(new[] { (MainAsset, newName), (MetaAsset, newName + ".meta") }));

        Assert.True(fs.Files.ContainsKey(MainAsset));
        Assert.True(fs.Files.ContainsKey(MetaAsset));
        Assert.Empty(fs.CallLog);
        Assert.Equal(0, undo.Depth);
    }

    [Fact]
    public void Rename_TrailingDotAndSpace_AreDropped_AsWindowsDropsThem() {
        var (ops, fs, _, undo) = Setup();
        fs.Files[FileA] = new byte[0];

        ops.Rename(FileA, "b.txt. ");

        Assert.True(fs.Files.ContainsKey(FileB));
        undo.Undo();
        Assert.True(fs.Files.ContainsKey(FileA));
    }

    // --- RenameMany (a file plus its companion sidecars) ---------------

    private const string MainAsset = @"C:\assets\Sprite.png";
    private const string MetaAsset = @"C:\assets\Sprite.png.meta";


    [Fact]
    public void RenameMany_RenamesEveryMemberOfTheGroup() {
        var (ops, fs, _, _) = Setup();
        fs.Files[MainAsset] = new byte[0];
        fs.Files[MetaAsset] = new byte[0];

        ops.RenameMany(new[] { (MainAsset, "Ship.png"), (MetaAsset, "Ship.png.meta") });

        Assert.True(fs.Files.ContainsKey(@"C:\assets\Ship.png"));
        Assert.True(fs.Files.ContainsKey(@"C:\assets\Ship.png.meta"));
    }

    [Fact]
    public void RenameMany_LandsAsOneUndoStep() {
        var (ops, fs, _, undo) = Setup();
        fs.Files[MainAsset] = new byte[0];
        fs.Files[MetaAsset] = new byte[0];

        ops.RenameMany(new[] { (MainAsset, "Ship.png"), (MetaAsset, "Ship.png.meta") });
        Assert.Equal(1, undo.Depth);

        undo.Undo();
        Assert.True(fs.Files.ContainsKey(MainAsset));
        Assert.True(fs.Files.ContainsKey(MetaAsset));
    }

    [Fact]
    public void RenameMany_RollsBack_WhenAMemberFails() {
        // Half a renamed group is the exact breakage this feature exists to
        // prevent — a failure must leave the folder as it was.
        var (ops, fs, _, undo) = Setup();
        fs.Files[MainAsset] = new byte[0];
        fs.Files[MetaAsset] = new byte[0];
        fs.RenameFailures.Add(MetaAsset);

        Assert.Throws<IOException>(() => ops.RenameMany(new[] { (MainAsset, "Ship.png"), (MetaAsset, "Ship.png.meta") }));

        Assert.True(fs.Files.ContainsKey(MainAsset));
        Assert.False(fs.Files.ContainsKey(@"C:\assets\Ship.png"));
        Assert.Equal(0, undo.Depth);
    }

    [Fact]
    public void RenameMany_AWayBackThatFails_LeavesWhatStayedNewOnTheStack() {
        // Audit 2026-11-18, F12: the third member fails, and putting the
        // first back fails too. The first keeps its new name - and Ctrl+Z
        // has it; the error says how many and keeps the first failure.
        var (ops, fs, _, undo) = Setup();
        fs.Files[@"C:\shoot\1.jpg"] = new byte[0];
        fs.Files[@"C:\shoot\2.jpg"] = new byte[0];
        fs.Files[@"C:\shoot\3.jpg"] = new byte[0];
        fs.RenameFailures.Add(@"C:\shoot\3.jpg");
        fs.RenameFailures.Add(@"C:\shoot\a.jpg");

        var error = Assert.Throws<RenameSplitException>(() => ops.RenameMany(new[] {
            (@"C:\shoot\1.jpg", "a.jpg"), (@"C:\shoot\2.jpg", "b.jpg"), (@"C:\shoot\3.jpg", "c.jpg"),
        }));

        Assert.Equal(1, error.StillNew);
        Assert.Contains("Rename refused: C:\\shoot\\3.jpg", error.InnerException!.Message, StringComparison.Ordinal);
        Assert.True(fs.Files.ContainsKey(@"C:\shoot\a.jpg"));
        Assert.True(fs.Files.ContainsKey(@"C:\shoot\2.jpg"));
        Assert.True(fs.Files.ContainsKey(@"C:\shoot\3.jpg"));
        var left = Assert.Single(undo.Next!.Steps);
        Assert.Equal(new[] { @"C:\shoot\a.jpg" }, left.PathsBeforeUndo);

        fs.RenameFailures.Remove(@"C:\shoot\a.jpg");
        undo.Undo();

        Assert.True(fs.Files.ContainsKey(@"C:\shoot\1.jpg"));
        Assert.Equal(0, undo.Depth);
    }

    [Fact]
    public void RenameMany_WithOneItem_BehavesLikeRename() {
        var (ops, fs, _, undo) = Setup();
        fs.Files[FileA] = new byte[0];

        ops.RenameMany(new[] { (FileA, RenamedNewName) });

        Assert.Contains($"Rename:{FileA}->{RenamedNewName}", fs.CallLog);
        Assert.Equal(1, undo.Depth);
    }

    [Fact]
    public void RenameMany_EmptyName_Throws_BeforeTouchingAnything() {
        var (ops, fs, _, _) = Setup();
        fs.Files[MainAsset] = new byte[0];

        Assert.Throws<ArgumentException>(() => ops.RenameMany(new[] { (MainAsset, "Ship.png"), (MetaAsset, " ") }));
        Assert.Empty(fs.CallLog);
    }


    // --- RenameMany: members trading names (the batch-rename window) ---

    private const string BatchA = @"C:\batch\a.txt";
    private const string BatchB = @"C:\batch\b.txt";
    private const string BatchC = @"C:\batch\c.txt";


    [Fact]
    public void RenameMany_Swap_GoesThroughAScratchName_AndLandsRight() {
        var (ops, fs, _, undo) = Setup();
        fs.Files[BatchA] = new byte[] { 1 };
        fs.Files[BatchB] = new byte[] { 2 };

        ops.RenameMany(new[] { (BatchA, "b.txt"), (BatchB, "a.txt") }, "Rename 2 items");

        Assert.Equal(new byte[] { 1 }, fs.Files[BatchB]);
        Assert.Equal(new byte[] { 2 }, fs.Files[BatchA]);
        // a parked, b moved, a unparked - and nothing else left behind.
        Assert.Equal(3, fs.CallLog.Count(line => line.StartsWith("Rename:", StringComparison.Ordinal)));
        Assert.Equal(2, fs.Files.Count);
        Assert.DoesNotContain(fs.Files.Keys, path => path.EndsWith(TransientFiles.ReplaceSuffix, StringComparison.Ordinal));
        Assert.Equal("Rename 2 items", undo.NextDescription);
    }

    [Fact]
    public void RenameMany_Swap_UndoesAsOneStep_BackToTheStart() {
        var (ops, fs, _, undo) = Setup();
        fs.Files[BatchA] = new byte[] { 1 };
        fs.Files[BatchB] = new byte[] { 2 };
        ops.RenameMany(new[] { (BatchA, "b.txt"), (BatchB, "a.txt") });

        Assert.Equal(1, undo.Depth);
        undo.Undo();

        Assert.Equal(new byte[] { 1 }, fs.Files[BatchA]);
        Assert.Equal(new byte[] { 2 }, fs.Files[BatchB]);
        Assert.Equal(2, fs.Files.Count);
    }

    [Fact]
    public void RenameMany_Shift_ParksOnlyWhatHasToWait() {
        // 1 -> 2 -> 3: "c" moves out of the way by itself if it goes first;
        // in list order it goes last, so a and b each wait for their name.
        var (ops, fs, _, _) = Setup();
        fs.Files[BatchA] = new byte[] { 1 };
        fs.Files[BatchB] = new byte[] { 2 };
        fs.Files[BatchC] = new byte[] { 3 };

        ops.RenameMany(new[] { (BatchA, "b.txt"), (BatchB, "c.txt"), (BatchC, "d.txt") });

        Assert.Equal(new byte[] { 1 }, fs.Files[BatchB]);
        Assert.Equal(new byte[] { 2 }, fs.Files[BatchC]);
        Assert.Equal(new byte[] { 3 }, fs.Files[@"C:\batch\d.txt"]);
        Assert.Equal(3, fs.Files.Count);
        // a and b parked and unparked (4 renames), c straight (1).
        Assert.Equal(5, fs.CallLog.Count(line => line.StartsWith("Rename:", StringComparison.Ordinal)));
    }

    [Fact]
    public void RenameMany_WithoutCollisions_NeverParks() {
        var (ops, fs, _, _) = Setup();
        fs.Files[BatchA] = new byte[] { 1 };
        fs.Files[BatchB] = new byte[] { 2 };

        ops.RenameMany(new[] { (BatchA, "x.txt"), (BatchB, "y.txt") });

        Assert.Equal(2, fs.CallLog.Count(line => line.StartsWith("Rename:", StringComparison.Ordinal)));
    }

    [Fact]
    public void RenameMany_Swap_RollsBackTheScratchStep_WhenALaterMemberFails() {
        var (ops, fs, _, undo) = Setup();
        fs.Files[BatchA] = new byte[] { 1 };
        fs.Files[BatchB] = new byte[] { 2 };
        fs.RenameFailures.Add(BatchB);

        Assert.Throws<IOException>(() => ops.RenameMany(new[] { (BatchA, "b.txt"), (BatchB, "a.txt") }));

        Assert.Equal(new byte[] { 1 }, fs.Files[BatchA]);
        Assert.Equal(new byte[] { 2 }, fs.Files[BatchB]);
        Assert.Equal(2, fs.Files.Count);
        Assert.Equal(0, undo.Depth);
    }


    [Fact]
    public void RenameMany_AHeldFile_IsWaitedFor_ThenRenamed() {
        var fs = new FakeFileSystem();
        var probe = new FakeBusyProbe();
        var pauses = new List<TimeSpan>();
        var held = new HeldPaths(new PathClaims(), probe, newWait: () => new BusyWait(pauses.Add));
        var ops = new FileOperationService(fs, new FakeRecycleBin(fs), new UndoService(), new OperationTracker(), NullLogger.Instance, _ => VolumeKind.Fixed, held);
        fs.Files[FileA] = new byte[] { 1 };
        probe.HeldFor[FileA] = 1;

        ops.RenameMany(new[] { (FileA, RenamedNewName) });

        Assert.True(fs.FileExists(FileB));
        Assert.Single(pauses);
    }

    [Fact]
    public void RenameMany_AFileAnotherOperationIsWorkingOn_IsRefusedByName_AndNothingMoves() {
        var fs = new FakeFileSystem();
        var claims = new PathClaims();
        var ops = new FileOperationService(
            fs, new FakeRecycleBin(fs), new UndoService(), new OperationTracker(), NullLogger.Instance, _ => VolumeKind.Fixed, new HeldPaths(claims));
        fs.Files[FileA] = new byte[] { 1 };
        fs.Files[DirX + @"\c.txt"] = new byte[] { 2 };
        using var copy = claims.Claim(new[] { FileA }, ClaimKind.UserOperation, OperationVerbs.Copy);

        Assert.Throws<ClaimedByOperationException>(() =>
            ops.RenameMany(new[] { (DirX + @"\c.txt", "d.txt"), (FileA, RenamedNewName) }));

        Assert.True(fs.FileExists(FileA));
        Assert.True(fs.FileExists(DirX + @"\c.txt"));
    }

    [Fact]
    public void CreateFolder_CombinesPath() {
        var (ops, fs, _, _) = Setup();

        ops.CreateFolder(BaseFolder, NewFolderName);

        Assert.Contains($"CreateNewDirectory:{NewFolderPath}", fs.CallLog);
    }

    [Fact]
    public void CreateFolder_InTheWindowsTree_Refused() {
        var (ops, fs, _, undo) = Setup();
        string system = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32");

        Assert.Throws<IOException>(() => ops.CreateFolder(system, NewFolderName));
        Assert.DoesNotContain(fs.CallLog, call => call.Contains("Directory:", StringComparison.Ordinal));
        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void CreateFolder_APathTakenByAFolder_Refused_AndNothingToUndo() {
        // Audit 2026-11-18, F10: "created" and then undone, somebody else's
        // folder would have gone to the bin with all it holds.
        var (ops, fs, bin, undo) = Setup();
        fs.Directories.Add(NewFolderPath);
        fs.Files[Path.Combine(NewFolderPath, "theirs.txt")] = new byte[] { 1 };

        Assert.Throws<IOException>(() => ops.CreateFolder(BaseFolder, NewFolderName));

        Assert.False(undo.CanUndo);
        Assert.Empty(bin.CallLog);
        Assert.True(fs.Files.ContainsKey(Path.Combine(NewFolderPath, "theirs.txt")));
    }

    [Fact]
    public void CreateFolder_APathTakenByAFile_Refused_AndNothingToUndo() {
        var (ops, fs, _, undo) = Setup();
        fs.Files[NewFolderPath] = new byte[] { 1 };

        Assert.Throws<IOException>(() => ops.CreateFolder(BaseFolder, NewFolderName));

        Assert.False(undo.CanUndo);
        Assert.True(fs.Files.ContainsKey(NewFolderPath));
    }

    [Fact]
    public void CreateNewFolder_AFileWithTheName_GetsTheNextNumber() {
        // A file "New folder" without an extension: Explorer makes "New
        // folder (2)", and so does Wander now - the old loop asked about
        // folders only, and the create failed.
        var (ops, fs, _, undo) = Setup();
        fs.Files[@"C:\base\New folder"] = new byte[] { 1 };

        string made = ops.CreateNewFolder(BaseFolder, "New folder");

        Assert.Equal(@"C:\base\New folder (2)", made);
        Assert.Contains(made, fs.Directories);
        Assert.Equal(new[] { made }, undo.Next!.PathsBeforeUndo);
    }

    [Fact]
    public void CreateNewFolder_TakesTheFirstGap_AsExplorerDoes() {
        var (ops, fs, _, _) = Setup();
        fs.Directories.Add(@"C:\base\New folder");
        fs.Directories.Add(@"C:\base\New folder (3)");

        Assert.Equal(@"C:\base\New folder (2)", ops.CreateNewFolder(BaseFolder, "New folder"));
        Assert.Equal(@"C:\base\New folder (4)", ops.CreateNewFolder(BaseFolder, "New folder"));
    }


    // --- Undo round-trips ---------------------------------------------

    [Fact]
    public void Rename_PushesUndo_ThatReversesTheRename() {
        var (ops, fs, _, undo) = Setup();
        fs.Files[FileA] = new byte[0];

        ops.Rename(FileA, RenamedNewName);
        Assert.True(undo.CanUndo);

        undo.Undo();
        Assert.Contains($"Rename:{FileBRenamed}->{RenamedRevertName}", fs.CallLog);
    }

    [Fact]
    public void Delete_PushesUndo_ThatRestoresViaRecycleBin() {
        var (ops, fs, bin, undo) = Setup();
        fs.Files[FileA] = new byte[] { 1, 2, 3 };

        ops.Delete(FileA);
        Assert.True(undo.CanUndo);
        Assert.False(fs.FileExists(FileA));

        undo.Undo();
        Assert.Contains($"Restore:{FileA}", bin.CallLog);
        Assert.True(fs.FileExists(FileA));
    }

    [Fact]
    public void Delete_TheBinTookItWithNothingToFindItBy_PushesNoStepThatCouldOnlyFail() {
        var (ops, fs, bin, undo) = Setup();
        fs.Files[FileA] = new byte[] { 1 };
        bin.Untraceable.Add(FileA);

        ops.Delete(FileA);

        Assert.False(undo.CanUndo);
    }

    [Fact]
    public void CreateFolder_PushesUndo_ThatRecyclesTheNewFolder() {
        var (ops, fs, bin, undo) = Setup();

        ops.CreateFolder(BaseFolder, NewFolderName);
        Assert.Contains(NewFolderPath, fs.Directories);

        undo.Undo();
        Assert.Contains($"Recycle:{NewFolderPath}", bin.CallLog);
        Assert.DoesNotContain(NewFolderPath, fs.Directories);
    }


    // --- A file made of the clipboard's text or picture (PLAN X) --------

    [Fact]
    public void CreateFile_WritesTheBytes_UnderTheNameAsked() {
        var (ops, fs, _, _) = Setup();
        fs.Directories.Add(BaseFolder);

        string made = ops.CreateFile(BaseFolder, "Текст.txt", new byte[] { 1, 2 });

        Assert.Equal(@"C:\base\Текст.txt", made);
        Assert.Equal(new byte[] { 1, 2 }, fs.Files[made]);
    }

    [Fact]
    public void CreateFile_NameTaken_TheNextNumber() {
        var (ops, fs, _, _) = Setup();
        fs.Directories.Add(BaseFolder);
        fs.Files[@"C:\base\Текст.txt"] = new byte[1];
        fs.Files[@"C:\base\Текст (1).txt"] = new byte[1];

        Assert.Equal(@"C:\base\Текст (2).txt", ops.CreateFile(BaseFolder, "Текст.txt", new byte[1]));
    }

    [Fact]
    public void CreateFile_PushesUndo_ThatRecyclesTheFile() {
        var (ops, fs, bin, undo) = Setup();
        fs.Directories.Add(BaseFolder);

        string made = ops.CreateFile(BaseFolder, "Изображение.png", new byte[1]);
        undo.Undo();

        Assert.Contains($"Recycle:{made}", bin.CallLog);
        Assert.False(fs.FileExists(made));
    }

    [Fact]
    public void CreateFile_InTheWindowsTree_Refused() {
        var (ops, fs, _, undo) = Setup();
        string system = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.Windows), "System32");

        Assert.Throws<IOException>(() => ops.CreateFile(system, "Текст.txt", new byte[1]));
        Assert.DoesNotContain(fs.CallLog, call => call.StartsWith("WriteNew:", StringComparison.Ordinal));
        Assert.False(undo.CanUndo);
    }
}
