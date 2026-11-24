using System.IO.Compression;
using System.Text;
using System.Xml;
using Wander.Core.FileSystem;

namespace Wander.Core.Search;

/// <summary>
/// The office and book formats that are a zip of XML underneath:
/// <c>.docx</c>, <c>.xlsx</c>, <c>.pptx</c>, the OpenDocument three, and
/// <c>.epub</c>.
///
/// <para>
/// They get one extractor rather than six because the only thing that
/// differs is which entries in the zip hold the prose; once opened, all of
/// them answer the same way — every text node in the document is document
/// text. Nothing here knows what a <c>w:t</c> or an <c>a:t</c> is, and
/// that is deliberate: element-level knowledge would be six parsers to
/// keep, and it buys nothing a search needs.
/// </para>
///
/// <para>
/// This is the half of "search inside documents" that costs no
/// dependency. The other half — <c>.doc</c>, <c>.rtf</c>, <c>.pdf</c> — is
/// not a zip and not XML, and is answered by the system's own filters in
/// <c>Wander.Platform.Windows</c>.
/// </para>
/// </summary>
public sealed class ZipDocumentExtractor : IContentExtractor {
    /// <summary>
    /// Where the text stops being collected. A textbook as EPUB is a few
    /// megabytes of prose; a hundred megabytes of it is a generated
    /// spreadsheet, and searching the first eight million characters
    /// answers the question either way.
    /// </summary>
    private const int MaxChars = 8 * 1024 * 1024;

    /// <summary>
    /// What one part may hold, markup included (<c>MaxCharactersInDocument</c>):
    /// a text node is read whole before <see cref="MaxChars"/> is looked at,
    /// and one node of a billion characters is a megabyte of zip (audit
    /// 2026-11-18, V7). Four times the text: a large document's markup is
    /// several times its prose, and it still reads to the text limit.
    /// </summary>
    internal const long MaxXmlChars = 4L * MaxChars;

    private const string XhtmlNamespace = "http://www.w3.org/1999/xhtml";

    private static readonly HashSet<string> _extensions = new(StringComparer.OrdinalIgnoreCase) {
        ".docx", ".xlsx", ".pptx",
        ".odt", ".ods", ".odp",
        ".epub",
    };

    /// <summary>
    /// Local names a line ends after, the same across these formats - a
    /// handful of names, not a parser per format: a paragraph (Word's w:p,
    /// PowerPoint's a:p, OpenDocument's text:p, XHTML's p), a heading
    /// (text:h, h1-h6), a list item, a table row (w:tr, XHTML tr,
    /// table:table-row, Excel's row), one of Excel's shared strings, a line
    /// break (w:br, br).
    /// </summary>
    private static readonly HashSet<string> _lineEnds = new(StringComparer.Ordinal) {
        "p", "h", "h1", "h2", "h3", "h4", "h5", "h6", "li", "tr", "table-row", "row", "si", "br",
    };

    private readonly IFileSystem _fs;
    private readonly long _maxXmlChars;


    public ZipDocumentExtractor(IFileSystem fs) : this(fs, MaxXmlChars) {
    }

    /// <param name="maxXmlChars">What one part may hold, markup included - smaller in a test than a real bomb.</param>
    internal ZipDocumentExtractor(IFileSystem fs, long maxXmlChars) {
        _fs = fs;
        _maxXmlChars = maxXmlChars;
    }


    /// <summary>
    /// Expensive: inflating a document and running an XML reader over it is
    /// tens of milliseconds, and the same document is asked about again on
    /// every re-search of the same tree.
    /// </summary>
    public bool IsExpensive => true;


    public bool CanExtract(string path) {
        return _extensions.Contains(Path.GetExtension(path));
    }


    public string? Extract(string path, CancellationToken token) {
        byte[] bytes;
        try {
            bytes = _fs.ReadAllBytes(path);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or NotSupportedException) {
            return null;
        }

        try {
            using var stream = new MemoryStream(bytes, writable: false);
            using var zip = new ZipArchive(stream, ZipArchiveMode.Read);

            var text = new StringBuilder();
            foreach (var entry in zip.Entries) {
                token.ThrowIfCancellationRequested();
                if (!CarriesText(entry.FullName)) {
                    continue;
                }
                ReadTextNodes(entry, text, _maxXmlChars, token);
                if (text.Length >= MaxChars) {
                    break;
                }
            }

            return text.Length > 0 ? text.ToString() : null;
        } catch (Exception ex) when (ex is InvalidDataException or IOException or NotSupportedException) {
            return null;
        }
    }


    /// <summary>
    /// Which entries of the zip are prose rather than plumbing. Named
    /// rather than pattern-matched on extension because every one of these
    /// packages is full of <c>.xml</c> that is style tables, relationships
    /// and content types — searching those turns "find the word style" into
    /// a hit on every document in the folder.
    /// </summary>
    private static bool CarriesText(string entryPath) {
        // Word: the body, plus what the running head and footnotes hold.
        if (entryPath.StartsWith("word/", StringComparison.OrdinalIgnoreCase)) {
            string name = entryPath["word/".Length..];

            return name.StartsWith("document", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("header", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("footer", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("footnotes", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("endnotes", StringComparison.OrdinalIgnoreCase)
                || name.StartsWith("comments", StringComparison.OrdinalIgnoreCase);
        }

        // Excel: nearly every string in a workbook lives in the shared
        // table; the sheets themselves hold numbers and references to it.
        // The sheets are read anyway for the inline strings that formulas
        // and unshared cells leave behind.
        if (entryPath.StartsWith("xl/", StringComparison.OrdinalIgnoreCase)) {
            return entryPath.Equals("xl/sharedStrings.xml", StringComparison.OrdinalIgnoreCase)
                || entryPath.StartsWith("xl/worksheets/sheet", StringComparison.OrdinalIgnoreCase)
                || entryPath.StartsWith("xl/comments", StringComparison.OrdinalIgnoreCase);
        }

        // PowerPoint: the slides and what is said about them.
        if (entryPath.StartsWith("ppt/slides/slide", StringComparison.OrdinalIgnoreCase)
            || entryPath.StartsWith("ppt/notesSlides/", StringComparison.OrdinalIgnoreCase)) {
            return entryPath.EndsWith(".xml", StringComparison.OrdinalIgnoreCase);
        }

        // OpenDocument keeps the whole document in one part.
        if (entryPath.Equals("content.xml", StringComparison.OrdinalIgnoreCase)) {
            return true;
        }

        // EPUB: the chapters, wherever the publisher chose to put them.
        return entryPath.EndsWith(".xhtml", StringComparison.OrdinalIgnoreCase)
            || entryPath.EndsWith(".html", StringComparison.OrdinalIgnoreCase)
            || entryPath.EndsWith(".htm", StringComparison.OrdinalIgnoreCase);
    }


    /// <summary>
    /// Every text node in one part, separated by spaces, and a line break
    /// where a paragraph ends (<see cref="_lineEnds"/>). Spaces rather than
    /// nothing because a Word paragraph is split into runs at every
    /// formatting change: without a separator, a sentence with one bold
    /// word in it joins into a string no query would ever match. Line
    /// breaks because the preview pane shows this text, and a
    /// document without them is a single line of a hundred thousand
    /// characters; a search's snippet is the match's line, too.
    /// </summary>
    private static void ReadTextNodes(ZipArchiveEntry entry, StringBuilder text, long maxXmlChars, CancellationToken token) {
        // Ignore rather than prohibit: an EPUB chapter is XHTML, and nearly
        // every one opens with <!DOCTYPE html>, which Prohibit rejects -
        // the whole book came out empty. Ignore skips the DTD without
        // reading it, and with no resolver an external entity is still
        // never fetched: these files come from wherever the user got them.
        var settings = new XmlReaderSettings {
            DtdProcessing = DtdProcessing.Ignore,
            XmlResolver = null,
            IgnoreComments = true,
            IgnoreProcessingInstructions = true,
            CheckCharacters = false,
            MaxCharactersInDocument = maxXmlChars,
        };

        try {
            using var stream = entry.Open();
            using var reader = XmlReader.Create(stream, settings);

            // Depth of the plumbing element being skipped, -1 when none.
            int skipping = -1;
            while (reader.Read()) {
                token.ThrowIfCancellationRequested();
                if (skipping >= 0) {
                    if (reader.NodeType == XmlNodeType.EndElement && reader.Depth == skipping) {
                        skipping = -1;
                    }

                    continue;
                }
                if (reader.NodeType == XmlNodeType.Element && !reader.IsEmptyElement && IsXhtmlPlumbing(reader)) {
                    skipping = reader.Depth;

                    continue;
                }
                if (reader.NodeType == XmlNodeType.EndElement
                    || (reader.NodeType == XmlNodeType.Element && reader.IsEmptyElement)) {
                    if (_lineEnds.Contains(reader.LocalName)) {
                        EndLine(text);
                    }

                    continue;
                }
                if (reader.NodeType is not (XmlNodeType.Text or XmlNodeType.CDATA)) {
                    continue;
                }
                text.Append(reader.Value);
                text.Append(' ');
                if (text.Length >= MaxChars) {
                    return;
                }
            }
        } catch (Exception ex) when (ex is XmlException or InvalidDataException or IOException) {
            // A damaged part is not a damaged document: keep whatever the
            // other parts gave us.
        }
    }

    /// <summary>
    /// An XHTML element whose text is not prose: the head (a title that
    /// repeats the first heading), a style sheet, a script. A chapter
    /// exported from a wiki carries kilobytes of CSS in its head, and read
    /// as text it is the first thing the pane shows.
    /// </summary>
    private static bool IsXhtmlPlumbing(XmlReader reader) {
        return reader.NamespaceURI == XhtmlNamespace
            && reader.LocalName is "head" or "style" or "script";
    }

    /// <summary>A line ends: the space after its last word goes, and an empty line is not made.</summary>
    private static void EndLine(StringBuilder text) {
        if (text.Length > 0 && text[text.Length - 1] == ' ') {
            text.Length--;
        }
        if (text.Length > 0 && text[text.Length - 1] != '\n') {
            text.Append('\n');
        }
    }
}
