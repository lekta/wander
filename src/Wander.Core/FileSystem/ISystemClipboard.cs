namespace Wander.Core.FileSystem;

/// <summary>
/// What the operating system's clipboard holds: a list of paths plus a flag
/// saying whether the owner meant "copy" or "cut" - the payload Wander both
/// reads and writes - and whether text or a picture is there, which a paste
/// turns into a new file. Their bytes are not read here: they are
/// read when pasted, and only then.
/// </summary>
/// <param name="Paths">The files and folders on the clipboard, in the order the owner put them.</param>
/// <param name="IsCut">True when the owner meant a move (Windows' <c>DROPEFFECT_MOVE</c>).</param>
/// <param name="HasUnsupportedFiles">
/// The clipboard holds files that never existed on disk — an Outlook
/// attachment, a file inside an open <c>.zip</c>, a photo pulled straight
/// off a phone. Windows offers those as a content stream rather than as
/// paths, and Wander cannot paste them. Worth telling the user about,
/// because from their side of the screen they did copy something.
/// </param>
/// <param name="HasText">Text is there.</param>
/// <param name="HasImage">A picture is there - a PNG an application put, or a device-independent bitmap.</param>
/// <param name="HasAnything">
/// Anything at all is there, of whatever format: a paste of what Wander
/// cannot take says what it was.
/// </param>
public readonly record struct ClipboardFiles(
    IReadOnlyList<string> Paths,
    bool IsCut,
    bool HasUnsupportedFiles = false,
    bool HasText = false,
    bool HasImage = false,
    bool HasAnything = false) {

    public static readonly ClipboardFiles Empty = new(Array.Empty<string>(), false);

    public bool HasContent => Paths.Count > 0;
}


/// <summary>
/// The OS clipboard, as far as file operations care about it. Implemented
/// outside Core (<c>Wander.Platform.Windows</c>) because the real thing is
/// a Win32 resource with Win32 failure modes; faked in tests.
///
/// <para>
/// Every call is cross-process and can fail: the clipboard is opened
/// exclusively by whoever touches it, and a clipboard manager, Office or an
/// RDP session holding it makes the call throw. Implementations swallow
/// that — a clipboard that cannot be reached is a lost copy, never a crash
/// — and report it through <see cref="LastError"/> so the caller can say so
/// in the status bar.
/// </para>
/// </summary>
public interface ISystemClipboard {
    /// <summary>Message from the last failed call, for the status bar. Null when the last call worked.</summary>
    string? LastError { get; }

    /// <summary>
    /// Puts <paramref name="paths"/> on the clipboard as a file list.
    /// Returns false if the clipboard could not be written.
    /// </summary>
    bool SetFiles(IReadOnlyList<string> paths, bool isCut);

    /// <summary>
    /// Puts a data object built elsewhere on the clipboard as it stands.
    /// The one caller is a copy from inside an archive, where the paths
    /// name nothing another program could open and the shell's own object
    /// carries the items instead (<c>IShellNamespace.CreateDataObject</c>).
    /// Typed as <c>object</c> for the same reason it is there: Core cannot
    /// name a COM interface.
    ///
    /// <para>
    /// What lands on the clipboard is rendered by this process, so it goes
    /// when Wander does - the same as Explorer's own copy out of a zip.
    /// </para>
    /// </summary>
    /// <returns>False if the clipboard could not be written.</returns>
    bool SetShellObject(object dataObject);

    /// <summary>
    /// Puts <paramref name="paths"/> on the clipboard under Wander's own
    /// format and nothing else: other programs find nothing to paste, and
    /// <see cref="GetFiles"/> - here or in another Wander - reads them back
    /// as its paths. For files on a phone or a camera, which no file list
    /// can name and whose shell object takes minutes to build (decision
    /// 2026-12-06).
    /// </summary>
    /// <returns>False if the clipboard could not be written.</returns>
    bool SetOwnPaths(IReadOnlyList<string> paths);

    /// <summary>
    /// A picture on show copied (Ctrl+C on an open image, decision
    /// 2026-12-10): in one opening of the clipboard, its pixels as
    /// <paramref name="png"/> and as <paramref name="dib"/> (<c>CF_DIB</c>)
    /// for programs that paste a picture, and the file - a file list when
    /// <paramref name="onDisk"/>, Wander's own format otherwise (an
    /// archive, a phone) - for those that paste a file.
    /// </summary>
    /// <returns>False if the clipboard could not be written.</returns>
    bool SetPicture(IReadOnlyList<string> paths, bool onDisk, byte[] png, byte[] dib);

    /// <summary>
    /// What the clipboard holds right now, or <c>null</c> when it could not
    /// be read at all. The distinction matters: an unreadable clipboard must
    /// leave Wander's own copy/cut state alone, while a readable one that
    /// holds no files (text, a bitmap) means the user really did replace the
    /// file list with something else.
    /// </summary>
    ClipboardFiles? GetFiles();

    /// <summary>The text on the clipboard now, or null when there is none or it could not be read.</summary>
    string? GetText();

    /// <summary>
    /// The picture on the clipboard now, as PNG: the one an application put
    /// there as PNG, as it is, or a device-independent bitmap encoded as
    /// one. Null when there is none or it could not be read. Off the UI
    /// thread: a screenshot takes a moment to encode.
    /// </summary>
    byte[]? GetImagePng();

    /// <summary>The names of the formats on the clipboard now - for the line that says what a paste could not take.</summary>
    IReadOnlyList<string> GetFormatNames();

    /// <summary>
    /// Empties the clipboard — used after a cut-paste, so a second
    /// <c>Ctrl+V</c> cannot try to move files that already moved, and so
    /// Explorer drops the "ghosted" look off the cut files.
    /// </summary>
    void Clear();
}
