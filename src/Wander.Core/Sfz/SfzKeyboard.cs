namespace Wander.Core.Sfz;

/// <summary>One key of the on-screen keyboard: its note and where it lies, in fractions of the keyboard's width.</summary>
public readonly record struct SfzKey(int Note, bool Black, double Left, double Width);


/// <summary>
/// The rules of the instrument's on-screen keyboard (docs/prototypes/sfz/,
/// variant A): which octaves it shows, where each key lies, which key and
/// velocity a point hits, which regions a note sounds and how loud. Pure
/// functions; the view draws and plays what they say.
/// </summary>
public static class SfzKeyboard {
    /// <summary>A black key against a white one: as wide, and as tall.</summary>
    public const double BlackShare = 0.62;

    /// <summary>Released over this long when the file does not say (<c>ampeg_release</c>); SFZ's own 1 ms clicks.</summary>
    public const double DefaultRelease = 0.2;

    /// <summary>The octaves shown when the instrument names no key at all: C3 to B4.</summary>
    private const int FallbackLo = 48;
    private const int FallbackHi = 71;


    public static bool IsBlack(int note) => (note % 12) is 1 or 3 or 6 or 8 or 10;


    /// <summary>
    /// The notes the keyboard shows: from the C of the lowest note the
    /// instrument touches - a playing one or a switch - to the B of the
    /// highest, 127 at most. A region that names no key (all 128 by
    /// default) does not widen it: it would make every instrument eleven
    /// octaves.
    /// </summary>
    public static (int Lo, int Hi) Span(SfzInstrument instrument) {
        int lo = int.MaxValue;
        int hi = int.MinValue;
        foreach (var r in instrument.Regions) {
            if (r.LoKey == 0 && r.HiKey == 127) {
                continue;
            }
            lo = Math.Min(lo, r.LoKey);
            hi = Math.Max(hi, r.HiKey);
        }
        foreach (int s in SwitchNotes(instrument)) {
            lo = Math.Min(lo, s);
            hi = Math.Max(hi, s);
        }
        if (lo > hi) {
            return (FallbackLo, FallbackHi);
        }

        return (lo / 12 * 12, Math.Min(127, hi / 12 * 12 + 11));
    }


    /// <summary>The playing range for the facts - lowest to highest key of the regions that name keys; null when none does.</summary>
    public static (int Lo, int Hi)? Range(SfzInstrument instrument) {
        var named = instrument.Regions.Where(r => !(r.LoKey == 0 && r.HiKey == 127)).ToList();

        return named.Count == 0 ? null : (named.Min(r => r.LoKey), named.Max(r => r.HiKey));
    }


    /// <summary>Each key from <paramref name="lo"/> to <paramref name="hi"/>, in note order; white keys share the width evenly.</summary>
    public static IReadOnlyList<SfzKey> Keys(int lo, int hi) {
        int whites = 0;
        for (int n = lo; n <= hi; n++) {
            if (!IsBlack(n)) {
                whites++;
            }
        }
        if (whites == 0) {
            return Array.Empty<SfzKey>();
        }

        double white = 1.0 / whites;
        double black = BlackShare * white;
        var keys = new List<SfzKey>(hi - lo + 1);
        int seen = 0;
        for (int n = lo; n <= hi; n++) {
            if (IsBlack(n)) {
                // Astride the line after the white keys so far.
                keys.Add(new SfzKey(n, true, seen * white - black / 2, black));
            } else {
                keys.Add(new SfzKey(n, false, seen * white, white));
                seen++;
            }
        }

        return keys;
    }


    /// <summary>
    /// The key and velocity at a point of the keyboard, both in fractions
    /// (0 - left or top, 1 - right or bottom); null off the keys. A black
    /// key wins over the white under it. Velocity is the point's height on
    /// the key it hit - lower is louder, 20 at the top edge, 127 at the
    /// bottom (the mockup's rule).
    /// </summary>
    public static (int Note, int Velocity)? HitTest(IReadOnlyList<SfzKey> keys, double x, double y) {
        if (y < 0 || y > 1) {
            return null;
        }
        if (y <= BlackShare) {
            foreach (var k in keys) {
                if (k.Black && x >= k.Left && x < k.Left + k.Width) {
                    return (k.Note, Velocity(y / BlackShare));
                }
            }
        }
        foreach (var k in keys) {
            if (!k.Black && x >= k.Left && x < k.Left + k.Width) {
                return (k.Note, Velocity(y));
            }
        }

        return null;
    }


    /// <summary>Velocity from a height on the key, 0 the top edge, 1 the bottom: 20..127.</summary>
    public static int Velocity(double y) {
        return Math.Clamp((int)Math.Round(20 + 107 * Math.Clamp(y, 0, 1)), 1, 127);
    }


    /// <summary>The linear gain of a velocity - SFZ's default curve (<c>amp_veltrack=100</c>): the square.</summary>
    public static double Gain(int velocity) {
        double v = Math.Clamp(velocity, 0, 127) / 127.0;

        return v * v;
    }


    /// <summary>How long a voice of the region fades out once the key is let go.</summary>
    public static double Release(SfzRegion region) => region.AmpegRelease ?? DefaultRelease;


    /// <summary>
    /// Notes that switch articulations: those with labels, those regions
    /// wait for (<c>sw_last</c>), and <c>sw_default</c>. Not the whole
    /// <c>sw_lokey..sw_hikey</c>: a note in it that no region waits for
    /// switches to silence, and the range spread over the labels painted
    /// octaves of playing keys violet.
    /// </summary>
    public static IReadOnlyList<int> SwitchNotes(SfzInstrument instrument) {
        var notes = new SortedSet<int>(instrument.Switches.Select(s => s.Key));
        notes.UnionWith(instrument.Regions.Where(r => r.SwitchLast is not null).Select(r => r.SwitchLast!.Value));
        if (instrument.SwitchDefault is { } def) {
            notes.Add(def);
        }

        return notes.ToList();
    }


    public static bool IsSwitch(SfzInstrument instrument, int note) => SwitchNotes(instrument).Contains(note);


    /// <summary>The switch down before the first click: the file's <c>sw_default</c>, else the lowest switch; null for none.</summary>
    public static int? FirstSwitch(SfzInstrument instrument) {
        return instrument.SwitchDefault ?? (SwitchNotes(instrument) is { Count: > 0 } s ? s[0] : null);
    }


    /// <summary>The regions that play under <paramref name="activeSwitch"/>, at any velocity: what the keys and the layer strip show.</summary>
    public static IEnumerable<SfzRegion> Live(SfzInstrument instrument, int? activeSwitch) {
        return instrument.Regions.Where(r => r.SwitchLast is null || r.SwitchLast == activeSwitch);
    }


    /// <summary>A region under this switch covers the note, at some velocity.</summary>
    public static bool Covered(SfzInstrument instrument, int note, int? activeSwitch) {
        return Live(instrument, activeSwitch).Any(r => note >= r.LoKey && note <= r.HiKey);
    }


    /// <summary>A region under this switch covering the note points at a sample that is not there.</summary>
    public static bool Missing(SfzInstrument instrument, int note, int? activeSwitch) {
        return Live(instrument, activeSwitch).Any(r => note >= r.LoKey && note <= r.HiKey && r.Sample is not null && !r.SampleExists);
    }


    /// <summary>A region under this switch keeps its real, untransposed sample on the note - the dot on the key.</summary>
    public static bool IsCenter(SfzInstrument instrument, int note, int? activeSwitch) {
        return Live(instrument, activeSwitch).Any(r => r.Sample is not null && r.PitchKeycenter == note && note >= r.LoKey && note <= r.HiKey);
    }


    /// <summary>Every region a note of this key and velocity sounds under the switch - layers and stereo pairs each one voice.</summary>
    public static IReadOnlyList<SfzRegion> Pick(SfzInstrument instrument, int note, int velocity, int? activeSwitch) {
        return instrument.Regions.Where(r => r.Plays(note, velocity, activeSwitch)).ToList();
    }


    /// <summary>How many velocity layers the instrument has: distinct velocity ranges among its regions.</summary>
    public static int Layers(SfzInstrument instrument) {
        return instrument.Regions.Select(r => (r.LoVel, r.HiVel)).Distinct().Count();
    }


    /// <summary>Distinct sample files the regions name.</summary>
    public static int Samples(SfzInstrument instrument) {
        return instrument.Regions.Where(r => r.Sample is not null).Select(r => r.Sample!).Distinct(StringComparer.OrdinalIgnoreCase).Count();
    }
}
