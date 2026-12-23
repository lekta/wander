using Wander.Core.FileSystem;
using Wander.Core.Preview;

namespace Wander.Core.Tests;

public class FontStackTests {
    private static readonly FileSystemEntry _sans = File("Sans.ttf");
    private static readonly FileSystemEntry _serif = File("Serif.otf");
    private static readonly FileSystemEntry _cambria = File("cambria.ttc");
    private static readonly FileSystemEntry _cover = File("cover.jpg");
    private static readonly FileSystemEntry[] _listing = { _sans, _cover, _serif, _cambria };


    [Fact]
    public void SeveralFonts_InListingOrder() {
        var stack = FontStack.Of(new[] { _cambria, _sans, _serif }, _listing);

        Assert.NotNull(stack);
        Assert.Equal(new[] { _sans, _serif, _cambria }, stack.Fonts);
        Assert.Equal(0, stack.Others);
    }

    [Fact]
    public void OtherFiles_AreOnlyCounted() {
        var stack = FontStack.Of(new[] { _cover, _serif, _sans, File("notes.txt") }, _listing);

        Assert.NotNull(stack);
        Assert.Equal(new[] { _sans, _serif }, stack.Fonts);
        Assert.Equal(2, stack.Others);
    }

    [Fact]
    public void OneFont_NoStack() {
        Assert.Null(FontStack.Of(new[] { _sans }, _listing));
        Assert.Null(FontStack.Of(new[] { _sans, _cover }, _listing));
    }

    [Fact]
    public void AFolderNamedLikeAFont_IsNoFont() {
        var folder = new FileSystemEntry("Fonts.ttf", @"D:\f\Fonts.ttf", EntryKind.Directory, null, DateTime.MinValue, false, false, false, false);

        Assert.Null(FontStack.Of(new[] { _sans, folder }, _listing));
    }

    [Fact]
    public void TwoFonts_StackRatherThanSplit() {
        Assert.Null(PreviewPair.Of(new[] { _sans, _serif }, _listing));
        Assert.NotNull(PreviewPair.Of(new[] { _sans, _cover }, _listing));
    }

    [Fact]
    public void Faces_ExpandCollections_UpToTheCeiling() {
        var (rows, rest) = FontStack.Faces(3, i => i == 1 ? 2 : 1);

        Assert.Equal(new[] { (0, 0), (1, 0), (1, 1), (2, 0) }, rows);
        Assert.Equal(0, rest);
    }

    [Fact]
    public void Faces_PastTheCeiling_LeaveWholeFilesOut() {
        int asked = 0;
        var (rows, rest) = FontStack.Faces(FontStack.MaxFonts + 10, i => {
            asked++;

            return i == FontStack.MaxFonts - 1 ? 3 : 1;
        });

        Assert.Equal(FontStack.MaxFonts - 1, rows.Count);
        Assert.Equal(11, rest);
        Assert.Equal(FontStack.MaxFonts, asked);
    }


    [Fact]
    public void Faces_ACollectionBiggerThanTheCeiling_IsSkipped() {
        var (rows, left) = FontStack.Faces(3, i => i == 0 ? FontStack.MaxFonts + 20 : 1);

        Assert.Equal(new[] { (1, 0), (2, 0) }, rows);
        Assert.Equal(1, left);
    }


    private static FileSystemEntry File(string name) {
        return new FileSystemEntry(name, @"D:\f\" + name, EntryKind.File, 1, DateTime.UnixEpoch, false, false, false, false);
    }
}
