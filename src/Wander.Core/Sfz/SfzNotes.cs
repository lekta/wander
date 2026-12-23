using System.Globalization;
using System.Text.RegularExpressions;

namespace Wander.Core.Sfz;

/// <summary>Note numbers as SFZ writes them: a MIDI number or a name, c4 = 60.</summary>
public static partial class SfzNotes {
    private static readonly string[] _names = { "C", "C#", "D", "D#", "E", "F", "F#", "G", "G#", "A", "A#", "B" };


    /// <summary>"60", "c4", "c#4", "eb3", "c-1" -> MIDI number; null when it is neither.</summary>
    public static int? KeyNumber(string value) {
        string v = value.Trim().ToLowerInvariant();
        if (NumberPattern().IsMatch(v)) {
            return int.TryParse(v, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture, out int n) ? n : null;
        }

        var m = NamePattern().Match(v);
        if (!m.Success) {
            return null;
        }

        int step = m.Groups[1].Value[0] switch {
            'c' => 0,
            'd' => 2,
            'e' => 4,
            'f' => 5,
            'g' => 7,
            'a' => 9,
            _ => 11,
        };
        int accidental = m.Groups[2].Value switch { "#" => 1, "b" => -1, _ => 0 };
        int octave = int.Parse(m.Groups[3].Value, NumberStyles.AllowLeadingSign, CultureInfo.InvariantCulture);

        return (octave + 1) * 12 + step + accidental;
    }


    /// <summary>60 -> "C4".</summary>
    public static string KeyName(int key) {
        int octave = (int)Math.Floor(key / 12.0) - 1;

        return _names[((key % 12) + 12) % 12] + octave.ToString(CultureInfo.InvariantCulture);
    }


    [GeneratedRegex(@"^-?\d+$")]
    private static partial Regex NumberPattern();


    [GeneratedRegex(@"^([a-g])([#b]?)(-?\d+)$")]
    private static partial Regex NamePattern();
}
