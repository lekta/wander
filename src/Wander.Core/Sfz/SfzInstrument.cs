using System.Globalization;

namespace Wander.Core.Sfz;

/// <summary>
/// One region with everything it inherits from <c>&lt;global&gt;</c>,
/// <c>&lt;master&gt;</c> and <c>&lt;group&gt;</c>. Defaults are SFZ's:
/// keys 0..127, velocities 1..127, <c>pitch_keycenter</c> 60 unless
/// <c>key=</c> set it. <see cref="Sample"/> is the full path by the root
/// rule, null for a generator (<c>*sine</c>) or no sample at all.
/// <see cref="AmpegRelease"/> is null when the file does not say.
/// </summary>
public sealed record SfzRegion(
    int LoKey,
    int HiKey,
    int LoVel,
    int HiVel,
    int PitchKeycenter,
    int Transpose,
    int Tune,
    double? AmpegRelease,
    string? Sample,
    bool SampleExists,
    int? SwitchLast) {
    /// <summary>The frequency ratio that plays <paramref name="key"/> from this region's sample: from pitch_keycenter, with transpose and tune.</summary>
    public double Ratio(int key) => Math.Pow(2, (key - PitchKeycenter + Transpose + Tune / 100.0) / 12.0);


    /// <summary>Whether a note of this key and velocity, with this key switch down, sounds this region.</summary>
    public bool Plays(int key, int velocity, int? activeSwitch) {
        return key >= LoKey && key <= HiKey && velocity >= LoVel && velocity <= HiVel
            && (SwitchLast is null || SwitchLast == activeSwitch);
    }
}


/// <summary>An <c>#include</c> of the root file: its line, the value as written and the file it reaches, null when none.</summary>
public sealed record SfzInclude(int Line, string Value, string? Path);


/// <summary>
/// What an instrument plays, read from its root .sfz and the files it
/// includes - the facts the preview panel draws: regions by key and
/// velocity, key switches, includes, missing samples. Paths are Windows
/// full paths; the files are read through <c>read</c> (null - not there)
/// and samples checked through <c>exists</c>, so the rule runs in tests on
/// bytes alone.
/// </summary>
public sealed class SfzInstrument {
    private const int MaxDepth = 20;


    private SfzInstrument() {
    }


    public IReadOnlyList<SfzRegion> Regions { get; private set; } = Array.Empty<SfzRegion>();

    /// <summary>Key switches by note with their labels, from the root and its parts.</summary>
    public IReadOnlyList<(int Key, string Label)> Switches { get; private set; } = Array.Empty<(int, string)>();

    public int? SwitchLo { get; private set; }

    public int? SwitchHi { get; private set; }

    public int? SwitchDefault { get; private set; }

    /// <summary>The root file's own includes.</summary>
    public IReadOnlyList<SfzInclude> Includes { get; private set; } = Array.Empty<SfzInclude>();

    /// <summary>Sample files referenced but not found, each once, in the order met.</summary>
    public IReadOnlyList<string> MissingSamples { get; private set; } = Array.Empty<string>();


    public static SfzInstrument Read(string rootPath, Func<string, SfzFile?> read, Func<string, bool> exists) {
        var walker = new Walker(SfzPath.Norm(rootPath), read, exists);
        walker.Run();

        var inst = new SfzInstrument {
            Regions = walker.Regions,
            Includes = walker.Includes,
            MissingSamples = walker.Missing,
        };
        inst.CollectSwitches(walker.Parts);

        return inst;
    }


    private void CollectSwitches(IReadOnlyList<SfzFile> parts) {
        var found = new SortedDictionary<int, string>();
        int? lo = null;
        int? hi = null;
        int? def = null;
        foreach (var f in parts) {
            foreach (var (key, label) in f.Switches()) {
                if (!found.TryGetValue(key, out string? had) || had.Length == 0) {
                    found[key] = label;
                }
            }

            var keys = f.SwitchKeys();
            if (keys.Lo is { } a) {
                lo = lo is null ? a : Math.Min(lo.Value, a);
                hi = hi is null ? keys.Hi : Math.Max(hi.Value, keys.Hi!.Value);
            }
            def ??= keys.Default;
        }
        if (found.Count > 0) {
            lo = lo is null ? found.Keys.First() : Math.Min(lo.Value, found.Keys.First());
            hi = hi is null ? found.Keys.Last() : Math.Max(hi.Value, found.Keys.Last());
        }

        Switches = found.Select(p => (p.Key, p.Value)).ToList();
        SwitchLo = lo;
        SwitchHi = hi;
        SwitchDefault = def;
    }


    // --- The walk ----------------------------------------------------------

    private sealed class Walker {
        private readonly string _root;
        private readonly string _base;
        private readonly Func<string, SfzFile?> _read;
        private readonly Func<string, bool> _exists;
        private readonly Dictionary<string, string> _defines = new(StringComparer.Ordinal);
        private readonly HashSet<string> _seenParts = new(StringComparer.OrdinalIgnoreCase);
        private readonly HashSet<string> _seenMissing = new(StringComparer.OrdinalIgnoreCase);
        private Dictionary<string, string> _global = new();
        private Dictionary<string, string> _master = new();
        private Dictionary<string, string> _group = new();
        private Dictionary<string, string>? _region;
        private Dictionary<string, string>? _level;
        private string _defaultPath = "";


        public Walker(string root, Func<string, SfzFile?> read, Func<string, bool> exists) {
            _root = root;
            _base = SfzPath.DirName(root);
            _read = read;
            _exists = exists;
        }


        public List<SfzRegion> Regions { get; } = new();

        public List<SfzInclude> Includes { get; } = new();

        public List<string> Missing { get; } = new();

        public List<SfzFile> Parts { get; } = new();


        public void Run() {
            Go(_root, 0);
            FlushRegion();
        }


        private void Go(string path, int depth) {
            if (depth > MaxDepth) {
                return;
            }

            var f = _read(SfzPath.ToWindows(path));
            if (f is null) {
                return;
            }
            if (_seenParts.Add(path)) {
                Parts.Add(f);
            }

            foreach (var t in f.Tokens) {
                switch (t.Kind) {
                    case SfzTokenKind.Define:
                        _defines[t.Name] = t.Value;
                        break;
                    case SfzTokenKind.Header:
                        Header(t.Name);
                        break;
                    case SfzTokenKind.Include:
                        Include(t, depth, path);
                        break;
                    case SfzTokenKind.Opcode:
                        Opcode(t);
                        break;
                }
            }
        }


        private void Include(SfzToken t, int depth, string from) {
            string v = SfzPath.Expand(t.Value, _defines);
            string? target = SfzPath.IsAbsolute(v) ? SfzPath.Norm(v) : SfzPath.Join(_base, v);
            bool found = _read(SfzPath.ToWindows(target)) is not null;
            if (SfzPath.SameAs(from, _root)) {
                Includes.Add(new SfzInclude(t.Line, t.Value, found ? SfzPath.ToWindows(target) : null));
            }
            if (found) {
                Go(target, depth + 1);
            }
        }


        private void Header(string name) {
            switch (name) {
                case "control":
                    FlushRegion();
                    _defaultPath = "";
                    _level = null;
                    break;
                case "global":
                    FlushRegion();
                    _global = new();
                    _master = new();
                    _group = new();
                    _level = _global;
                    break;
                case "master":
                    FlushRegion();
                    _master = new();
                    _group = new();
                    _level = _master;
                    break;
                case "group":
                    FlushRegion();
                    _group = new();
                    _level = _group;
                    break;
                case "region":
                    FlushRegion();
                    _region = new();
                    _level = _region;
                    break;
                default:
                    FlushRegion();
                    _level = null;
                    break;
            }
        }


        private void Opcode(SfzToken t) {
            if (t.Name == "default_path") {
                _defaultPath = SfzPath.Expand(t.Value, _defines);

                return;
            }
            if (_level is null) {
                return;
            }

            string value = SfzPath.Expand(t.Value, _defines);
            if (t.Name == "key") {
                _level["lokey"] = value;
                _level["hikey"] = value;
                _level["pitch_keycenter"] = value;
            } else if (t.Name == "sample") {
                string v = SfzPath.Expand(t.Value, _defines);
                _level["sample"] = v.StartsWith('*') ? "" : SfzPath.Target(_base, _defaultPath, v);
            } else {
                _level[t.Name] = value;
            }
        }


        private void FlushRegion() {
            if (_region is null) {
                return;
            }

            var op = new Dictionary<string, string>(_global);
            foreach (var level in new[] { _master, _group, _region }) {
                foreach (var (k, v) in level) {
                    op[k] = v;
                }
            }
            _region = null;

            string? sample = op.TryGetValue("sample", out string? s) && s.Length > 0 ? SfzPath.ToWindows(s) : null;
            bool there = sample is not null && _exists(sample);
            if (sample is not null && !there && _seenMissing.Add(sample)) {
                Missing.Add(sample);
            }

            Regions.Add(new SfzRegion(
                Key(op, "lokey") ?? 0,
                Key(op, "hikey") ?? 127,
                Int(op, "lovel") ?? 1,
                Int(op, "hivel") ?? 127,
                Key(op, "pitch_keycenter") ?? 60,
                Int(op, "transpose") ?? 0,
                Int(op, "tune") ?? 0,
                op.TryGetValue("ampeg_release", out string? r)
                    && double.TryParse(r, NumberStyles.Float, CultureInfo.InvariantCulture, out double rel) ? rel : null,
                sample,
                there,
                Key(op, "sw_last")));
        }


        private static int? Key(Dictionary<string, string> op, string name) {
            return op.TryGetValue(name, out string? v) ? SfzNotes.KeyNumber(v) : null;
        }


        private static int? Int(Dictionary<string, string> op, string name) {
            return op.TryGetValue(name, out string? v)
                && int.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) ? n : null;
        }
    }
}
