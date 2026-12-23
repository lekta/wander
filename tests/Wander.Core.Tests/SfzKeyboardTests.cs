using System.Text;
using Wander.Core.Sfz;

namespace Wander.Core.Tests;

public class SfzKeyboardTests {

    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);


    private SfzInstrument Read(string text, params string[] present) {
        _files[@"D:\i\a.sfz"] = Encoding.UTF8.GetBytes(text);
        foreach (string p in present) {
            _files[p] = Array.Empty<byte>();
        }

        return SfzInstrument.Read(
            @"D:\i\a.sfz",
            p => _files.TryGetValue(p, out byte[]? b) && SfzFile.IsSfzPath(p) ? SfzFile.Parse(b) : null,
            p => _files.ContainsKey(p));
    }


    [Fact]
    public void Span_FromCOfLowestToBOfHighest_SwitchesIncluded() {
        var inst = Read("<region> lokey=38 hikey=79 sample=a.wav\n<region> sw_last=24 sw_label=Sus key=40 sample=a.wav\n");

        Assert.Equal((24, 83), SfzKeyboard.Span(inst));
    }


    [Fact]
    public void Span_IgnoresRegionsWithoutKeys_AndFallsBackWhenNothingNamesOne() {
        Assert.Equal((60, 71), SfzKeyboard.Span(Read("<region> sample=*sine\n<region> key=64 sample=a.wav\n")));
        Assert.Equal((48, 71), SfzKeyboard.Span(Read("<region> sample=a.wav\n")));
        Assert.Null(SfzKeyboard.Range(Read("<region> sample=a.wav\n")));
    }


    [Fact]
    public void Span_StopsAt127() {
        Assert.Equal((120, 127), SfzKeyboard.Span(Read("<region> key=125 sample=a.wav\n")));
    }


    [Fact]
    public void Keys_WhitesShareTheWidth_BlacksSitAstrideTheLine() {
        var keys = SfzKeyboard.Keys(60, 71);

        Assert.Equal(12, keys.Count);
        Assert.Equal(7, keys.Count(k => !k.Black));
        var c = keys[0];
        var cs = keys[1];
        Assert.Equal((0.0, 1.0 / 7), (c.Left, c.Width));
        Assert.True(cs.Black);
        Assert.Equal(1.0 / 7 - SfzKeyboard.BlackShare / 7 / 2, cs.Left, 9);
    }


    [Fact]
    public void HitTest_BlackWinsAtTheTop_WhiteBelowIt_VelocityByHeight() {
        var keys = SfzKeyboard.Keys(60, 71);
        double line = 1.0 / 7;   // between C and D, where C# sits

        Assert.Equal(61, SfzKeyboard.HitTest(keys, line, 0.3)!.Value.Note);
        Assert.Equal(60, SfzKeyboard.HitTest(keys, line - 0.001, 0.9)!.Value.Note);
        Assert.Equal(62, SfzKeyboard.HitTest(keys, line + 0.001, 0.9)!.Value.Note);
        Assert.Equal(20, SfzKeyboard.HitTest(keys, 0.01, 0)!.Value.Velocity);
        Assert.Equal(127, SfzKeyboard.HitTest(keys, 0.01, 1)!.Value.Velocity);
        Assert.Equal(127, SfzKeyboard.HitTest(keys, line, SfzKeyboard.BlackShare)!.Value.Velocity);   // the black key's own bottom
        Assert.Null(SfzKeyboard.HitTest(keys, 0.5, 1.2));
        Assert.Null(SfzKeyboard.HitTest(keys, 1.0, 0.5));
    }


    [Fact]
    public void Gain_IsTheSquare_ReleaseDefaultsWhenTheFileIsSilent() {
        Assert.Equal(1.0, SfzKeyboard.Gain(127));
        Assert.Equal(0.25, SfzKeyboard.Gain(64), 2);
        Assert.Equal(0.0, SfzKeyboard.Gain(0));

        var inst = Read("<region> key=60 sample=a.wav\n<region> key=61 ampeg_release=1.5 sample=a.wav\n");
        Assert.Equal(SfzKeyboard.DefaultRelease, SfzKeyboard.Release(inst.Regions[0]));
        Assert.Equal(1.5, SfzKeyboard.Release(inst.Regions[1]));
    }


    [Fact]
    public void Pick_ByVelocityLayer_AndKeySwitch() {
        var inst = Read(
            "<group> sw_last=24 sw_label=Sus sw_default=24 lokey=60 hikey=62\n"
            + "<region> hivel=63 sample=p.wav\n<region> lovel=64 sample=f.wav\n"
            + "<group> sw_last=25 sw_label=Stac lokey=60 hikey=72\n<region> sample=s.wav\n",
            @"D:\i\p.wav", @"D:\i\f.wav", @"D:\i\s.wav");

        Assert.Equal(24, SfzKeyboard.FirstSwitch(inst));
        Assert.Equal(new[] { 24, 25 }, SfzKeyboard.SwitchNotes(inst));
        Assert.True(SfzKeyboard.IsSwitch(inst, 25));
        Assert.Equal(@"D:\i\p.wav", Assert.Single(SfzKeyboard.Pick(inst, 61, 30, 24)).Sample);
        Assert.Equal(@"D:\i\f.wav", Assert.Single(SfzKeyboard.Pick(inst, 61, 100, 24)).Sample);
        Assert.Empty(SfzKeyboard.Pick(inst, 70, 100, 24));
        Assert.Equal(@"D:\i\s.wav", Assert.Single(SfzKeyboard.Pick(inst, 70, 100, 25)).Sample);
        Assert.False(SfzKeyboard.Covered(inst, 70, 24));
        Assert.True(SfzKeyboard.Covered(inst, 70, 25));
        Assert.Equal(3, SfzKeyboard.Layers(inst));
    }


    [Fact]
    public void Switches_AreTheLabelledAndTheAwaited_NotTheRangeBetween() {
        var inst = Read("<group> sw_last=c0 sw_label=A\n<region> key=60 sample=a.wav\n<group> sw_last=c7 sw_label=B\n<region> key=62 sample=a.wav\n");

        Assert.Equal(new[] { 12, 96 }, SfzKeyboard.SwitchNotes(inst));
        Assert.False(SfzKeyboard.IsSwitch(inst, 60));
    }


    [Fact]
    public void Pick_StereoPair_IsTwoVoices() {
        var inst = Read("<region> key=60 sample=l.wav\n<region> key=60 sample=r.wav\n");

        Assert.Equal(2, SfzKeyboard.Pick(inst, 60, 100, null).Count);
        Assert.Null(SfzKeyboard.FirstSwitch(inst));
    }


    [Fact]
    public void MissingAndCenters_FollowTheLiveRegions() {
        var inst = Read(
            "<region> lokey=57 hikey=59 pitch_keycenter=58 sample=a.wav\n"
            + "<region> lokey=60 hikey=62 pitch_keycenter=61 sample=gone.wav\n"
            + "<region> lokey=63 hikey=65 sample=*sine\n",
            @"D:\i\a.wav");

        Assert.False(SfzKeyboard.Missing(inst, 58, null));
        Assert.True(SfzKeyboard.Missing(inst, 62, null));
        Assert.False(SfzKeyboard.Missing(inst, 64, null));
        Assert.True(SfzKeyboard.IsCenter(inst, 58, null));
        Assert.False(SfzKeyboard.IsCenter(inst, 57, null));
        Assert.Equal(2, SfzKeyboard.Samples(inst));
        Assert.Equal((57, 65), SfzKeyboard.Range(inst));
    }
}
