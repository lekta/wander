using Wander.Core.Preview;

namespace Wander.Core.Tests;

public class HexLayoutTests {
    [Theory]
    [InlineData(0L, 4)]
    [InlineData(0x10000L, 4)]
    [InlineData(0x10001L, 8)]
    [InlineData(0x1_0000_0000L, 8)]
    [InlineData(0x1_0000_0001L, 9)]
    [InlineData(0x100_0000_0001L, 11)]
    public void OffsetDigits_GrowWithTheFile(long length, int digits) {
        Assert.Equal(digits, HexLayout.OffsetDigits(length));
    }

    [Fact]
    public void RowCount_RoundsUp() {
        Assert.Equal(0, HexLayout.RowCount(0, 16));
        Assert.Equal(1, HexLayout.RowCount(1, 16));
        Assert.Equal(1, HexLayout.RowCount(16, 16));
        Assert.Equal(2, HexLayout.RowCount(17, 16));
    }

    [Fact]
    public void PerRow_TakesTheWidestThatFits() {
        int sixteen = HexLayout.RowChars(16, 8);
        Assert.Equal(16, HexLayout.PerRow(sixteen, 8));
        Assert.Equal(8, HexLayout.PerRow(sixteen - 1, 8));
        Assert.Equal(32, HexLayout.PerRow(HexLayout.RowChars(32, 8), 8));
        Assert.Equal(24, HexLayout.PerRow(HexLayout.RowChars(32, 8) - 1, 8));
        Assert.Equal(8, HexLayout.PerRow(5, 8));
    }

    [Fact]
    public void Row_LaysOffsetBytesGroupsAndText() {
        byte[] bytes = [0x4D, 0x5A, 0x00, 0x01, 0x41, 0x42, 0x43, 0x44, 0xFF, 0x20, 0x7E, 0x7F];

        string row = HexLayout.Row(bytes, 0x20, 16, 4);

        Assert.Equal("0020  4D 5A 00 01 41 42 43 44  FF 20 7E 7F" + new string(' ', 14) + "MZ..ABCD. ~.    ", row);
        Assert.Equal(HexLayout.RowChars(16, 4), row.Length);
    }

    [Fact]
    public void Columns_AndByteAt_Agree() {
        for (int k = 0; k < 24; k++) {
            Assert.Equal(k, HexLayout.ByteAt(HexLayout.HexColumn(k, 8), 24, 8));
            Assert.Equal(k, HexLayout.ByteAt(HexLayout.HexColumn(k, 8) + 1.5, 24, 8));
            Assert.Equal(k, HexLayout.ByteAt(HexLayout.AsciiColumn(k, 24, 8) + 0.5, 24, 8));
        }
        Assert.Null(HexLayout.ByteAt(3, 24, 8));
        Assert.Null(HexLayout.ByteAt(HexLayout.RowChars(24, 8), 24, 8));
    }

    [Theory]
    [InlineData((byte)0, HexClass.Zero)]
    [InlineData((byte)0x20, HexClass.Printable)]
    [InlineData((byte)0x7E, HexClass.Printable)]
    [InlineData((byte)0x7F, HexClass.Other)]
    [InlineData((byte)0x1F, HexClass.Other)]
    [InlineData((byte)0xC0, HexClass.Other)]
    public void Class_OfAByte(byte b, HexClass expected) {
        Assert.Equal(expected, HexLayout.Class(b));
    }

    [Fact]
    public void CopyHex_BreaksLinesByRow() {
        byte[] bytes = [0x4F, 0x2A, 0x00, 0xFF, 0x10];

        Assert.Equal("4F 2A\r\n00 FF\r\n10", HexLayout.CopyHex(bytes, 2));
        Assert.Equal("", HexLayout.CopyHex([], 16));
    }

    [Fact]
    public void CopyText_IsTheTextColumn() {
        Assert.Equal("Hi..~", HexLayout.CopyText([(byte)'H', (byte)'i', 0, 0x80, (byte)'~']));
    }

    [Theory]
    [InlineData("1A2F", 0x1A2FL)]
    [InlineData("0x1a2f", 0x1A2FL)]
    [InlineData("  0X10 ", 0x10L)]
    [InlineData("0", 0L)]
    public void ParseOffset_ReadsHex(string text, long expected) {
        Assert.Equal(expected, HexLayout.ParseOffset(text));
    }

    [Theory]
    [InlineData("")]
    [InlineData("0x")]
    [InlineData("xyz")]
    [InlineData("-1")]
    [InlineData("FFFFFFFFFFFFFFFF0")]
    [InlineData(null)]
    public void ParseOffset_RefusesWhatIsNotHex(string? text) {
        Assert.Null(HexLayout.ParseOffset(text));
    }

    [Fact]
    public void Inspect_ReadsLittleEndian() {
        var n = HexLayout.Inspect([0x00, 0x00, 0x80, 0x3F, 0x99]);

        Assert.Equal(0, n.U8);
        Assert.Equal(0, n.I16);
        Assert.Equal(0x3F800000u, n.U32);
        Assert.Equal(1f, n.F32);

        var m = HexLayout.Inspect([0xFE, 0xFF]);
        Assert.Equal(254, m.U8);
        Assert.Equal(-2, m.I16);
        Assert.Equal(0xFFFEu, m.U32);
        Assert.Equal(0xFFFE, m.I32);
    }
}
