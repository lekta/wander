using Wander.Core.Preview;

namespace Wander.Core.Tests;

public class HexWindowTests {
    private const int Page = HexWindow.PageSize;

    [Fact]
    public void Missing_NamesThePagesOfTheRange() {
        var window = new HexWindow(5L * Page + 10);

        Assert.Equal([0L], window.Missing(0, 16));
        Assert.Equal([0L, 1L], window.Missing(Page - 8, 16));
        Assert.Equal([5L], window.Missing(5L * Page, 1000));
        Assert.Empty(window.Missing(6L * Page, 16));
        Assert.Empty(window.Missing(0, 0));
    }

    [Fact]
    public void Missing_SkipsHeldPages() {
        var window = new HexWindow(3L * Page);
        window.Put(1, new byte[Page]);

        Assert.Equal([0L, 2L], window.Missing(0, 3L * Page));
    }

    [Fact]
    public void TryGet_ReadsAcrossPages() {
        var window = new HexWindow(2L * Page);
        var first = new byte[Page];
        first[^1] = 0xAA;
        var second = new byte[Page];
        second[0] = 0xBB;
        window.Put(0, first);
        window.Put(1, second);

        Assert.True(window.TryGet(Page - 1, out byte a));
        Assert.Equal(0xAA, a);
        Assert.True(window.TryGet(Page, out byte b));
        Assert.Equal(0xBB, b);
        Assert.False(window.TryGet(2L * Page, out _));
    }

    [Fact]
    public void Put_DropsTheLeastRecentlyUsed() {
        var window = new HexWindow(100L * Page);
        for (long p = 0; p < HexWindow.Capacity; p++) {
            window.Put(p, new byte[1]);
        }
        window.Use(0, 1);

        window.Put(HexWindow.Capacity, new byte[1]);

        Assert.Equal(HexWindow.Capacity, window.Count);
        Assert.True(window.Has(0));
        Assert.False(window.Has(1));
        Assert.True(window.Has(HexWindow.Capacity));
    }

    [Fact]
    public void Source_ReadsAPageAndARange() {
        string dir = Path.Combine(Path.GetTempPath(), "wander-hex-tests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        string path = Path.Combine(dir, "data.bin");
        var bytes = new byte[Page + 100];
        for (int i = 0; i < bytes.Length; i++) {
            bytes[i] = (byte)i;
        }
        File.WriteAllBytes(path, bytes);

        try {
            Assert.Equal(Page, HexSource.ReadPage(path, 0).Length);
            byte[] last = HexSource.ReadPage(path, 1);
            Assert.Equal(100, last.Length);
            Assert.Equal(0, last[0]);
            Assert.Empty(HexSource.ReadPage(path, 2));
            Assert.Equal(new byte[] { 10, 11, 12 }, HexSource.ReadRange(path, 10, 3));
            Assert.Equal(2, HexSource.ReadRange(path, Page + 98, 10).Length);
        } finally {
            Directory.Delete(dir, recursive: true);
        }
    }
}
