using Wander.Core.FileSystem;

namespace Wander.Core.Tests;

public class RecycleHandleTests {
    private static readonly DateTime _deleted = new(2026, 12, 25, 13, 51, 0, DateTimeKind.Utc);


    private static FileSystemEntry Row(string? deletedFrom) {
        return new FileSystemEntry(
            "book.torrent", @"C:\$Recycle.Bin\S-1\$R7JI16V.torrent", EntryKind.File, 10, _deleted,
            IsHidden: false, IsReadOnly: false, IsSystem: false, LinksToDirectory: false, OriginalLocation: deletedFrom);
    }


    [Fact]
    public void OfRow_GoesBackWhereItWasDeletedFrom_FoundByItsBinFile() {
        var handle = RecycleHandle.OfRow(Row(@"D:\books"));

        Assert.Equal(new RecycleHandle(@"D:\books\book.torrent", _deleted, BinFilePath: @"C:\$Recycle.Bin\S-1\$R7JI16V.torrent"), handle);
    }

    [Fact]
    public void OfRow_IntoAFolder_KeepsTheRowsName_NotTheBinFiles() {
        var handle = RecycleHandle.OfRow(Row(@"D:\books"), into: @"C:\Downloads");

        Assert.Equal(@"C:\Downloads\book.torrent", handle?.OriginalPath);
        Assert.Equal(@"C:\$Recycle.Bin\S-1\$R7JI16V.torrent", handle?.BinFilePath);
    }

    [Fact]
    public void OfRow_IntoTheWindowsTree_Refused() {
        string windows = Environment.GetFolderPath(Environment.SpecialFolder.Windows);

        Assert.Throws<IOException>(() => RecycleHandle.OfRow(Row(@"D:\books"), into: windows));
    }

    [Fact]
    public void OfRow_NoFolderToGoBackTo_Null() {
        Assert.Null(RecycleHandle.OfRow(Row(deletedFrom: null)));
        Assert.NotNull(RecycleHandle.OfRow(Row(deletedFrom: null), into: @"C:\Downloads"));
    }
}
