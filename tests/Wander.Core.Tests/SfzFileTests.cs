using System.Text;
using Wander.Core.Sfz;

namespace Wander.Core.Tests;

public class SfzFileTests {

    private static byte[] Latin1(string s) => Encoding.Latin1.GetBytes(s);


    [Theory]
    [InlineData("60", 60)]
    [InlineData("c4", 60)]
    [InlineData("C4", 60)]
    [InlineData("c#4", 61)]
    [InlineData("eb3", 51)]
    [InlineData("c-1", 0)]
    [InlineData("a-1", 9)]
    [InlineData(" 36 ", 36)]
    public void KeyNumber_ReadsNumbersAndNames(string value, int key) {
        Assert.Equal(key, SfzNotes.KeyNumber(value));
    }


    [Theory]
    [InlineData("")]
    [InlineData("h4")]
    [InlineData("c")]
    [InlineData("sample")]
    public void KeyNumber_NullForAnythingElse(string value) {
        Assert.Null(SfzNotes.KeyNumber(value));
    }


    [Fact]
    public void KeyName_IsTheReverse() {
        Assert.Equal("C4", SfzNotes.KeyName(60));
        Assert.Equal("C#1", SfzNotes.KeyName(25));
        Assert.Equal("C-1", SfzNotes.KeyName(0));
    }


    [Fact]
    public void Bytes_RoundTrip_BomCrlfAndLatin1() {
        // BOM, CRLF, a cp1251 comment (not UTF-8), a path with spaces, an opcode on the same line.
        byte[] body = Latin1("<control>\r\ndefault_path=wav dir\\\r\n// \xea\xee\xec\xec\xe5\xed\xf2\r\n"
            + "<region> sample=a b.wav lokey=c3 hikey=60\r\n");
        byte[] withBom = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(body).ToArray();

        foreach (byte[] data in new[] { body, withBom }) {
            var f = SfzFile.Parse(data);
            Assert.Equal(data, f.Encode(f.Text));
            Assert.Equal("\r\n", f.Eol);
            Assert.Equal(data.Length == withBom.Length, f.HasBom);
            Assert.Equal((48, 60), (f.Keys().Lo!.Value, f.Keys().Hi!.Value));
        }
    }


    [Fact]
    public void Utf8_RoundTrip() {
        byte[] data = Encoding.UTF8.GetBytes("// Скрипка\n<region> sample=Скрипка/a.wav\n");
        var f = SfzFile.Parse(data);

        Assert.Equal(Encoding.UTF8.WebName, f.Encoding.WebName);
        Assert.Equal(data, f.Encode(f.Text));
        Assert.Equal("Скрипка/a.wav", f.Tokens.Single(t => t.Name == "sample").Value);
        Assert.Equal("\n", f.Eol);
    }


    [Fact]
    public void PathValues_KeepSpaces_OthersEndAtWhitespace() {
        var f = SfzFile.Parse(Encoding.UTF8.GetBytes(
            "<region> sample=my dir/a b.wav lokey=c3 // note\n<region> sample=x.wav<region> key=60 sample=y.wav // z\n"));
        var samples = f.Tokens.Where(t => t.Name == "sample").Select(t => t.Value).ToList();

        Assert.Equal(new[] { "my dir/a b.wav", "x.wav", "y.wav" }, samples);
        Assert.Equal("c3", f.Tokens.Single(t => t.Name == "lokey").Value);
        Assert.Equal(3, f.RegionCount);
    }


    [Fact]
    public void Token_SpanIsTheValue() {
        string text = "<control> default_path=w/\n#include \"parts/a.sfz\"\n#define $DIR smp // c\n<region> sample=$DIR/a.wav\n";
        var f = SfzFile.Parse(Encoding.UTF8.GetBytes(text));

        foreach (var t in f.Tokens.Where(t => t.Kind != SfzTokenKind.Header)) {
            Assert.Equal(t.Value, text[t.Start..t.End]);
        }
        Assert.Equal("parts/a.sfz", f.Tokens.Single(t => t.Kind == SfzTokenKind.Include).Value);
        var def = f.Tokens.Single(t => t.Kind == SfzTokenKind.Define);
        Assert.Equal(("$DIR", "smp", 3), (def.Name, def.Value, def.Line));
        Assert.Equal(4, f.Tokens.Single(t => t.Name == "sample").Line);
    }


    [Fact]
    public void Comments_AreSkipped() {
        var f = SfzFile.Parse(Encoding.UTF8.GetBytes("// sample=a.wav\n/* <region> sample=b.wav\n */<region> sample=c.wav\n"));

        Assert.Equal(new[] { "c.wav" }, f.Tokens.Where(t => t.Name == "sample").Select(t => t.Value));
        Assert.Equal(1, f.RegionCount);
    }


    [Fact]
    public void Switches_AndNotes() {
        var f = SfzFile.Parse(Encoding.UTF8.GetBytes(
            "<group> sw_lokey=c1 sw_hikey=d1 sw_last=c1 sw_label=C1 Long\n<region> key=60 sample=x.wav\n"
            + "<group> sw_last=c#1 sw_label=C#1 Short\n<region> lokey=a2 hikey=b5 sample=x.wav\n"));

        Assert.Equal(new[] { (24, "C1 Long"), (25, "C#1 Short") }, f.Switches());
        Assert.Equal((45, 83), (f.Keys().Lo!.Value, f.Keys().Hi!.Value));
        Assert.True(f.HasSwitches);
    }


    [Fact]
    public void SwitchKeys_AndEmptyLabel() {
        var f = SfzFile.Parse(Encoding.UTF8.GetBytes(
            "<global> sw_lokey=48 sw_hikey=51 sw_default=48\n"
            + "<group> sw_last=48 sw_label=Sus\n<region> lokey=60 hikey=72 sample=x.wav\n"
            + "<group> sw_last=49\n<region> lokey=60 hikey=72 sample=x.wav\n"));

        Assert.Equal((48, 51, 48), (f.SwitchKeys().Lo!.Value, f.SwitchKeys().Hi!.Value, f.SwitchKeys().Default!.Value));
        Assert.Equal(new[] { (48, "Sus"), (49, "") }, f.Switches());
    }


    [Fact]
    public void Switch_Edges() {
        // A range without sw_last is no switch; a switch past sw_hikey is still one; sw_down counts as switching.
        var a = SfzFile.Parse(Encoding.UTF8.GetBytes(
            "<global> sw_lokey=36 sw_hikey=40\n<group> sw_last=37 sw_label=A B\n<region> key=60 sample=x.wav\n"
            + "<group> sw_last=45 sw_label=Far\n<region> key=61 sample=x.wav\n"));
        var d = SfzFile.Parse(Encoding.UTF8.GetBytes("<group> sw_down=30\n<region> key=60 sample=x.wav\n"));

        Assert.Equal(new[] { (37, "A B"), (45, "Far") }, a.Switches());
        Assert.True(d.HasSwitches);
    }


    [Fact]
    public void Switch_OneNoteRange_IsTheSwitch() {
        var f = SfzFile.Parse(Encoding.UTF8.GetBytes("<group> sw_lokey=30 sw_hikey=30\n<region> key=60 sample=x.wav\n"));

        Assert.Equal(new[] { (30, "") }, f.Switches());
    }
}
