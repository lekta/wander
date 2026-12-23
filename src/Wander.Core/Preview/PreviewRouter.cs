using Wander.Core.Icons;

namespace Wander.Core.Preview;

/// <summary>
/// Which loader a file goes to. Not the same question as which control
/// draws the result: Markdown, FB2 and PDF all end up in the web view but
/// arrive there three different ways, and a Unity asset is read as code or
/// refused depending on what its first bytes turn out to be.
/// </summary>
public enum PreviewRoute {
    /// <summary>Nothing here can be shown.</summary>
    Unsupported,

    /// <summary>A <c>.lnk</c> — the preview is of whatever it points at.</summary>
    Shortcut,

    /// <summary>An archive file: the listing of what is inside it.</summary>
    Archive,

    /// <summary>Multi-frame image: composited frame by frame rather than decoded once.</summary>
    Animation,
    Video,
    Audio,
    Model,
    Image,

    /// <summary>Handed to the web view by path — PDF, HTML, MHTML.</summary>
    Web,

    /// <summary>FictionBook: parsed here into HTML, then shown in the web view.</summary>
    Book,

    /// <summary>Rich text — read natively by the view into a flow document.</summary>
    Document,

    /// <summary>Rendered to HTML, then shown in the web view.</summary>
    Markdown,

    /// <summary>Text with syntax highlighting.</summary>
    Code,

    /// <summary>
    /// Text in one project and an opaque blob in the next; the bytes decide
    /// (see <see cref="TextProbe"/>), and the file is then read as code.
    /// </summary>
    MaybeText,

    /// <summary>Plain text, no highlighting.</summary>
    Text,

    /// <summary>A program or a library: a card of what its header, version and signature say.</summary>
    Executable,

    /// <summary>
    /// A vector picture - SVG: drawn by the web view, or read as its markup
    /// when the pane's switch says so.
    /// </summary>
    Svg,

    /// <summary>
    /// A document Wander does not lay out - Word, PowerPoint, the
    /// OpenDocument text and slides, EPUB: its text, as the content search
    /// reads it.
    /// </summary>
    DocumentText,

    /// <summary>
    /// A table - CSV, TSV, XLSX, ODS: a grid of its sheets (see
    /// <see cref="SheetReader"/>); the text ones offer their plain text too.
    /// </summary>
    Table,

    /// <summary>A font file: its face at several sizes, and its names.</summary>
    Font,

    /// <summary>
    /// An SFZ instrument: the keys it plays, with sound, or its text when
    /// the pane's switch says so.
    /// </summary>
    Sfz,
}


/// <summary>
/// The extension → route table of the preview pane. Pure lookup, no
/// decoding and no file access: routing is the part worth a test, and it
/// answers before a byte of the file has been read.
///
/// <para>
/// Order is the whole content of this table, not an implementation
/// detail — most of these lists overlap. A <c>.gif</c> is a picture and
/// an animation, a <c>.svg</c> is a picture and a source file (drawn, with
/// the markup a switch away), a <c>.mtl</c> sits next to models
/// and is text. The first matching rule wins, and moving one rule past
/// another changes what the pane shows.
/// </para>
/// </summary>
public static class PreviewRouter {
    /// <summary>
    /// Animated containers go through a frame compositor rather than a
    /// one-shot decode. A <c>.webp</c> is not here: it is a still far more
    /// often, and a still in the compositor has no loupe, no neighbours
    /// decoded ahead and no compare - it goes as a picture, and the pane
    /// plays the animated ones it finds by their header
    /// (<see cref="ContentSniffer.IsAnimatedWebp"/>).
    /// </summary>
    private static readonly HashSet<string> _animation = new(StringComparer.OrdinalIgnoreCase) {
        ".gif",
    };

    /// <summary>
    /// Video files: what the pane's player (WPF, the Windows Media Player
    /// engine) plays, plus WEBM and OGV. Those two it does not play even
    /// with the Web Media Extensions installed - that engine does not see
    /// the Store codecs (stand, 2026-09-29) - but the shell gives them a
    /// frame and the actions for video (ffmpeg) take them; the pane says
    /// the file cannot be played. <c>.ts</c> is not here: it is TypeScript
    /// far more often, and the code list has it.
    /// </summary>
    private static readonly HashSet<string> _video = new(StringComparer.OrdinalIgnoreCase) {
        ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".ogv",
        ".mpg", ".mpeg", ".asf", ".3gp", ".3g2",
    };

    /// <summary>
    /// Plain text. CSV and TSV are here for the actions on text files; the
    /// pane shows them as tables, their text a switch away.
    /// </summary>
    private static readonly HashSet<string> _text = new(StringComparer.OrdinalIgnoreCase) {
        ".txt", ".log", ".csv", ".tsv",
        ".ini", ".cfg", ".conf", ".toml", ".env", ".gitignore", ".gitattributes",
        ".editorconfig", ".gitmodules", ".dockerignore", ".npmrc",
        // What lies beside videos and music: subtitles, playlists, a CD's
        // cue sheet, a release's description.
        ".srt", ".vtt", ".ass", ".ssa", ".m3u", ".m3u8", ".pls", ".cue", ".nfo",
        // Contacts, calendars, a registry export (UTF-16, by its mark).
        ".vcf", ".ics", ".reg",
        // A .mtl is not a model, it is the short text file that names a
        // model's materials and their texture maps — and reading it is
        // usually the reason anyone opens one.
        ".mtl",
        // An SFZ header: a part of an instrument, its sample paths counted
        // from a root it does not name - read, not played.
        ".sfzh",
    };

    private static readonly HashSet<string> _code = new(StringComparer.OrdinalIgnoreCase) {
        ".cs", ".csproj", ".props", ".targets", ".sln", ".slnx",
        ".js", ".ts", ".jsx", ".tsx", ".mjs", ".cjs",
        ".py", ".rb", ".go", ".rs", ".java", ".kt", ".swift", ".php",
        ".c", ".cpp", ".cc", ".cxx", ".h", ".hpp", ".m", ".mm",
        ".css", ".scss", ".less",
        ".sh", ".bash", ".zsh", ".ps1", ".bat", ".cmd",
        ".sql",
        ".xml", ".xaml", ".svg",
        ".json", ".yaml", ".yml",
        // Patches: the code view paints their rows as before / after
        // (UnifiedDiff, App's Highlighting/DiffBackground).
        ".diff", ".patch",
        // Unity shaders and their includes.
        ".shader", ".cginc", ".hlsl", ".compute",
        // Other shaders, and what engines keep as text: Unity's UI and
        // assembly definitions, Godot's scripts, scenes and resources.
        ".glsl", ".vert", ".frag", ".wgsl", ".uxml", ".uss", ".asmdef", ".gd", ".tscn", ".tres",
        ".lua", ".dart", ".scala", ".pl", ".vb", ".fs", ".r",
        ".gradle", ".cmake", ".proto", ".graphql", ".vue", ".svelte", ".tf", ".jsonc", ".ipynb",
    };

    /// <summary>
    /// Unity's serialised assets — YAML only when the project forces text
    /// serialization, and a binary blob otherwise.
    /// </summary>
    private static readonly HashSet<string> _maybeText = new(StringComparer.OrdinalIgnoreCase) {
        ".asset", ".prefab", ".unity", ".mat",
    };

    /// <summary>
    /// Handed straight to the web view by path. PDF and HTML have always
    /// been here; MHTML joins them because Chromium reads the format
    /// natively, which is the whole reason a saved web page can be
    /// previewed at all.
    /// </summary>
    private static readonly HashSet<string> _web = new(StringComparer.OrdinalIgnoreCase) {
        ".pdf", ".html", ".htm", ".mht", ".mhtml",
    };

    /// <summary>Font files WPF reads: TrueType, OpenType, a collection of either.</summary>
    private static readonly HashSet<string> _font = new(StringComparer.OrdinalIgnoreCase) {
        ".ttf", ".otf", ".ttc",
    };

    /// <summary>SFZ instruments: their keys in the pane, their text a switch away.</summary>
    private static readonly HashSet<string> _sfz = new(StringComparer.OrdinalIgnoreCase) {
        ".sfz",
    };

    /// <summary>Windows programs and libraries, and the installer packages signed the same way.</summary>
    private static readonly HashSet<string> _executable = new(StringComparer.OrdinalIgnoreCase) {
        ".exe", ".dll", ".sys", ".msi", ".ocx", ".scr", ".cpl", ".drv",
    };

    /// <summary>
    /// Documents shown as their text: what the content search's extractors
    /// read - the zip-and-XML ones in Core, <c>.doc</c> through the system's
    /// filter. <c>.rtf</c> is not here: the rich-text view lays it out; nor
    /// are the workbooks, shown as tables.
    /// </summary>
    private static readonly HashSet<string> _documentText = new(StringComparer.OrdinalIgnoreCase) {
        ".doc", ".dot", ".docx", ".pptx", ".odt", ".odp", ".epub",
    };


    /// <summary>What plays as video - the same list the router sends to the video branch.</summary>
    public static IReadOnlySet<string> Video => _video;

    /// <summary>
    /// Everything the pane would show as text: plain text, code, Markdown,
    /// and the Unity assets that turn out to be YAML. One set for the
    /// actions catalog's "text and code", so an action for text files is
    /// offered on exactly the files the pane reads as text.
    /// </summary>
    public static IReadOnlySet<string> TextLike { get; } = new HashSet<string>(
        _text.Concat(_code).Concat(_maybeText).Concat(_sfz).Concat(new[] { ".md", ".markdown" }),
        StringComparer.OrdinalIgnoreCase);


    /// <summary>The route for a path, decided by its extension alone.</summary>
    /// <param name="isArchive">
    /// The path is an archive the shell can list as a folder. A fact the
    /// table cannot work out for itself - which extensions open that way is
    /// a property of the machine, and only <c>IShellNamespace</c> knows it -
    /// so it arrives as an answer rather than as another extension list.
    /// It wins over the extension: nothing routed by extension has anything
    /// to show for a <c>.zip</c> anyway.
    /// </param>
    public static PreviewRoute Route(string path, bool isArchive = false) {
        return isArchive ? PreviewRoute.Archive : ForExtension(Path.GetExtension(path));
    }


    /// <summary>
    /// The route for an extension (with its leading dot, or empty for a
    /// file that has none).
    /// </summary>
    public static PreviewRoute ForExtension(string extension) {
        string ext = extension ?? "";

        if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) {
            return PreviewRoute.Shortcut;
        }
        if (_animation.Contains(ext)) {
            return PreviewRoute.Animation;
        }
        if (_video.Contains(ext)) {
            return PreviewRoute.Video;
        }
        if (AudioTags.Extensions.Contains(ext)) {
            return PreviewRoute.Audio;
        }
        if (MeshFile.Extensions.Contains(ext)) {
            return PreviewRoute.Model;
        }
        if (ImageFormats.All.Contains(ext)) {
            return PreviewRoute.Image;
        }
        // Before the code list, which has it too: the markup is what the
        // actions for text files work on, the picture is what the pane shows.
        if (ext.Equals(".svg", StringComparison.OrdinalIgnoreCase)) {
            return PreviewRoute.Svg;
        }
        if (_web.Contains(ext)) {
            return PreviewRoute.Web;
        }
        if (ext.Equals(".fb2", StringComparison.OrdinalIgnoreCase)) {
            return PreviewRoute.Book;
        }
        if (ext.Equals(".rtf", StringComparison.OrdinalIgnoreCase)) {
            return PreviewRoute.Document;
        }
        // Before the text list, which has CSV and TSV too.
        if (SheetReader.Extensions.Contains(ext)) {
            return PreviewRoute.Table;
        }
        if (_documentText.Contains(ext)) {
            return PreviewRoute.DocumentText;
        }
        if (_executable.Contains(ext)) {
            return PreviewRoute.Executable;
        }
        if (_font.Contains(ext)) {
            return PreviewRoute.Font;
        }
        if (_sfz.Contains(ext)) {
            return PreviewRoute.Sfz;
        }
        if (ext.Equals(".md", StringComparison.OrdinalIgnoreCase) ||
            ext.Equals(".markdown", StringComparison.OrdinalIgnoreCase)) {
            return PreviewRoute.Markdown;
        }
        if (_code.Contains(ext)) {
            return PreviewRoute.Code;
        }
        if (_maybeText.Contains(ext)) {
            return PreviewRoute.MaybeText;
        }

        // A file with no extension is read as text: that is what a README,
        // a LICENSE or a dotfile-less config turns out to be often enough
        // that refusing them would be the wrong default.
        if (_text.Contains(ext) || ext.Length == 0) {
            return PreviewRoute.Text;
        }

        return PreviewRoute.Unsupported;
    }
}
