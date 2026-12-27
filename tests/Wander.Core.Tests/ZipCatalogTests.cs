using System.IO.Compression;
using System.Text;
using Wander.Core.FileSystem;
using Wander.Core.Shell;

namespace Wander.Core.Tests;

/// <summary>The census of a zip's folders, from its directory alone.</summary>
public class ZipCatalogTests {
    [Fact]
    public void TheWholeArchive_CountsItsFilesFoldersAndUnpackedSize() {
        using var zip = Zip(("CBCT/autorun.inf", 10), ("CBCT/icons/a.ico", 100), ("CBCT/icons/b.ico", 200), ("CBCT/data/x.dcm", 1000));

        var stats = ZipCatalog.Read(zip, 866).Census("")!;

        Assert.Equal(4, stats.Files);
        // CBCT, CBCT/icons, CBCT/data - none of them listed as an entry.
        Assert.Equal(3, stats.Folders);
        Assert.Equal(1310, stats.TotalSize);
        Assert.Equal(new[] { "dcm", "ico", "inf" }, stats.Types.Select(t => t.Extension));
    }


    [Fact]
    public void AFolderInside_CountsWhatIsUnderIt_ByTheShellsPath() {
        using var zip = Zip(("CBCT/autorun.inf", 10), ("CBCT/icons/a.ico", 100), ("CBCT/icons/b.ico", 200), ("CBCT/iconsx/c.ico", 5));
        var catalog = ZipCatalog.Read(zip, 866);

        var stats = catalog.Census(@"cbct\ICONS")!;

        Assert.Equal(2, stats.Files);
        Assert.Equal(0, stats.Folders);
        Assert.Equal(300, stats.TotalSize);
        Assert.Null(catalog.Census(@"CBCT\missing"));
    }


    [Fact]
    public void TheFoldersRightUnderIt_AreWeighedByAllTheyHold() {
        using var zip = Zip(("root/a.txt", 1), ("root/big/x/y.bin", 500), ("root/big/z.bin", 20), ("root/small/s.bin", 3), ("root/none/", 0));

        var stats = ZipCatalog.Read(zip, 866).Census("root")!;

        Assert.Equal(new[] { "big", "small", "none" }, stats.Subfolders.Select(s => s.Name));
        Assert.Equal((2, 520L), (stats.Subfolders[0].Files, stats.Subfolders[0].Size));
    }


    [Fact]
    public void AListedEmptyFolder_IsAFolder() {
        using var zip = Zip(("docs/", 0), ("docs/empty/", 0), ("docs/a.txt", 3));

        var stats = ZipCatalog.Read(zip, 866).Census("docs")!;

        Assert.Equal(1, stats.Files);
        Assert.Equal(1, stats.Folders);
    }


    [Fact]
    public void ANameNotFlaggedUtf8_IsReadInTheOemCodePage() {
        // "Фото/1.jpg" as DOS wrote it: 866 bytes, no UTF-8 flag. Latin-1
        // on the way in puts exactly those bytes into the entry.
        string dosBytes = Encoding.Latin1.GetString(new byte[] { 0x94, 0xAE, 0xE2, 0xAE }) + "/1.jpg";
        using var zip = Zip(Encoding.Latin1, (dosBytes, 42));

        var stats = ZipCatalog.Read(zip, 866).Census("Фото")!;

        Assert.Equal(1, stats.Files);
        Assert.Equal(42, stats.TotalSize);
    }


    [Fact]
    public void Under_GivesEverythingBelowAFolder_AtAnyDepth_WithTheShellsPaths() {
        using var zip = Zip(("docs/a.txt", 1), ("docs/deep/er/b.txt", 2), ("docsx/c.txt", 3), ("top.txt", 4));
        var catalog = ZipCatalog.Read(zip, 866);

        var rows = catalog.Under(@"C:\p.zip", "docs")!;

        Assert.Equal(
            new[] { @"C:\p.zip\docs\a.txt", @"C:\p.zip\docs\deep", @"C:\p.zip\docs\deep\er", @"C:\p.zip\docs\deep\er\b.txt" },
            rows.Select(r => r.FullPath).Order(StringComparer.Ordinal));
        Assert.Equal("b.txt", rows.Single(r => r.FullPath.EndsWith("b.txt", StringComparison.Ordinal)).Name);
        Assert.Equal(2, rows.Single(r => r.Name == "b.txt").Size);
        Assert.Equal(4, catalog.Under(@"C:\p.zip", "")!.Count(r => r.Kind == EntryKind.File));
        Assert.Null(catalog.Under(@"C:\p.zip", "nowhere"));
    }


    [Fact]
    public void Under_LeavesOutAPathWithANameWindowsCannotHold_AndTheSecondOfTwoAlike() {
        using var zip = Zip(("ok/a.txt", 1), ("ok/../evil.txt", 2), ("bad:name/b.txt", 3), ("ok/a.txt", 9));

        var rows = ZipCatalog.Read(zip, 866).Under(@"C:\p.zip", "")!;

        Assert.Equal(new[] { @"C:\p.zip\ok", @"C:\p.zip\ok\a.txt" }, rows.Select(r => r.FullPath).Order(StringComparer.Ordinal));
        Assert.Equal(1, rows.Single(r => r.Name == "a.txt").Size);
    }


    [Fact]
    public void NamesRead_IsFalse_WhenANameIsPastAsciiAndThePageHasNoTable() {
        string dosBytes = Encoding.Latin1.GetString(new byte[] { 0x94, 0xAE, 0xE2, 0xAE }) + "/1.jpg";
        using var dos = Zip(Encoding.Latin1, (dosBytes, 42));
        using var dosAgain = Zip(Encoding.Latin1, (dosBytes, 42));
        using var plain = Zip(("docs/a.txt", 1));
        using var flagged = Zip(("Фото/1.jpg", 1));

        Assert.False(ZipCatalog.Read(dos, 437).NamesRead);
        Assert.True(ZipCatalog.Read(dosAgain, 866).NamesRead);
        Assert.True(ZipCatalog.Read(plain, 437).NamesRead);
        Assert.True(ZipCatalog.Read(flagged, 437).NamesRead);
    }


    [Fact]
    public void NotAZip_Throws() {
        using var stream = new MemoryStream(Encoding.ASCII.GetBytes("7z is not a zip, nor is this"));

        Assert.Throws<InvalidDataException>(() => ZipCatalog.Read(stream, 866));
    }


    private static MemoryStream Zip(params (string Name, int Size)[] entries) => Zip(null, entries);

    private static MemoryStream Zip(Encoding? names, params (string Name, int Size)[] entries) {
        var stream = new MemoryStream();
        using (var zip = new ZipArchive(stream, ZipArchiveMode.Create, leaveOpen: true, entryNameEncoding: names)) {
            foreach (var (name, size) in entries) {
                using var body = zip.CreateEntry(name).Open();
                body.Write(new byte[size]);
            }
        }
        stream.Position = 0;

        return stream;
    }
}
