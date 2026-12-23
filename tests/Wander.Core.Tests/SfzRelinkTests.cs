using System.Text;
using Wander.Core.Sfz;

namespace Wander.Core.Tests;

/// <summary>
/// The relink rule on a world of bytes in a dictionary. <see cref="Move"/> is
/// the invariant of the Abandon tool's tests: after the move no new broken
/// references, undo gives back every byte, and the move goes through again.
/// The layouts of its tests against a real library are rebuilt here
/// synthetically.
/// </summary>
public class SfzRelinkTests {

    private readonly Dictionary<string, byte[]> _files = new(StringComparer.OrdinalIgnoreCase);


    private void Write(string path, string text) => _files[@"D:\" + path] = Encoding.UTF8.GetBytes(text);


    private void Write(string path, byte[] data) => _files[@"D:\" + path] = data;


    private byte[] Read(string path) => _files[@"D:\" + path];


    private bool Exists(string path) {
        return _files.ContainsKey(path)
            || _files.Keys.Any(k => k.StartsWith(path.TrimEnd('\\') + @"\", StringComparison.OrdinalIgnoreCase));
    }


    private SfzRelinkPlan Plan(params (string From, string To)[] moves) {
        var full = moves.Select(m => (@"D:\" + m.From, @"D:\" + m.To)).ToList();
        var sfz = _files.Keys.Where(k => SfzFile.IsSfzPath(k) && full.Any(m => Under(k, m.Item1))).ToList();

        return SfzRelink.Plan(full, sfz, p => _files.TryGetValue(p, out byte[]? b) ? b : null, Exists);
    }


    private static bool Under(string path, string folder) {
        return string.Equals(path, folder, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(folder + @"\", StringComparison.OrdinalIgnoreCase);
    }


    /// <summary>The roots of the world (no file includes them) with their broken references.</summary>
    private Dictionary<string, int> Broken() {
        var sfz = _files.Keys.Where(SfzFile.IsSfzPath).ToList();
        var included = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        foreach (string f in sfz) {
            foreach (string folder in new[] { Path.GetDirectoryName(f)! }) {
                var file = SfzFile.Parse(_files[f]);
                foreach (var t in file.Tokens.Where(t => t.Kind == SfzTokenKind.Include)) {
                    included.Add(SfzPath.ToWindows(SfzPath.Join(SfzPath.Norm(folder), t.Value)));
                }
            }
            foreach (var inc in Instrument(f).Includes.Where(i => i.Path is not null)) {
                included.Add(inc.Path!);
            }
        }

        var result = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        foreach (string root in sfz.Where(f => !included.Contains(f))) {
            var inst = Instrument(root);
            int n = inst.MissingSamples.Count + inst.Includes.Count(i => i.Path is null);
            if (n > 0) {
                result[root] = n;
            }
        }

        return result;
    }


    private SfzInstrument Instrument(string root) {
        return SfzInstrument.Read(root, p => _files.TryGetValue(p, out byte[]? b) && SfzFile.IsSfzPath(p) ? SfzFile.Parse(b) : null, Exists);
    }


    private void Apply(IReadOnlyList<SfzEdit> edits, (string From, string To)[] moves) {
        foreach (var e in edits) {
            _files[e.OldPath] = e.NewBytes;
        }
        foreach (var (from, to) in moves) {
            string a = @"D:\" + from;
            string b = @"D:\" + to;
            foreach (string k in _files.Keys.Where(k => Under(k, a)).ToList()) {
                byte[] data = _files[k];
                _files.Remove(k);
                _files[b + k[a.Length..]] = data;
            }
        }
    }


    private IReadOnlyList<SfzChange> Move((string From, string To)[] moves, params string[] fixedRoots) {
        var before = Broken();
        var snap = _files.ToDictionary(p => p.Key, p => p.Value, StringComparer.OrdinalIgnoreCase);
        var plan = Plan(moves);
        Assert.Empty(plan.Problems);

        Apply(plan.Edits, moves);
        var after = Broken();
        string Mapped(string p) {
            foreach (var (from, to) in moves) {
                if (Under(p, @"D:\" + from)) {
                    return @"D:\" + to + p[(@"D:\" + from).Length..];
                }
            }

            return p;
        }
        var mappedBefore = before.Keys.Select(Mapped).ToHashSet(StringComparer.OrdinalIgnoreCase);
        Assert.DoesNotContain(after.Keys, r => !mappedBefore.Contains(r));
        foreach (string r in fixedRoots) {
            Assert.Contains(@"D:\" + r, before.Keys);
            Assert.DoesNotContain(Mapped(@"D:\" + r), after.Keys);
        }

        // Undo: edits back at the new place, then the move back - byte for byte.
        foreach (var e in plan.Edits) {
            Assert.Equal(e.NewBytes, _files[e.NewPath]);
            _files[e.NewPath] = e.OldBytes;
        }
        Apply(Array.Empty<SfzEdit>(), moves.Select(m => (m.To, m.From)).Reverse().ToArray());
        Assert.Equal(snap.OrderBy(p => p.Key).Select(p => (p.Key.ToLowerInvariant(), p.Value)),
            _files.OrderBy(p => p.Key).Select(p => (p.Key.ToLowerInvariant(), p.Value)));

        // And again.
        var again = Plan(moves);
        Apply(again.Edits, moves);

        return plan.Edits.SelectMany(e => e.Changes).ToList();
    }


    [Fact]
    public void BytesKept_BomCrlfLatin1() {
        byte[] body = Encoding.Latin1.GetBytes("<control>\r\ndefault_path=wav dir\\\r\n// \xea\xee\xec\xec\xe5\xed\xf2\r\n"
            + "<region> sample=a b.wav lokey=c3 hikey=60\r\n");
        byte[] a = new byte[] { 0xEF, 0xBB, 0xBF }.Concat(body).ToArray();
        Write(@"lib\a.sfz", a);
        Write(@"lib\b.sfz", body);
        Write(@"lib\wav dir\a b.wav", "");

        Move(new[] { (@"lib\a.sfz", @"lib\x\a.sfz"), (@"lib\b.sfz", "b.sfz") });

        Assert.Equal(Replace(a, @"default_path=wav dir\", @"default_path=..\wav dir\"), Read(@"lib\x\a.sfz"));
        Assert.Equal(Replace(body, @"default_path=wav dir\", @"default_path=lib\wav dir\"), Read("b.sfz"));
    }


    [Fact]
    public void Define_InSample_InsertsDefaultPath_IncludeWithVariable_IsAProblem() {
        Write(@"k\main.sfz", "#define $DIR smp\n<region> sample=$DIR/a.wav key=60\n");
        Write(@"k\smp\a.wav", "");

        var ch = Move(new[] { (@"k\main.sfz", "main.sfz") });

        Assert.Equal(new[] { new SfzChange(1, null, "<control>\ndefault_path=k/") }, ch);

        Write(@"m\inc.sfz", "#define $P parts\n#include \"$P/p.sfz\"\n");
        Write(@"m\parts\p.sfz", "<region> sample=../w.wav\n");
        Write("w.wav", "");
        var plan = Plan((@"m\inc.sfz", @"m\q\inc.sfz"));

        Assert.Equal(SfzProblemKind.IncludeVariable, plan.Problems.Single().Kind);
        Assert.Empty(plan.Edits);
    }


    [Fact]
    public void EditOfAFileThatStays_IsAProblem() {
        // A shared include with default_path stays; the root moves and would need it changed.
        Write(@"a\k1.sfz", "#include \"p.sfz\"\n");
        Write(@"a\p.sfz", "<control>\ndefault_path=w/\n<region> sample=x.wav\n");
        Write(@"a\w\x.wav", "");

        var plan = Plan((@"a\k1.sfz", @"a\b\k1.sfz"));

        Assert.Equal(SfzProblemKind.NotMoved, plan.Problems.Single().Kind);
        Assert.Equal(@"D:\a\p.sfz", plan.Problems.Single().File);
    }


    [Fact]
    public void SharedFile_TwoRootsNeedDifferentValues_IsAProblem() {
        Write(@"a\k1.sfz", "#include \"p.sfz\"\n");
        Write(@"a\k2.sfz", "#include \"p.sfz\"\n");
        Write(@"a\p.sfz", "<control>\ndefault_path=w/\n<region> sample=x.wav\n");
        Write(@"a\w\x.wav", "");

        var plan = Plan((@"a\k1.sfz", @"a\b\k1.sfz"), (@"a\k2.sfz", @"a\k3.sfz"), (@"a\p.sfz", @"a\p2.sfz"));

        Assert.Contains(plan.Problems, p => p.Kind == SfzProblemKind.Shared);
    }


    [Fact]
    public void RootAndItsParts_MovedTogether_NeedNothing() {
        Write(@"a\k1.sfz", "#include \"p.sfz\"\n");
        Write(@"a\p.sfz", "<control>\ndefault_path=w/\n<region> sample=x.wav\n");
        Write(@"a\w\x.wav", "");

        Assert.Empty(Move(new[] { ("a", @"b\a") }));
    }


    [Fact]
    public void RenameCase_ChangesNothing() {
        Write(@"d\a.sfz", "<region> sample=x.wav\n");
        Write(@"d\x.wav", "");

        Assert.Empty(Move(new[] { (@"d\a.sfz", @"d\A.sfz") }));
    }


    [Fact]
    public void UpDownSide_OneDefaultPathLine_AndBack() {
        Write(@"V\ClarinetSus.sfz", "<control>\r\ndefault_path=Woodwinds\\Clarinet\\susLong\\\r\n<region> sample=a.wav key=60\r\n<region> sample=b.wav key=62\r\n");
        Write(@"V\Woodwinds\Clarinet\susLong\a.wav", "");
        Write(@"V\Woodwinds\Clarinet\susLong\b.wav", "");
        Write(@"U\other.txt", "");

        foreach (string dst in new[] { "ClarinetSus.sfz", @"V\Кларнет\ClarinetSus.sfz", @"U\ClarinetSus.sfz" }) {
            var ch = Move(new[] { (@"V\ClarinetSus.sfz", dst) });
            Assert.Single(ch);
            var back = Plan((dst, @"V\ClarinetSus.sfz"));
            Assert.Empty(back.Problems);
            Apply(back.Edits, new[] { (dst, @"V\ClarinetSus.sfz") });
            Assert.Empty(Broken());
        }
    }


    [Fact]
    public void Keyswitch_TwoDefaultPaths_BothRewritten() {
        Write(@"V\Clarinet-KS.sfz", "<control>\ndefault_path=Woodwinds\\Clarinet\\susLong\\\n<group> sw_last=24\n<region> sample=a.wav\n"
            + "<control>\ndefault_path=Woodwinds\\Clarinet\\stac\\\n<group> sw_last=25\n<region> sample=b.wav\n");
        Write(@"V\Woodwinds\Clarinet\susLong\a.wav", "");
        Write(@"V\Woodwinds\Clarinet\stac\b.wav", "");

        var ch = Move(new[] { (@"V\Clarinet-KS.sfz", @"V\Кларнет\Clarinet-KS.sfz") });

        Assert.Equal(new[] {
            new SfzChange(2, @"Woodwinds\Clarinet\susLong\", @"..\Woodwinds\Clarinet\susLong\"),
            new SfzChange(6, @"Woodwinds\Clarinet\stac\", @"..\Woodwinds\Clarinet\stac\"),
        }, ch);
    }


    private void ZincLibrary() {
        Write(@"S\Programs\Zinc.sfz", "<global> sw_lokey=24 sw_hikey=25\n#include \"zinc_setup.sfz\"\n#include \"zinc_noise.sfz\"\n");
        Write(@"S\Programs\zinc_setup.sfz", "<control>\n<master> ampeg_release=1\n");
        Write(@"S\Programs\zinc_noise.sfz", "<group> sw_last=24\n<region> sample=..\\Samples\\zinc\\n.wav key=60\n");
        Write(@"S\Samples\zinc\n.wav", "");
    }


    [Fact]
    public void KeyswitchAlone_Up_InsertsAfterTheInclude_PartsUntouched_AndBackRestoresBytes() {
        ZincLibrary();
        byte[] original = Read(@"S\Programs\Zinc.sfz");

        var ch = Move(new[] { (@"S\Programs\Zinc.sfz", @"S\Zinc.sfz") });

        Assert.Contains(new SfzChange(3, null, @"<control> default_path=Programs\"), ch);
        Assert.Contains(new SfzChange(2, "zinc_setup.sfz", "Programs/zinc_setup.sfz"), ch);
        Assert.Equal(3, ch.Count);

        // And back: the inserted line goes, no empty default_path is left - the file as it was.
        var back = Plan((@"S\Zinc.sfz", @"S\Programs\Zinc.sfz"));
        Assert.Empty(back.Problems);
        Apply(back.Edits, new[] { (@"S\Zinc.sfz", @"S\Programs\Zinc.sfz") });
        Assert.Equal(original, Read(@"S\Programs\Zinc.sfz"));
        Assert.Empty(Broken());
    }


    [Fact]
    public void KeyswitchAndParts_Together() {
        ZincLibrary();

        Move(new[] {
            (@"S\Programs\Zinc.sfz", @"S\Zinc\Zinc.sfz"),
            (@"S\Programs\zinc_setup.sfz", @"S\Zinc\zinc_setup.sfz"),
            (@"S\Programs\zinc_noise.sfz", @"S\Zinc\zinc_noise.sfz"),
        });
    }


    [Fact]
    public void NoDefaultPath_InsertsOneAtTheTop() {
        Write(@"VCSL\Electrophones\TX81Z - Keyswitch.sfz", "<region> sample=a.wav key=60\n<region> sample=b.wav key=61\n");
        Write(@"VCSL\Electrophones\a.wav", "");
        Write(@"VCSL\Electrophones\b.wav", "");

        var ch = Move(new[] { (@"VCSL\Electrophones\TX81Z - Keyswitch.sfz", @"VCSL\TX81Z - Keyswitch.sfz") });

        Assert.Equal(new[] { new SfzChange(1, null, "<control>\ndefault_path=Electrophones/") }, ch);
    }


    [Fact]
    public void FolderWithSamples_NeedsNothing() {
        Write(@"Upright Piano\Piano.sfz", "<control>\ndefault_path=smp/\n<region> sample=a.wav\n");
        Write(@"Upright Piano\smp\a.wav", "");
        Write(@"VCSL\Electrophones\TX.sfz", "<region> sample=a.wav\n");
        Write(@"VCSL\Electrophones\a.wav", "");

        Assert.Empty(Move(new[] { ("Upright Piano", "Пианино") }));
        Assert.Empty(Move(new[] { (@"VCSL\Electrophones", @"Синты\Electrophones") }));
    }


    [Fact]
    public void FolderWithAReferenceOutside_IsRewritten() {
        Write(@"Lib\Programs\Piano.sfz", "<region> sample=../Samples/a.wav\n");
        Write(@"Lib\Samples\a.wav", "");

        var ch = Move(new[] { (@"Lib\Programs", @"Other\Programs") });

        Assert.Single(ch);
        Assert.Empty(Broken());
    }


    private void HandMovedBlackheart() {
        // Moved by hand from Programs up: the include fixed, the sample paths in the part not.
        Write(@"S\Blackheart.sfz", "#include \"Programs/bh_a.sfz\"\n");
        Write(@"S\Programs\bh_a.sfz", "<region> sample=..\\Samples\\bh\\x.wav key=60\n");
        Write(@"S\Samples\bh\x.wav", "");
        Assert.Contains(@"D:\S\Blackheart.sfz", Broken().Keys);
    }


    [Fact]
    public void HandMovedRoot_IsFixedByTheNextMove() {
        HandMovedBlackheart();
        Move(new[] { (@"S\Blackheart.sfz", @"S\Programs\Blackheart.sfz") }, @"S\Blackheart.sfz");

        _files.Clear();
        HandMovedBlackheart();
        Move(new[] { (@"S\Blackheart.sfz", @"S\Новая\Blackheart.sfz") }, @"S\Blackheart.sfz");
    }


    [Fact]
    public void BrokenBefore_IsLeftAlone() {
        Write(@"a\k.sfz", "<region> sample=gone.wav\n<region> sample=x.wav\n");
        Write(@"a\x.wav", "");

        var ch = Move(new[] { (@"a\k.sfz", @"b\k.sfz") });

        Assert.Equal(new[] { new SfzChange(1, null, "<control>\ndefault_path=../a/") }, ch);
    }


    [Fact]
    public void OtherDrive_IsAProblem() {
        Write(@"a\k.sfz", "<control>\ndefault_path=w/\n<region> sample=x.wav\n");
        Write(@"a\w\x.wav", "");
        var plan = SfzRelink.Plan(new[] { (@"D:\a\k.sfz", @"E:\k.sfz") }, new[] { @"D:\a\k.sfz" },
            p => _files.TryGetValue(p, out byte[]? b) ? b : null, Exists);

        Assert.Equal(SfzProblemKind.OtherDrive, plan.Problems.Single().Kind);
    }


    [Fact]
    public void Latin1File_CannotTakeACyrillicPath() {
        Write(@"a\k.sfz", Encoding.Latin1.GetBytes("// \xe9\n<control>\ndefault_path=w/\n<region> sample=x.wav\n"));
        Write(@"a\w\x.wav", "");

        var plan = Plan((@"a\k.sfz", @"Ключ\k.sfz"));

        Assert.Empty(plan.Problems);      // "../a/w/" is plain ASCII
        Write(@"Скрипка\w\x.wav", "");
        Write(@"Скрипка\k.sfz", Encoding.Latin1.GetBytes("// \xe9\n<control>\ndefault_path=w/\n<region> sample=x.wav\n"));

        Assert.Equal(SfzProblemKind.Encoding, Plan((@"Скрипка\k.sfz", @"b\k.sfz")).Problems.Single().Kind);
    }


    [Fact]
    public void Copy_SamePlan_OriginalUntouched() {
        Write(@"a\k.sfz", "<control>\ndefault_path=w/\n<region> sample=x.wav\n");
        Write(@"a\w\x.wav", "");

        var plan = Plan((@"a\k.sfz", @"b\k.sfz"));

        var edit = plan.Edits.Single();
        Assert.Equal((@"D:\a\k.sfz", @"D:\b\k.sfz"), (edit.OldPath, edit.NewPath));
        Assert.Equal(Read(@"a\k.sfz"), edit.OldBytes);
        Assert.Equal("<control>\ndefault_path=../a/w/\n<region> sample=x.wav\n", Encoding.UTF8.GetString(edit.NewBytes));
    }


    private static byte[] Replace(byte[] data, string from, string to) {
        string s = Encoding.Latin1.GetString(data);

        return Encoding.Latin1.GetBytes(s.Replace(from, to, StringComparison.Ordinal));
    }
}
