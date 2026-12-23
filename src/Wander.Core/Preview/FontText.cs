using System.Text;

namespace Wander.Core.Preview;

/// <summary>A piece of a sample line: characters the font draws itself, or a box for each it lacks.</summary>
/// <param name="Text">The characters; for a missing piece, a box each.</param>
/// <param name="Missing">The font lacks these: the pane sets the boxes dimmed, in its own font.</param>
public sealed record FontRun(string Text, bool Missing);


/// <summary>
/// A sample text set in a font, only the font's own glyphs (PLAN "Просмотр
/// - доработки", fonts): WPF would take a character the font lacks from a
/// fallback font, and the line would show glyphs that are not this font's.
/// A character the font lacks is a dimmed box instead (decision 2026-12-15:
/// the boxes say it, no caption).
/// </summary>
public static class FontText {
    /// <summary>What stands for a character the font lacks.</summary>
    public const string Box = "□";


    /// <summary>
    /// <paramref name="text"/> cut into runs by whether the font draws each
    /// character (<paramref name="has"/>, by code point): a surrogate pair is
    /// one character, white space is always the font's.
    /// </summary>
    public static IReadOnlyList<FontRun> Runs(string text, Func<int, bool> has) {
        var runs = new List<FontRun>();
        var piece = new StringBuilder();
        bool missing = false;
        for (int i = 0; i < text.Length; i++) {
            int code = CodeAt(text, i, out int length);
            bool lacks = !char.IsWhiteSpace(text, i) && !has(code);
            if (lacks != missing && piece.Length > 0) {
                runs.Add(new FontRun(piece.ToString(), missing));
                piece.Clear();
            }
            missing = lacks;
            piece.Append(lacks ? Box : text.AsSpan(i, length));
            i += length - 1;
        }
        if (piece.Length > 0) {
            runs.Add(new FontRun(piece.ToString(), missing));
        }

        return runs;
    }

    /// <summary>Whether the font draws every character of <paramref name="text"/> but white space.</summary>
    public static bool Covers(string text, Func<int, bool> has) {
        for (int i = 0; i < text.Length; i++) {
            int code = CodeAt(text, i, out int length);
            if (!char.IsWhiteSpace(text, i) && !has(code)) {
                return false;
            }
            i += length - 1;
        }

        return true;
    }

    /// <summary>
    /// The text to set: the user's own when there is any, else the first of
    /// <paramref name="candidates"/> (pangrams) the font covers whole; null
    /// when it covers none.
    /// </summary>
    public static string? Pick(string? own, IReadOnlyList<string> candidates, Func<int, bool> has) {
        if (!string.IsNullOrWhiteSpace(own)) {
            return own;
        }

        return candidates.FirstOrDefault(c => Covers(c, has));
    }

    private static int CodeAt(string text, int i, out int length) {
        if (char.IsHighSurrogate(text[i]) && i + 1 < text.Length && char.IsLowSurrogate(text[i + 1])) {
            length = 2;

            return char.ConvertToUtf32(text[i], text[i + 1]);
        }
        length = 1;

        return text[i];
    }
}
