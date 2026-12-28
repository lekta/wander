using System.Text;
using Wander.Core.Sfz;
using Wander.Core.Tests.Fakes;

namespace Wander.Core.Tests;

public class SfzInstrumentTests {

    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);


    private void Write(string path, string text) => _files[path] = Encoding.UTF8.GetBytes(text);


    private SfzInstrument Read(string root) {
        return SfzInstrument.Read(
            root,
            p => _files.TryGetValue(p, out byte[]? b) && SfzFile.IsSfzPath(p) ? SfzFile.Parse(b) : null,
            p => _files.ContainsKey(p));
    }


    [Fact]
    public void ForeignNetworkPaths_AreNotThere_WithoutBeingAsked() {
        // A sample or a part on a host the text names: selecting the
        // instrument must not connect to it.
        Write(@"D:\i\a.sfz",
            "#include \"\\\\198.51.100.7\\s\\part.sfz\"\n"
            + "<region> sample=\\\\198.51.100.7\\s\\a.wav\n<region> sample=b.wav\n");
        Write(@"D:\i\b.wav", "");
        var asked = new List<string>();

        var inst = SfzInstrument.Read(
            @"D:\i\a.sfz",
            p => {
                asked.Add(p);

                return _files.TryGetValue(p, out byte[]? b) && SfzFile.IsSfzPath(p) ? SfzFile.Parse(b) : null;
            },
            p => {
                asked.Add(p);

                return _files.ContainsKey(p);
            },
            foreign: p => p.StartsWith(@"\\", StringComparison.Ordinal));

        Assert.DoesNotContain(asked, p => p.StartsWith(@"\\", StringComparison.Ordinal));
        Assert.Contains(@"D:\i\b.wav", asked);
        Assert.Equal(new[] { @"\\198.51.100.7\s\a.wav" }, inst.MissingSamples);
        Assert.Null(inst.Includes.Single().Path);
        Assert.Equal((false, true), (inst.Regions[0].SampleExists, inst.Regions[1].SampleExists));
    }


    [Fact]
    public void Regions_InheritGlobalMasterGroup_AndResetByLevel() {
        Write(@"D:\i\a.sfz",
            "<global> ampeg_release=0.5 lovel=10\n"
            + "<master> transpose=12\n"
            + "<group> lokey=40 hikey=50\n<region> sample=a.wav\n<region> sample=b.wav hikey=45\n"
            + "<group>\n<region> sample=c.wav\n"
            + "<master>\n<group>\n<region> sample=d.wav\n");
        var r = Read(@"D:\i\a.sfz").Regions;

        Assert.Equal(4, r.Count);
        Assert.Equal((40, 50, 10, 0.5, 12), (r[0].LoKey, r[0].HiKey, r[0].LoVel, r[0].AmpegRelease!.Value, r[0].Transpose));
        Assert.Equal(45, r[1].HiKey);
        Assert.Equal((0, 127, 12), (r[2].LoKey, r[2].HiKey, r[2].Transpose));     // new group: keys gone, master stays
        Assert.Equal((0, 0.5), (r[3].Transpose, r[3].AmpegRelease!.Value));        // new master: transpose gone, global stays
    }


    [Fact]
    public void Key_SetsBothEndsAndTheCenter_LaterOpcodeWins() {
        Write(@"D:\i\a.sfz", "<region> key=c4 sample=a.wav\n<region> key=62 pitch_keycenter=60 sample=a.wav\n<region> lokey=1 hikey=2 sample=a.wav\n");
        var r = Read(@"D:\i\a.sfz").Regions;

        Assert.Equal((60, 60, 60), (r[0].LoKey, r[0].HiKey, r[0].PitchKeycenter));
        Assert.Equal((62, 62, 60), (r[1].LoKey, r[1].HiKey, r[1].PitchKeycenter));
        Assert.Equal(60, r[2].PitchKeycenter);
        Assert.Null(r[2].AmpegRelease);
    }


    [Fact]
    public void VelocityLayers_AreSeparateRegions() {
        Write(@"D:\i\a.sfz", "<group> lokey=60 hikey=72\n<region> hivel=63 sample=p.wav\n<region> lovel=64 sample=f.wav\n");
        var r = Read(@"D:\i\a.sfz").Regions;

        Assert.Equal(new[] { (1, 63), (64, 127) }, r.Select(x => (x.LoVel, x.HiVel)));
    }


    [Fact]
    public void Samples_ResolveByTheRootRule_DefaultPathAndControlReset() {
        Write(@"D:\lib\Piano.sfz", "<control> default_path=smp\\\n<region> sample=a.wav\n<control>\n<region> sample=b.wav\n#include \"parts/p.sfz\"\n");
        Write(@"D:\lib\parts\p.sfz", "<region> sample=c.wav\n<region> sample=*sine\n");
        Write(@"D:\lib\smp\a.wav", "");
        Write(@"D:\lib\c.wav", "");
        var inst = Read(@"D:\lib\Piano.sfz");

        Assert.Equal(new[] { @"D:\lib\smp\a.wav", @"D:\lib\b.wav", @"D:\lib\c.wav", null },
            inst.Regions.Select(r => r.Sample));
        Assert.Equal(new[] { true, false, true, false }, inst.Regions.Select(r => r.SampleExists));
        Assert.Equal(new[] { @"D:\lib\b.wav" }, inst.MissingSamples);
        Assert.Equal(new[] { new SfzInclude(5, "parts/p.sfz", @"D:\lib\parts\p.sfz") }, inst.Includes);
    }


    [Fact]
    public void Define_IsExpandedInSampleAndInclude() {
        Write(@"D:\k\main.sfz", "#define $DIR smp\n#define $P parts\n<region> sample=$DIR/a.wav key=60\n#include \"$P/x.sfz\"\n#include \"gone.sfz\"\n");
        Write(@"D:\k\parts\x.sfz", "<region> sample=$DIR/b.wav\n");
        var inst = Read(@"D:\k\main.sfz");

        Assert.Equal(new[] { @"D:\k\smp\a.wav", @"D:\k\smp\b.wav" }, inst.Regions.Select(r => r.Sample));
        Assert.Null(inst.Includes[1].Path);
    }


    [Fact]
    public void Switches_FromIncludedParts() {
        Write(@"D:\a\main.sfz", "#include \"parts/ks.sfz\"\n");
        Write(@"D:\a\parts\ks.sfz", "<group> sw_lokey=c6 sw_hikey=c#6 sw_last=c6 sw_label=Long\n<region> key=40 sample=x.wav\n");
        var inst = Read(@"D:\a\main.sfz");

        Assert.Equal(new[] { (84, "Long") }, inst.Switches);
        Assert.Equal((84, 85), (inst.SwitchLo!.Value, inst.SwitchHi!.Value));
        Assert.Equal(84, inst.Regions.Single().SwitchLast);
    }


    [Fact]
    public void SwitchKeys_EmptyControlKeysAndDefault() {
        Write(@"D:\a\ks.sfz", "<global> sw_lokey=48 sw_hikey=51 sw_default=48\n"
            + "<group> sw_last=48 sw_label=Sus\n<region> lokey=60 hikey=72 sample=x.wav\n"
            + "<group> sw_last=49\n<region> lokey=60 hikey=72 sample=x.wav\n");
        var inst = Read(@"D:\a\ks.sfz");

        Assert.Equal((48, 51, 48), (inst.SwitchLo!.Value, inst.SwitchHi!.Value, inst.SwitchDefault!.Value));
        Assert.Equal(new[] { (48, "Sus"), (49, "") }, inst.Switches);
        Assert.Equal(new int?[] { 48, 49 }, inst.Regions.Select(r => r.SwitchLast));
    }


    [Fact]
    public void Switch_PastTheRange_WidensIt() {
        Write(@"D:\a\a.sfz", "<global> sw_lokey=36 sw_hikey=40\n<group> sw_last=37 sw_label=A B\n<region> key=60 sample=x.wav\n"
            + "<group> sw_last=45 sw_label=Far\n<region> key=61 sample=x.wav\n");
        var inst = Read(@"D:\a\a.sfz");

        Assert.Equal(new[] { (37, "A B"), (45, "Far") }, inst.Switches);
        Assert.Equal((36, 45), (inst.SwitchLo!.Value, inst.SwitchHi!.Value));
    }


    [Fact]
    public void SelfInclude_StopsAtDepth() {
        Write(@"D:\a\a.sfz", "<region> sample=x.wav\n#include \"a.sfz\"\n");
        var inst = Read(@"D:\a\a.sfz");

        Assert.Equal(21, inst.Regions.Count);
    }


    [Fact]
    public void AFileThatIncludesItselfThreeTimes_IsReadOnce_AndTheWalkEnds() {
        // Review 2026-12-28, P1-3: twenty levels of three includes each are
        // 3^20 readings of the file.
        Write(@"D:\a\a.sfz", "<region> sample=x.wav\n#include \"a.sfz\"\n#include \"a.sfz\"\n#include \"a.sfz\"\n");
        int reads = 0;

        var inst = Bounded.Run(() => SfzInstrument.Read(
            @"D:\a\a.sfz",
            p => {
                reads++;

                return _files.TryGetValue(p, out byte[]? b) ? SfzFile.Parse(b) : null;
            },
            p => _files.ContainsKey(p)));

        Assert.Equal(1, reads);
        Assert.InRange(inst.Regions.Count, 1, SfzInstrument.MaxIncludes + 1);
    }


    [Fact]
    public void DefinesThatDoubleEachOther_StopAtAPathsLength() {
        // P1-3: forty names, each two of the one before - 2^40 characters.
        var text = new StringBuilder("#define $a xxxxxxxx\n");
        for (int i = 2; i <= 40; i++) {
            string shorter = "$" + new string('a', i - 1);
            text.Append("#define $").Append('a', i).Append(' ').Append(shorter).Append(shorter).Append('\n');
        }
        text.Append("<region> sample=$").Append('a', 40).Append('\n');
        Write(@"D:\i\a.sfz", text.ToString());

        var inst = Bounded.Run(() => Read(@"D:\i\a.sfz"));

        Assert.InRange(inst.Regions.Single().Sample!.Length, 1024, SfzPath.MaxExpanded + 16);
    }


    [Fact]
    public void Ratio_FromTheKeycenter_WithTransposeAndTune() {
        var r = new SfzRegion(48, 72, 1, 127, 60, 0, 0, null, null, false, null);

        Assert.Equal(1.0, r.Ratio(60), 9);
        Assert.Equal(2.0, r.Ratio(72), 9);
        Assert.Equal(0.5, r.Ratio(48), 9);
        Assert.Equal(2.0, (r with { Transpose = 12 }).Ratio(60), 9);
        Assert.Equal(Math.Pow(2, 0.5 / 12), (r with { Tune = 50 }).Ratio(60), 9);
    }


    [Fact]
    public void Plays_ByKeyVelocityAndSwitch() {
        var r = new SfzRegion(48, 72, 64, 127, 60, 0, 0, null, null, false, 24);

        Assert.True(r.Plays(60, 100, 24));
        Assert.False(r.Plays(60, 100, 25));
        Assert.False(r.Plays(60, 10, 24));
        Assert.False(r.Plays(73, 100, 24));
        Assert.True((r with { SwitchLast = null }).Plays(48, 64, null));
    }


    [Fact]
    public void Define_IsExpandedInEveryOpcode() {
        Write(@"D:\i\a.sfz", "#define $KEY 36\n#define $SW 24\n<region> key=$KEY sw_last=$SW sample=a.wav\n");
        var r = Read(@"D:\i\a.sfz").Regions.Single();

        Assert.Equal((36, 36, 36, 24), (r.LoKey, r.HiKey, r.PitchKeycenter, r.SwitchLast!.Value));
    }
}
