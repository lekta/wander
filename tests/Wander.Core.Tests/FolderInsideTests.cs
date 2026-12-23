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
    public void FontsWithASubfolder_AreFonts_PastTheCeiling_TheCensus() {
        Assert.Equal(FolderInsideKind.Fonts, FolderInside.Of(new[] { File("Sans.ttf"), File("Serif.otf"), Folder("static") }).Kind);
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
    public void Mixed_IsTheCensus(string first, string second) {
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(new[] { File(first), File(second) }).Kind);
    }

    [Fact]
    public void AnAlbum_WithItsCoverAndSheets_IsItsSounds() {
        var inside = FolderInside.Of(new[] {
            File("01.flac"), File("02.flac"), File("03.flac"), File("04.flac"),
            File("cover.jpg"), File("back.jpg"), File("album.cue"), File("rip.log"), File("info.nfo"),
        });

        Assert.Equal(FolderInsideKind.Sounds, inside.Kind);
        Assert.Equal(new[] { "01.flac", "02.flac", "03.flac", "04.flac" }, inside.Files.Select(f => f.Name));
    }

    [Fact]
    public void Pictures_WithAFewOthers_AreTheirTiles() {
        var inside = FolderInside.Of(new[] { File("a.jpg"), File("b.png"), File("c.jpg"), File("notes.txt"), File("clip.mp4") });

        Assert.Equal(FolderInsideKind.Tiles, inside.Kind);
        Assert.Equal(new[] { "a.jpg", "b.png", "c.jpg" }, inside.Files.Select(f => f.Name));
    }

    [Fact]
    public void Fonts_WithASpecimen_AreTheFonts() {
        var inside = FolderInside.Of(new[] { File("Sans.ttf"), File("Serif.otf"), File("specimen.jpg"), File("OFL.txt") });

        Assert.Equal(FolderInsideKind.Fonts, inside.Kind);
        Assert.Equal(new[] { "Sans.ttf", "Serif.otf" }, inside.Files.Select(f => f.Name));
    }

    [Fact]
    public void OneTrackAndItsSheets_IsThatTrack() {
        var inside = FolderInside.Of(new[] { File("a.txt"), File("song.mp3"), File("song.cue") });

        Assert.Equal(FolderInsideKind.Single, inside.Kind);
        Assert.Equal("song.mp3", Assert.Single(inside.Files).Name);
    }

    [Fact]
    public void TooManyOthers_OrATieOfTiles_IsTheCensus() {
        var sheets = Enumerable.Range(0, FolderInside.FewOthers + 1).Select(i => File($"{i}.txt"));
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(sheets.Append(File("a.mp3")).Append(File("b.mp3")).ToArray()).Kind);
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(new[] { File("a.jpg"), File("b.jpg"), File("c.mp4"), File("d.mp4") }).Kind);
        // A project with an icon is not a picture past five others.
        Assert.Equal(FolderInsideKind.None,
            FolderInside.Of(new[] { File("README.md"), File("LICENSE"), File("Program.cs"), File("App.csproj"), File("App.sln"), File("App.config"), File("icon.png") }).Kind);
    }

    [Fact]
    public void Sounds_WinOverMorePictures() {
        var single = FolderInside.Of(new[] { File("01.mp3"), File("cover.jpg"), File("back.jpg") });
        Assert.Equal(FolderInsideKind.Single, single.Kind);
        Assert.Equal("01.mp3", Assert.Single(single.Files).Name);

        var album = FolderInside.Of(new[] { File("1.mp3"), File("2.mp3"), File("a.jpg"), File("b.jpg"), File("c.jpg"), File("d.jpg") });
        Assert.Equal(FolderInsideKind.Sounds, album.Kind);
    }

    [Fact]
    public void Fonts_WinOverMoreSpecimens() {
        var inside = FolderInside.Of(new[] { File("a.ttf"), File("b.ttf"), File("1.png"), File("2.png"), File("3.png") });

        Assert.Equal(FolderInsideKind.Fonts, inside.Kind);
    }

    [Theory]
    [InlineData(5, 1, true)]
    [InlineData(6, 1, false)]
    [InlineData(6, 9, true)]
    [InlineData(6, 8, false)]
    [InlineData(39, 61, true)]
    [InlineData(40, 60, true)]
    [InlineData(41, 59, false)]
    public void IsFew_FiveOrFortyPercent(int others, int main, bool expected) {
        Assert.Equal(expected, FolderInside.IsFew(others, main));
    }

    [Fact]
    public void OnlySubfolders_AFileOfNoKindBesideThem_OrNothing_IsTheCensus() {
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(new[] { Folder("a"), Folder("b") }).Kind);
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(new[] { File("README.md"), Folder("src") }).Kind);
        Assert.Equal(FolderInsideKind.None, FolderInside.Of(Array.Empty<FileSystemEntry>()).Kind);
    }

    [Fact]
    public void Samples_WithANoteAndTwoSubfolders_AreTheSounds() {
        // E:\...\VSCO-2\Miscellania Raw\Misc 2, run of 2026-12-23.
        var children = Enumerable.Range(0, 33).Select(i => File($"s{i:D2}.wav"))
            .Append(File("_Notes.txt")).Append(Folder("NepaleseBells")).Append(Folder("glock_glisses")).ToArray();

        var inside = FolderInside.Of(children);

        Assert.Equal(FolderInsideKind.Sounds, inside.Kind);
        Assert.Equal(33, inside.Files.Count);
    }

    [Fact]
    public void Samples_WithTheirInstrument_AreTheSounds_TheSfzAnOther() {
        var children = Enumerable.Range(0, 12).Select(i => File($"Cello_{i:D2}.wav"))
            .Append(File("Cello Sus.sfz")).Append(File("Cello Stac.sfz")).ToArray();

        var inside = FolderInside.Of(children);

        Assert.Equal(FolderInsideKind.Sounds, inside.Kind);
        Assert.Equal(12, inside.Files.Count);
        Assert.Equal(FolderInsideKind.Single, FolderInside.Of(new[] { File("Cello Sus.sfz") }).Kind);
    }

    [Fact]
    public void Subfolders_AreNotCounted() {
        Assert.Equal(FolderInsideKind.Single, FolderInside.Of(new[] { File("a.jpg"), Folder("sub") }).Kind);
        var node = new[] { File("a.wav"), File("b.wav"), File("c.wav") }
            .Concat(Enumerable.Range(0, 6).Select(i => Folder($"d{i}"))).ToArray();
        Assert.Equal(FolderInsideKind.Sounds, FolderInside.Of(node).Kind);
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
