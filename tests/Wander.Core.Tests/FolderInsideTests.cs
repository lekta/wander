using Wander.Core.FileSystem;
using Wander.Core.Preview;

namespace Wander.Core.Tests;

public class FolderInsideTests {
    private static FileSystemEntry File(string name, bool hidden = false, bool system = false) {
        return new FileSystemEntry(name, @"C:\f\" + name, EntryKind.File, 1, DateTime.UnixEpoch, hidden, false, system, false);
    }

    private static FileSystemEntry Folder(string name) {
        return new FileSystemEntry(name, @"C:\f\" + name, EntryKind.Directory, null, DateTime.UnixEpoch, false, false, false, false);
    }


    [Theory]
    [InlineData(true, false, false, true)]
    [InlineData(true, false, true, true)]
    [InlineData(false, true, false, true)]
    [InlineData(false, true, true, false)]
    [InlineData(false, false, false, false)]
    public void Applies_ToASelectedFolder_AndToNothingSelectedOutsideTheGallery(bool folderSelected, bool nothingSelected, bool gallery, bool expected) {
        Assert.Equal(expected, FolderInside.Applies(folderSelected, nothingSelected, gallery));
    }

    [Fact]
    public void OneFile_IsThatFile_HiddenAndSystemLeftOut() {
        var inside = FolderInside.Of(new[] { File("cover.jpg"), File("desktop.ini", hidden: true, system: true), File("Thumbs.db", hidden: true) });

        Assert.Equal(FolderInsideKind.Single, inside.Kind);
        Assert.Equal("cover.jpg", Assert.Single(inside.Files).Name);
    }

    [Fact]
    public void Fonts_AreFonts_LicencesLeftOut() {
        var inside = FolderInside.Of(new[] { File("Serif.otf"), File("OFL.txt"), File("Sans.ttf"), File("readme.md") });

        Assert.Equal(FolderInsideKind.Fonts, inside.Kind);
        Assert.Equal(new[] { "Sans.ttf", "Serif.otf" }, inside.Files.Select(f => f.Name));
    }

    [Fact]
    public void OneFontAndALicence_IsThatFont() {
        var inside = FolderInside.Of(new[] { File("OFL.txt"), File("Sans.ttf") });

        Assert.Equal(FolderInsideKind.Single, inside.Kind);
        Assert.Equal("Sans.ttf", Assert.Single(inside.Files).Name);
    }

    [Fact]
    public void FontsWithAPicture_OrASubfolder_OrPastTheCeiling_AreTheCensus() {
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(new[] { File("Sans.ttf"), File("Serif.otf"), File("specimen.jpg") }).Kind);
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(new[] { File("Sans.ttf"), File("Serif.otf"), Folder("static") }).Kind);
        var many = Enumerable.Range(0, FontStack.MaxFonts + 1).Select(i => File($"f{i:D3}.ttf")).ToArray();
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(many).Kind);
    }

    [Fact]
    public void OneFileWithNothingToShow_IsTheCensus() {
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(new[] { File("data.bin") }).Kind);
    }

    [Fact]
    public void Sounds_AreSounds_InNameOrder() {
        var inside = FolderInside.Of(new[] { File("b.mp3"), File("a.flac") });

        Assert.Equal(FolderInsideKind.Sounds, inside.Kind);
        Assert.Equal(new[] { "a.flac", "b.mp3" }, inside.Files.Select(f => f.Name));
    }

    [Fact]
    public void TooManySounds_AreTheCensus() {
        var files = Enumerable.Range(0, FolderInside.MaxSounds + 1).Select(i => File($"{i}.wav")).ToArray();

        Assert.Equal(FolderInsideKind.None, FolderInside.Of(files).Kind);
    }

    [Theory]
    [InlineData("a.jpg", "b.CR3")]
    [InlineData("a.mp4", "b.mkv")]
    [InlineData("a.fbx", "b.obj")]
    public void PicturesClipsOrModels_AreTiles(string first, string second) {
        Assert.Equal(FolderInsideKind.Tiles, FolderInside.Of(new[] { File(first), File(second) }).Kind);
    }

    [Theory]
    [InlineData("a.jpg", "b.mp4")]
    [InlineData("a.jpg", "b.txt")]
    [InlineData("a.mp3", "b.jpg")]
    public void Mixed_IsTheCensus(string first, string second) {
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(new[] { File(first), File(second) }).Kind);
    }

    [Fact]
    public void ASubfolder_OrNothing_IsTheCensus() {
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(new[] { File("a.jpg"), Folder("sub") }).Kind);
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(Array.Empty<FileSystemEntry>()).Kind);
    }

    [Fact]
    public void Best_HighestRatedFirst_ThenInOrder_OnePlaceLeftForTheRest() {
        var files = Enumerable.Range(0, 20).Select(i => File($"{i:00}.jpg")).ToArray();
        var ranks = new int?[20];
        ranks[15] = 5;
        ranks[3] = 4;
        ranks[7] = 4;

        var best = FolderInside.Best(files, ranks);

        Assert.Equal(FolderInside.BestSlots - 1, best.Count);
        Assert.Equal(new[] { "15.jpg", "03.jpg", "07.jpg", "00.jpg", "01.jpg" }, best.Take(5).Select(f => f.Name));
    }

    [Fact]
    public void Lay_AllThatFit_AtTheBiggestSize() {
        // 36 in 600 x 500: six by six, 80 each.
        var lay = InsideTiles.Lay(36, 600, 500);

        Assert.True(lay.All);
        Assert.Equal(6, lay.Columns);
        Assert.True(lay.Size >= 80);
    }

    [Fact]
    public void Lay_TooManyToFit_IsTheBestPlaces() {
        var lay = InsideTiles.Lay(120, 600, 500);

        Assert.False(lay.All);
        Assert.True(lay.Size >= InsideTiles.MinTile);
        Assert.True(lay.Columns * Math.Ceiling(FolderInside.BestSlots / (double)lay.Columns) >= FolderInside.BestSlots);
    }
}
