using System.Buffers.Binary;
using System.Globalization;
using System.Text;

namespace Wander.Core.Preview;

/// <summary>What a byte is to the eye: a zero, a printable ASCII character, or anything else.</summary>
public enum HexClass {
    Other,
    Zero,
    Printable,
}

/// <summary>The numbers the bytes at the caret read as, little-endian.</summary>
public readonly record struct HexNumbers(byte U8, short I16, uint U32, int I32, float F32);

/// <summary>
/// How the pane lays a file out in hex (decisions 2026-12-15): offset,
/// the bytes in groups of eight, the ASCII column; no header. A row holds
/// 8, 16, 24 or 32 bytes - as many as fit the pane's width. Every column
/// is a whole number of characters of a monospace font, so the view turns
/// columns into pixels with one multiplication.
/// </summary>
public static class HexLayout {
    /// <summary>The widths a row may take, widest first.</summary>
    private static readonly int[] _widths = [32, 24, 16, 8];

    /// <summary>Spaces between the offset and the bytes, and between the bytes and the text.</summary>
    public const int Gap = 2;


    /// <summary>
    /// Hex digits of the offset column: 4 up to 64 KB, 8 up to 4 GB,
    /// past that as many as the last offset needs.
    /// </summary>
    public static int OffsetDigits(long length) {
        if (length <= 0x10000) {
            return 4;
        }
        if (length <= 0x1_0000_0000) {
            return 8;
        }

        return (int)(64 - long.LeadingZeroCount(length - 1) + 3) / 4;
    }

    public static long RowCount(long length, int perRow) {
        return length <= 0 ? 0 : (length + perRow - 1) / perRow;
    }

    /// <summary>Characters one row takes: offset, gap, bytes with the group gaps, gap, text.</summary>
    public static int RowChars(int perRow, int offsetDigits) {
        return AsciiColumn(perRow, perRow, offsetDigits);
    }

    /// <summary>The widest row of 32, 24, 16 or 8 bytes that fits <paramref name="widthChars"/>; 8 when none does.</summary>
    public static int PerRow(int widthChars, int offsetDigits) {
        foreach (int n in _widths) {
            if (RowChars(n, offsetDigits) <= widthChars) {
                return n;
            }
        }

        return 8;
    }

    /// <summary>The column of the first hex digit of byte <paramref name="k"/> of a row.</summary>
    public static int HexColumn(int k, int offsetDigits) {
        return offsetDigits + Gap + k * 3 + k / 8;
    }

    /// <summary>The column of byte <paramref name="k"/> in the text part.</summary>
    public static int AsciiColumn(int k, int perRow, int offsetDigits) {
        return HexColumn(perRow, offsetDigits) - 2 + Gap + k;
    }

    /// <summary>
    /// The byte of a row under <paramref name="column"/>: its two digits and
    /// the space after them, or its character; null over the offset and the gaps.
    /// </summary>
    public static int? ByteAt(double column, int perRow, int offsetDigits) {
        int ascii = AsciiColumn(0, perRow, offsetDigits);
        if (column >= ascii) {
            int a = (int)(column - ascii);

            return a < perRow ? a : null;
        }

        int first = HexColumn(0, offsetDigits);
        if (column < first) {
            return null;
        }
        for (int k = 0; k < perRow; k++) {
            int start = HexColumn(k, offsetDigits);
            if (column >= start && column < start + 3) {
                return k;
            }
        }

        return null;
    }

    /// <summary>
    /// One row as text: offset, bytes, text. Bytes past the end of the file
    /// are blanks, so the text column of the last row stands where the
    /// others' do.
    /// </summary>
    public static string Row(ReadOnlySpan<byte> bytes, long offset, int perRow, int offsetDigits) {
        var line = new char[RowChars(perRow, offsetDigits)];
        Array.Fill(line, ' ');
        string at = offset.ToString("X" + offsetDigits.ToString(CultureInfo.InvariantCulture), CultureInfo.InvariantCulture);
        at.CopyTo(0, line, 0, at.Length);
        for (int k = 0; k < bytes.Length && k < perRow; k++) {
            int h = HexColumn(k, offsetDigits);
            line[h] = Digit(bytes[k] >> 4);
            line[h + 1] = Digit(bytes[k] & 0xF);
            line[AsciiColumn(k, perRow, offsetDigits)] = Shown(bytes[k]);
        }

        return new string(line);
    }

    public static HexClass Class(byte b) {
        return b == 0 ? HexClass.Zero
            : b is >= 0x20 and < 0x7F ? HexClass.Printable
            : HexClass.Other;
    }

    /// <summary>The character the text column shows: printable ASCII as is, anything else a dot.</summary>
    public static char Shown(byte b) {
        return Class(b) == HexClass.Printable ? (char)b : '.';
    }

    /// <summary>Bytes as hex pairs, <paramref name="perRow"/> to a line ("4F 2A ...").</summary>
    public static string CopyHex(ReadOnlySpan<byte> bytes, int perRow) {
        var text = new StringBuilder(bytes.Length * 3);
        for (int i = 0; i < bytes.Length; i++) {
            if (i > 0) {
                text.Append(i % perRow == 0 ? "\r\n" : " ");
            }
            text.Append(Digit(bytes[i] >> 4)).Append(Digit(bytes[i] & 0xF));
        }

        return text.ToString();
    }

    /// <summary>Bytes as the text column shows them, in one line.</summary>
    public static string CopyText(ReadOnlySpan<byte> bytes) {
        var text = new char[bytes.Length];
        for (int i = 0; i < bytes.Length; i++) {
            text[i] = Shown(bytes[i]);
        }

        return new string(text);
    }

    /// <summary>An offset typed in hex, "0x" optional; null when it is not one.</summary>
    public static long? ParseOffset(string? text) {
        string s = (text ?? "").Trim();
        if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase)) {
            s = s[2..];
        }

        return s.Length is > 0 and <= 16
            && long.TryParse(s, NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out long at) && at >= 0
                ? at
                : null;
    }

    /// <summary>The numbers the first bytes of <paramref name="bytes"/> read as; missing bytes count as zeros.</summary>
    public static HexNumbers Inspect(ReadOnlySpan<byte> bytes) {
        Span<byte> four = stackalloc byte[4];
        four.Clear();
        bytes[..Math.Min(4, bytes.Length)].CopyTo(four);

        return new HexNumbers(
            four[0],
            BinaryPrimitives.ReadInt16LittleEndian(four),
            BinaryPrimitives.ReadUInt32LittleEndian(four),
            BinaryPrimitives.ReadInt32LittleEndian(four),
            BinaryPrimitives.ReadSingleLittleEndian(four));
    }

    private static char Digit(int d) {
        return (char)(d < 10 ? '0' + d : 'A' + d - 10);
    }
}
