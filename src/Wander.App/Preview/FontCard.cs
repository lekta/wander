using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Media;
using Wander.App.Resources;
using Wander.Core.Preview;

namespace Wander.App.Preview;

/// <summary>One line of a font's samples: the text in pieces (<see cref="FontText.Runs"/>), and the size it is set in.</summary>
public sealed record FontSample(double Size, IReadOnlyList<FontRun> Runs);


/// <summary>
/// A face of a font file as the pane shows it: the face to set text in, its
/// names, its facts, the alphabet lines it has, and which characters it
/// draws itself (<see cref="Has"/>, by code point) - the sample text is
/// set by them as it is typed (<see cref="FontCard.Samples"/>).
/// </summary>
/// <param name="Title">Family and face: "Cambria Math Regular".</param>
/// <param name="OwnLine">The first characters it maps, for a font with no letters.</param>
public sealed record FontFace(
    FontFamily Family, FontStyle Style, FontWeight Weight, FontStretch Stretch,
    string Title, IReadOnlyList<PreviewFact> Facts, IReadOnlyList<FontSample> Alphabet,
    Func<int, bool> Has, bool Symbol, string OwnLine);


/// <summary>
/// The card of a font file: the family and face names, version, designer,
/// glyph count and copyright from its name table (WPF's
/// <see cref="GlyphTypeface"/>), then a pangram - or the user's own text -
/// at sizes from text to display, then the letters and figures it has.
/// Only what the font has is set: WPF would take a character it lacks from
/// a fallback font, and the sample would show glyphs that are not this
/// font's. The pangram goes whole or not at all; the user's text has a
/// dimmed box for each character the font lacks (<see cref="FontText"/>);
/// the alphabet lines keep the characters the font has. A font with none of
/// them - icons - shows the first of the characters it does have. A symbol
/// font sets ASCII text in its pictures: WPF maps 0x20-0xFF onto them, as
/// Word does (stand 2026-12-15).
/// </summary>
internal static class FontCard {
    private const string EnglishSample = "The quick brown fox jumps over the lazy dog";

    private const double AlphabetSize = 20;

    /// <summary>How many of its own characters a font without letters shows.</summary>
    private const int OwnCharacters = 64;

    /// <summary>To 48: the 72 under it was taller than the pane (2026-10-09).</summary>
    private static readonly double[] _sizes = { 12, 16, 24, 32, 48 };

    private static readonly string[] _alphabet = {
        "АБВГДЕЁЖЗИЙКЛМНОПРСТУФХЦЧШЩЪЫЬЭЮЯ",
        "абвгдеёжзийклмнопрстуфхцчшщъыьэюя",
        "ABCDEFGHIJKLMNOPQRSTUVWXYZ",
        "abcdefghijklmnopqrstuvwxyz",
        "0123456789",
        ".,:;!?()[]{}«»“”—–-+=*/\\@#$%&",
    };


    /// <summary>
    /// Face <paramref name="index"/> of the font at <paramref name="path"/> -
    /// a copy the caller made, alone in its folder, as WPF does not let a
    /// font file go. Null when it is not a font WPF reads, or has no such face.
    ///
    /// <para>
    /// The faces are the folder's typefaces that are not simulated:
    /// <c>Fonts.GetTypefaces</c> given a file lists the whole folder,
    /// simulated bold and italic included (stand 2026-10-09) - which is why
    /// the copy is alone there; face N of a collection is the one whose
    /// glyphs' address ends in <c>#N</c> (stand 2026-12-15).
    /// </para>
    /// </summary>
    public static FontFace? Read(string path, int index = 0) {
        Typeface? typeface;
        GlyphTypeface? glyphs = null;
        try {
            string fragment = index == 0 ? "" : "#" + index.ToString(CultureInfo.InvariantCulture);
            typeface = Fonts.GetTypefaces(new Uri(path))
                .Where(t => !t.IsBoldSimulated && !t.IsObliqueSimulated)
                .FirstOrDefault(t => t.TryGetGlyphTypeface(out glyphs) && glyphs.FontUri.Fragment == fragment);
            if (typeface is null || !typeface.TryGetGlyphTypeface(out glyphs)) {
                return null;
            }
        } catch (Exception ex) when (
            ex is ArgumentException or IOException or UriFormatException or UnauthorizedAccessException or NullReferenceException) {
            return null;
        }

        string family = Name(glyphs.Win32FamilyNames) ?? Name(glyphs.FamilyNames) ?? Path.GetFileNameWithoutExtension(path);
        string style = Name(glyphs.Win32FaceNames) ?? Name(glyphs.FaceNames) ?? "";
        int faces = CollectionSize(path);

        var facts = new List<PreviewFact>();
        Add(facts, Strings.PreviewFontFace, style);
        Add(facts, Strings.PreviewFontVersion, Name(glyphs.VersionStrings));
        Add(facts, Strings.PreviewFontMaker, Name(glyphs.DesignerNames) ?? Name(glyphs.ManufacturerNames));
        Add(facts, Strings.PreviewFontGlyphs, glyphs.GlyphCount.ToString("N0", CultureInfo.CurrentCulture));
        if (faces > 1) {
            Add(facts, Strings.PreviewFontFaces, faces.ToString(CultureInfo.CurrentCulture));
        }
        // The first line: past it, a font's notice turns into licences.
        Add(facts, Strings.PreviewFontCopyright, Name(glyphs.Copyrights)?.Split('\n')[0].Trim());

        // A copy of the map, not the map: asked on the UI thread as the text is typed.
        var own = new HashSet<int>(glyphs.CharacterToGlyphMap.Where(pair => pair.Value != 0).Select(pair => pair.Key));
        Func<int, bool> has = own.Contains;

        var alphabet = new List<FontSample>();
        foreach (string line in glyphs.Symbol ? [] : _alphabet) {
            string covered = string.Concat(line.Where(c => has(c)));
            if (covered.Length > 0) {
                alphabet.Add(new FontSample(AlphabetSize, [new FontRun(covered, false)]));
            }
        }

        return new FontFace(typeface.FontFamily, glyphs.Style, glyphs.Weight, glyphs.Stretch,
            style.Length > 0 ? $"{family} {style}" : family, facts, alphabet, has, glyphs.Symbol, OwnLine(glyphs));
    }

    /// <summary>
    /// The card's samples for <paramref name="own"/> - the user's text, or
    /// none: the pangram (or the text) at each size, then the alphabet; a
    /// font with neither, its own first characters.
    /// </summary>
    public static IReadOnlyList<FontSample> Samples(FontFace face, string? own) {
        var samples = new List<FontSample>();
        bool typed = !string.IsNullOrWhiteSpace(own);
        if ((typed || !face.Symbol) && FontText.Pick(own, Pangrams, face.Has) is { } text) {
            var runs = FontText.Runs(text, face.Has);
            samples.AddRange(_sizes.Select(size => new FontSample(size, runs)));
        }
        samples.AddRange(face.Alphabet);
        if (samples.Count == 0 && face.OwnLine.Length > 0) {
            samples.Add(new FontSample(AlphabetSize, [new FontRun(face.OwnLine, false)]));
        }

        return samples;
    }

    /// <summary>A row's line: the user's text, else a pangram it covers, else its own first characters.</summary>
    public static IReadOnlyList<FontRun> Line(FontFace face, string? own) {
        string text = FontText.Pick(own, Pangrams, face.Has) ?? (face.OwnLine.Length > 0 ? face.OwnLine : EnglishSample);

        return FontText.Runs(text, face.Has);
    }

    /// <summary>Faces in the font file: several in a TrueType collection.</summary>
    public static int CollectionSize(string path) {
        try {
            using var file = File.OpenRead(path);

            return FontHeader.FaceCount(file);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return 1;
        }
    }

    /// <summary>The interface language's pangram, then the English one.</summary>
    private static string[] Pangrams => [Strings.PreviewFontSample, EnglishSample];


    /// <summary>The name in the interface's language, else in English, else the first the font has.</summary>
    private static string? Name(IDictionary<CultureInfo, string> names) {
        if (names.Count == 0) {
            return null;
        }
        if (names.TryGetValue(CultureInfo.CurrentUICulture, out string? local) && local.Length > 0) {
            return local.Trim();
        }
        if (names.TryGetValue(CultureInfo.GetCultureInfo("en-US"), out string? english) && english.Length > 0) {
            return english.Trim();
        }

        return names.Values.FirstOrDefault(v => v.Length > 0)?.Trim();
    }

    /// <summary>
    /// The first characters the font maps, a space between: what an icon or
    /// symbol font has instead of letters. Controls, spaces and characters
    /// mapped to the empty glyph are skipped.
    /// </summary>
    private static string OwnLine(GlyphTypeface glyphs) {
        var own = glyphs.CharacterToGlyphMap
            .Where(pair => pair.Value != 0 && pair.Key > 0x20 && !IsControlOrSpace(pair.Key))
            .Select(pair => pair.Key)
            .Order()
            .Take(OwnCharacters)
            .Select(char.ConvertFromUtf32);

        return string.Join(" ", own);
    }

    private static bool IsControlOrSpace(int code) {
        return code is (>= 0x7F and <= 0xA0) or (>= 0xD800 and <= 0xDFFF) or 0x2028 or 0x2029
            || (code <= 0xFFFF && char.IsWhiteSpace((char)code));
    }

    private static void Add(List<PreviewFact> facts, string label, string? value) {
        if (!string.IsNullOrWhiteSpace(value)) {
            facts.Add(new PreviewFact(label, value));
        }
    }
}
