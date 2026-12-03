using Wander.Core.FileSystem;
using Wander.Core.Search;

namespace Wander.Core.Tests;

public class ResultsCensusTests {
    private const string Root = @"C:\root";


    private static FileSystemEntry File(string path, long size) {
        return new FileSystemEntry(Path.GetFileName(path), path, EntryKind.File, size, DateTime.UnixEpoch, false, false, false, false);
    }

    private static FileSystemEntry Folder(string path) {
        return new FileSystemEntry(Path.GetFileName(path), path, EntryKind.Directory, null, DateTime.UnixEpoch, false, false, false, false);
    }


    [Fact]
    public void Of_CountsTheRowsFound_NotWhatTheFoldersHold() {
        var stats = ResultsCensus.Of(new[] {
            File(@"C:\root\a.txt", 10),
            File(@"C:\root\sub\b.TXT", 20),
            File(@"C:\root\sub\deep\c.jpg", 500),
            Folder(@"C:\root\other"),
        }, Root);

        Assert.Equal((3, 1, 530L), (stats.Files, stats.Folders, stats.TotalSize));
        Assert.Equal(new[] { ("jpg", 1, 500L), ("txt", 2, 30L) }, stats.Types.Select(t => (t.Extension, t.Count, t.Size)));
        Assert.False(stats.Truncated);
    }

    [Fact]
    public void Of_GroupsByTheFolderRightUnderTheRoot_LeavingTheRootAndOutsideOut() {
        var stats = ResultsCensus.Of(new[] {
            File(@"C:\root\a.txt", 10),
            File(@"C:\root\sub\b.txt", 20),
            File(@"C:\root\sub\deep\c.txt", 500),
            File(@"C:\root\small\d.txt", 1),
            File(@"D:\elsewhere\e.txt", 7),
        }, Root);

        Assert.Equal(new[] { ("sub", 2, 520L), ("small", 1, 1L) }, stats.Subfolders.Select(s => (s.Name, s.Files, s.Size)));
        Assert.Equal(0, stats.SubfoldersLeftOut);
    }

    [Fact]
    public void Of_SaysHowManyFoldersDidNotMakeTheList() {
        var stats = ResultsCensus.Of(new[] {
            File(@"C:\root\a\1.txt", 3),
            File(@"C:\root\b\2.txt", 2),
            File(@"C:\root\c\3.txt", 1),
        }, Root, maxSubfolders: 2);

        Assert.Equal(new[] { "a", "b" }, stats.Subfolders.Select(s => s.Name));
        Assert.Equal(1, stats.SubfoldersLeftOut);
    }

    [Fact]
    public void Of_NothingFound_IsEmpty() {
        var stats = ResultsCensus.Of(Array.Empty<FileSystemEntry>(), Root);

        Assert.Equal((0, 0, 0L), (stats.Files, stats.Folders, stats.TotalSize));
        Assert.Empty(stats.Types);
        Assert.Empty(stats.Subfolders);
    }
}
