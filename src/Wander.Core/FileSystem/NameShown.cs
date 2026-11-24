using System.Text;

namespace Wander.Core.FileSystem;

/// <summary>
/// A name as the user is shown it (audit 2026-11-18, V11). The marks that
/// turn the direction of text, and the invisible ones that do the same,
/// are drawn as what they are - <c>[U+202E]</c> - so
/// <c>invoice[U+202E]fdp.exe</c> no longer passes for <c>invoiceexe.pdf</c>.
/// Only what is shown: renaming, sorting, search and every operation use
/// the name on disk.
/// </summary>
public static class NameShown {
    /// <summary><paramref name="text"/> - a name, a path, a line of status - with every such mark made visible; the same string when it has none.</summary>
    public static string Of(string text) {
        if (string.IsNullOrEmpty(text) || text.AsSpan().IndexOfAny(_marks) < 0) {
            return text;
        }

        var shown = new StringBuilder(text.Length + 16);
        foreach (char c in text) {
            if (IsMark(c)) {
                shown.Append("[U+").Append(((int)c).ToString("X4", System.Globalization.CultureInfo.InvariantCulture)).Append(']');
            } else {
                shown.Append(c);
            }
        }

        return shown.ToString();
    }

    /// <summary>LRE, RLE, PDF, LRO, RLO; LRI, RLI, FSI, PDI; LRM, RLM.</summary>
    private static bool IsMark(char c) {
        return c is (>= '‪' and <= '‮') or (>= '⁦' and <= '⁩') or '‎' or '‏';
    }

    private static readonly System.Buffers.SearchValues<char> _marks = System.Buffers.SearchValues.Create(
        "‪‫‬‭‮⁦⁧⁨⁩‎‏");
}
