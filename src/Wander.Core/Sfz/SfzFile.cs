using System.Text;
using System.Text.RegularExpressions;

namespace Wander.Core.Sfz;

public enum SfzTokenKind {
    Header,
    Include,
    Define,
    Opcode,
}


/// <summary>
/// One piece of an SFZ text. <see cref="Start"/> and <see cref="End"/> bound
/// <see cref="Value"/> in <see cref="SfzFile.Text"/> - the span a path edit
/// replaces. For a header the value is empty and the span is the whole tag.
/// </summary>
public sealed record SfzToken(SfzTokenKind Kind, string Name, string Value, int Start, int End, int Line);


/// <summary>
/// An SFZ file read from its bytes: tokens with offsets, and the way back to
/// the same bytes. UTF-8 when the bytes are valid UTF-8, otherwise Latin-1,
/// which maps every byte to a character and back - so a file is written back
/// byte for byte outside the edited spans, BOM and line ends included.
///
/// <para>
/// The tokenizer follows sforzando/ARIA: comments <c>//</c> and
/// <c>/* */</c>, headers <c>&lt;name&gt;</c>, <c>#include "..."</c>,
/// <c>#define $VAR value</c>, opcodes <c>name=</c>. A <c>sample</c> or
/// <c>default_path</c> value may hold spaces and runs to the next
/// <c>name=</c>, <c>&lt;</c> or <c>//</c>; other values end at whitespace.
/// </para>
/// </summary>
public sealed partial class SfzFile {
    private static readonly Encoding _strictUtf8 = new UTF8Encoding(false, true);


    private SfzFile(byte[] data, bool hasBom, Encoding encoding, string text) {
        Data = data;
        HasBom = hasBom;
        Encoding = encoding;
        Text = text;
        Eol = text.Contains("\r\n", StringComparison.Ordinal) ? "\r\n" : "\n";
        Tokens = Tokenize(text);
    }


    public byte[] Data { get; }

    public bool HasBom { get; }

    public Encoding Encoding { get; }

    public string Text { get; }

    /// <summary>The line end to use for an inserted line.</summary>
    public string Eol { get; }

    public IReadOnlyList<SfzToken> Tokens { get; }

    public int RegionCount => Tokens.Count(t => t.Kind == SfzTokenKind.Header && t.Name == "region");

    public bool HasSwitches => Tokens.Any(t => t.Kind == SfzTokenKind.Opcode && t.Name.StartsWith("sw_", StringComparison.Ordinal));


    /// <summary>Extensions read as SFZ: instruments and their headers.</summary>
    public static bool IsSfzPath(string path) {
        return path.EndsWith(".sfz", StringComparison.OrdinalIgnoreCase)
            || path.EndsWith(".sfzh", StringComparison.OrdinalIgnoreCase);
    }


    public static SfzFile Parse(byte[] data) {
        bool bom = data.Length >= 3 && data[0] == 0xEF && data[1] == 0xBB && data[2] == 0xBF;
        int skip = bom ? 3 : 0;
        Encoding encoding;
        string text;
        try {
            text = _strictUtf8.GetString(data, skip, data.Length - skip);
            encoding = _strictUtf8;
        } catch (DecoderFallbackException) {
            text = Encoding.Latin1.GetString(data, skip, data.Length - skip);
            encoding = Encoding.Latin1;
        }

        return new SfzFile(data, bom, encoding, text);
    }


    /// <summary>The text back to bytes the way this file was written.</summary>
    public byte[] Encode(string text) {
        byte[] body = Encoding.GetBytes(text);
        if (!HasBom) {
            return body;
        }

        var result = new byte[body.Length + 3];
        result[0] = 0xEF;
        result[1] = 0xBB;
        result[2] = 0xBF;
        body.CopyTo(result, 3);

        return result;
    }


    /// <summary>The file's own key range by lokey / hikey / key, regions not told apart; nulls when none.</summary>
    public (int? Lo, int? Hi) Keys() {
        int? lo = null;
        int? hi = null;
        foreach (var t in Tokens) {
            if (t.Kind != SfzTokenKind.Opcode || t.Name is not ("lokey" or "hikey" or "key")) {
                continue;
            }

            int? n = SfzNotes.KeyNumber(t.Value);
            if (n is null) {
                continue;
            }

            if (t.Name is "lokey" or "key") {
                lo = lo is null ? n : Math.Min(lo.Value, n.Value);
            }
            if (t.Name is "hikey" or "key") {
                hi = hi is null ? n : Math.Max(hi.Value, n.Value);
            }
        }

        return (lo, hi);
    }


    /// <summary>A label that may hold spaces: to the line end, the next <c>name=</c>, <c>&lt;</c> or comment.</summary>
    public string Label(SfzToken token) {
        int end = Text.IndexOf('\n', token.Start);
        string rest = Text[token.Start..(end < 0 ? Text.Length : end)];
        var cut = PathCut().Match(rest);
        string v = cut.Success ? rest[..cut.Index] : rest;

        return v.Trim();
    }


    /// <summary>
    /// Key switches by note: <c>sw_last</c> (or a one-note <c>sw_lokey</c>
    /// range) of a header with its <c>sw_label</c>; a note without a label
    /// gets an empty one.
    /// </summary>
    public IReadOnlyList<(int Key, string Label)> Switches() {
        var found = new SortedDictionary<int, string>();
        var current = new Dictionary<string, int?>();
        string? label = null;

        void Flush() {
            current.TryGetValue("sw_last", out int? key);
            if (key is null) {
                current.TryGetValue("sw_lokey", out int? lo);
                int? hi = current.TryGetValue("sw_hikey", out int? h) ? h : lo;
                if (hi == lo) {
                    key = lo;
                }
            }
            if (key is { } k && (!found.TryGetValue(k, out string? had) || had.Length == 0)) {
                found[k] = label ?? "";
            }
        }

        foreach (var t in Tokens) {
            if (t.Kind == SfzTokenKind.Header) {
                Flush();
                current.Clear();
                label = null;
            } else if (t.Kind == SfzTokenKind.Opcode && t.Name is "sw_last" or "sw_lokey" or "sw_hikey") {
                current[t.Name] = SfzNotes.KeyNumber(t.Value);
            } else if (t.Kind == SfzTokenKind.Opcode && t.Name == "sw_label") {
                label = Label(t);
            }
        }
        Flush();

        return found.Select(p => (p.Key, p.Value)).ToList();
    }


    /// <summary>The control keys: lowest and highest by sw_lokey / sw_hikey, and the first sw_default.</summary>
    public (int? Lo, int? Hi, int? Default) SwitchKeys() {
        int? lo = null;
        int? hi = null;
        int? def = null;
        foreach (var t in Tokens) {
            if (t.Kind != SfzTokenKind.Opcode || t.Name is not ("sw_lokey" or "sw_hikey" or "sw_default")) {
                continue;
            }

            int? n = SfzNotes.KeyNumber(t.Value);
            if (n is null) {
                continue;
            }

            if (t.Name == "sw_default") {
                def ??= n;
            } else {
                lo = lo is null ? n : Math.Min(lo.Value, n.Value);
                hi = hi is null ? n : Math.Max(hi.Value, n.Value);
            }
        }

        return (lo, hi, def);
    }


    private static List<SfzToken> Tokenize(string text) {
        var tokens = new List<SfzToken>();
        int line = 1;
        int counted = 0;
        foreach (Match m in TokenPattern().Matches(text)) {
            for (int i = counted; i < m.Index; i++) {
                if (text[i] == '\n') {
                    line++;
                }
            }
            counted = m.Index;

            if (m.Groups[1].Success) {
                tokens.Add(new SfzToken(SfzTokenKind.Header, m.Groups[1].Value.ToLowerInvariant(), "", m.Index, m.Index + m.Length, line));
            } else if (m.Groups[2].Success) {
                var g = m.Groups[2];
                tokens.Add(new SfzToken(SfzTokenKind.Include, "", g.Value, g.Index, g.Index + g.Length, line));
            } else if (m.Groups[3].Success) {
                var g = m.Groups[4];
                int comment = g.Value.IndexOf("//", StringComparison.Ordinal);
                string v = (comment < 0 ? g.Value : g.Value[..comment]).TrimEnd();
                tokens.Add(new SfzToken(SfzTokenKind.Define, m.Groups[3].Value, v, g.Index, g.Index + v.Length, line));
            } else if (m.Groups[5].Success) {
                string name = m.Groups[5].Value;
                int start = m.Index + m.Length;
                int eol = text.IndexOf('\n', start);
                string rest = text[start..(eol < 0 ? text.Length : eol)];
                var cut = name is "sample" or "default_path" ? PathCut().Match(rest) : SpaceCut().Match(rest);
                string v = (cut.Success ? rest[..cut.Index] : rest).TrimEnd();
                tokens.Add(new SfzToken(SfzTokenKind.Opcode, name, v, start, start + v.Length, line));
            }
        }

        return tokens;
    }


    [GeneratedRegex(@"//[^\n]*|/\*.*?\*/|<(\w+)>|#include[ \t]+""([^""\r\n]*)""|#define[ \t]+(\$\w+)[ \t]+([^\r\n]*)|([A-Za-z0-9_]+)=", RegexOptions.Singleline)]
    private static partial Regex TokenPattern();


    [GeneratedRegex(@"\s+[A-Za-z0-9_]+=|<|//")]
    private static partial Regex PathCut();


    [GeneratedRegex(@"\s")]
    private static partial Regex SpaceCut();
}
