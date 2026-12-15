namespace Wander.Core.FileSystem;

/// <summary>
/// The cut/copy/paste pair's shared state — a list of paths and a "copy or
/// move" flag. Holding paths rather than file contents matches Explorer:
/// the actual move/copy happens at Paste time, against whatever the source
/// files look like then.
///
/// <para>
/// The state is <b>mirrored</b> onto the OS clipboard rather than kept to
/// ourselves: <c>Ctrl+C</c> here has to be pasteable in Explorer and the
/// other way round, which is the project's third pillar. The model stays in
/// memory anyway, because the clipboard is a cross-process resource that
/// opens exclusively and throws when someone else holds it — reading it on
/// every <c>PasteCommand.CanExecute</c> (which WPF re-evaluates dozens of
/// times a second) is not an option. So: writes go out immediately, reads
/// come back on <see cref="SyncFromSystem"/>, which the window calls when it
/// is activated.
/// </para>
///
/// <para>
/// Lives in Core (no WPF deps) so it can be unit-tested without the UI
/// layer; the real clipboard arrives as <see cref="ISystemClipboard"/>.
/// Constructed without one, it behaves exactly as it did before the
/// mirroring existed — which is what the tests use.
/// </para>
/// </summary>
public sealed class ClipboardController {
    private readonly ISystemClipboard? _system;

    private List<string> _paths = new();

    // The last thing handed to the OS was a shell data object rather than a
    // file list; see SyncFromSystem for what that changes.
    private bool _sharedShellObject;


    public ClipboardController(ISystemClipboard? system = null) {
        _system = system;
    }


    /// <summary>Fires after every state-changing call so PasteCommand can re-evaluate.</summary>
    public event EventHandler? Changed;


    /// <summary>Snapshot of the paths captured by the most recent Copy / Cut.</summary>
    public IReadOnlyList<string> Paths => _paths;

    /// <summary>True when the most recent action was a Cut (paste should move, not copy).</summary>
    public bool IsCut { get; private set; }

    /// <summary>Convenience flag for command <c>CanExecute</c> bindings.</summary>
    public bool HasContent => _paths.Count > 0;

    /// <summary>The system clipboard held text when last read (<see cref="SyncFromSystem"/>) - a paste makes a file of it.</summary>
    public bool HasText { get; private set; }

    /// <summary>The system clipboard held a picture when last read - a paste makes a PNG of it.</summary>
    public bool HasImage { get; private set; }

    /// <summary>The system clipboard held anything at all when last read.</summary>
    public bool HasAnything { get; private set; }

    /// <summary>
    /// Ctrl+V has something to take or to report on: files, text, a picture
    /// - or anything else, which a paste names as what it could not take.
    /// Which of them it takes is <see cref="ClipboardPaste.Choose"/>.
    /// </summary>
    public bool CanPaste => HasContent || HasText || HasImage || HasAnything;

    /// <summary>What a paste takes of what the clipboard held when last read.</summary>
    public PasteChoice Choice => ClipboardPaste.Choose(new ClipboardFiles(
        _paths, IsCut, LastSystemIssue == SystemIssue.VirtualFiles, HasText, HasImage, HasAnything));

    /// <summary>
    /// Set when the last mirrored call could not reach the OS clipboard, or
    /// when what it holds is a kind of file Wander cannot paste. Null when
    /// there is nothing to say. The caller shows it and moves on — neither
    /// case is a failure of the copy itself.
    /// </summary>
    public string? LastSystemIssue { get; private set; }


    /// <summary>
    /// Capture paths for a future copy-paste. Replaces any previous content,
    /// including the Cut/Copy mode. Empty input is treated as <see cref="Clear"/>.
    /// </summary>
    /// <param name="systemObject">
    /// What to hand the OS clipboard instead of a file list, or null for
    /// the ordinary one. Non-null for a copy from inside an archive, where
    /// the paths name nothing another program could open and only the
    /// shell's own data object carries the items
    /// (<c>IShellNamespace.CreateDataObject</c>). Wander's own paste still
    /// works off <see cref="Paths"/>, which is captured either way. Built
    /// by the caller rather than here: the shell lives a layer above this
    /// one, and pointing the dependency the other way would put the file
    /// operations and the shell namespace in a circle.
    /// </param>
    public void Copy(IEnumerable<string> paths, object? systemObject = null) {
        Capture(paths, isCut: false, systemObject);
    }

    /// <summary>
    /// A copy only Wander can paste: the paths go out under its own format
    /// (<see cref="ISystemClipboard.SetOwnPaths"/>), and other programs
    /// find nothing. For files on a phone or a camera.
    /// </summary>
    public void CopyWithinWander(IEnumerable<string> paths) {
        Capture(paths, isCut: false, ownOnly: true);
    }

    /// <summary>
    /// The picture on show copied (<see cref="ISystemClipboard.SetPicture"/>):
    /// other programs paste its pixels or its file, Wander pastes the file -
    /// <paramref name="path"/> is captured as for <see cref="Copy"/>.
    /// </summary>
    /// <param name="onDisk">The path is a file another program can open; not inside an archive or on a phone.</param>
    public void CopyPicture(string path, bool onDisk, byte[] png, byte[] dib) {
        _paths = new List<string> { path };
        IsCut = false;
        LastSystemIssue = null;
        _sharedShellObject = false;
        HasText = false;
        HasImage = true;
        HasAnything = true;

        if (_system is not null && !_system.SetPicture(_paths, onDisk, png, dib)) {
            LastSystemIssue = SystemIssue.WriteFailed;
        }

        RaiseChanged();
    }

    /// <summary>
    /// Capture paths for a future move-paste. Same shape as <see cref="Copy"/>
    /// but flips <see cref="IsCut"/>. After a successful paste the caller is
    /// expected to call <see cref="Clear"/> so a re-paste doesn't re-cut the
    /// already-moved files.
    /// </summary>
    public void Cut(IEnumerable<string> paths) {
        Capture(paths, isCut: true);
    }

    /// <summary>
    /// Drop the captured paths and reset Cut mode — here and on the OS
    /// clipboard, which is what makes Explorer stop drawing the cut files
    /// greyed out after we complete the move.
    /// </summary>
    public void Clear() {
        _system?.Clear();
        _sharedShellObject = false;
        ClearLocal();
    }


    /// <summary>
    /// Re-read the OS clipboard and adopt whatever it holds. Called when the
    /// window is activated: to paste, the user has to come back to Wander
    /// anyway, so that is the moment the answer has to be right.
    ///
    /// <para>
    /// A clipboard that cannot be read leaves our state alone — a clipboard
    /// manager holding it for a moment must not silently drop the user's
    /// copy. A clipboard that reads back as "no files" does replace it: the
    /// user copied something else, and Paste should say so rather than paste
    /// what they copied ten minutes ago.
    /// </para>
    /// </summary>
    /// <returns>True when the state changed and the caller should refresh.</returns>
    public bool SyncFromSystem() {
        if (_system is null) {
            return false;
        }

        var files = _system.GetFiles();
        if (files is null) {
            // Unreadable this time round; keep what we have and stay quiet.
            // The next activation usually gets through.
            return false;
        }

        // Our own copy out of an archive reads back as "files that are not
        // on disk", which is exactly what it is: the shell object carries
        // item ids and no paths at all. Adopting that reading would throw
        // away the paths our own paste extracts from, so while the thing
        // out there is the one we put there, it is left alone.
        if (_sharedShellObject && !files.Value.HasContent && files.Value.HasUnsupportedFiles) {
            return false;
        }
        _sharedShellObject = false;

        LastSystemIssue = files.Value.HasUnsupportedFiles ? SystemIssue.VirtualFiles : null;

        // Text and a picture are not held here, only noted: what they are is
        // read when they are pasted. Files are something too.
        var read = files.Value;
        bool anything = read.HasAnything || read.HasContent || read.HasUnsupportedFiles || read.HasText || read.HasImage;
        bool othersChanged = read.HasText != HasText || read.HasImage != HasImage || anything != HasAnything;
        HasText = read.HasText;
        HasImage = read.HasImage;
        HasAnything = anything;

        if (Same(files.Value.Paths, _paths) && files.Value.IsCut == IsCut) {
            if (othersChanged) {
                RaiseChanged();
            }

            return othersChanged;
        }

        _paths = files.Value.Paths.ToList();
        IsCut = files.Value.IsCut;
        RaiseChanged();

        return true;
    }


    /// <summary>The clipboard's text now, or null: there is none, or it cannot be read.</summary>
    public string? ReadText() {
        return _system?.GetText();
    }

    /// <summary>The clipboard's picture now, as PNG, or null. Off the UI thread - see <see cref="ISystemClipboard.GetImagePng"/>.</summary>
    public byte[]? ReadImagePng() {
        return _system?.GetImagePng();
    }

    /// <summary>The names of the formats on the clipboard now: what a paste that took nothing names.</summary>
    public IReadOnlyList<string> FormatNames() {
        return _system?.GetFormatNames() ?? Array.Empty<string>();
    }


    /// <summary>
    /// A folder Wander moved or renamed: paths held from inside it follow it,
    /// so a paste of files cut there finds them (decision B22). Mirrored to
    /// the system anew only while the system clipboard still holds our list
    /// - checked before writing; whatever another program has put there
    /// since is not touched (pillar 3), and our list is left to the next
    /// <see cref="SyncFromSystem"/>. A clipboard that cannot be read this
    /// time is not written either: our own paste follows, the rest waits. A
    /// shell object out of an archive names nothing on disk and is left
    /// alone.
    /// </summary>
    /// <returns>True when a path changed.</returns>
    public bool Rewrite(string from, string to) {
        if (_sharedShellObject || !_paths.Any(p => PathRewrite.Under(p, from, to) is not null)) {
            return false;
        }

        var held = _system?.GetFiles();
        if (held is { } files && !(Same(files.Paths, _paths) && files.IsCut == IsCut)) {
            return false;
        }

        _paths = _paths.Select(p => PathRewrite.Under(p, from, to) ?? p).ToList();
        if (held is not null && !_system!.SetFiles(_paths, IsCut)) {
            LastSystemIssue = SystemIssue.WriteFailed;
        }
        RaiseChanged();

        return true;
    }


    private void Capture(IEnumerable<string> paths, bool isCut, object? systemObject = null, bool ownOnly = false) {
        _paths = paths?.ToList() ?? new List<string>();
        IsCut = isCut;
        LastSystemIssue = null;
        _sharedShellObject = false;
        // The files replace whatever was there.
        HasText = false;
        HasImage = false;
        HasAnything = _paths.Count > 0;

        if (_system is not null && _paths.Count > 0) {
            bool shared = ownOnly ? _system.SetOwnPaths(_paths)
                : systemObject is null ? _system.SetFiles(_paths, isCut)
                : _system.SetShellObject(systemObject);
            if (shared) {
                _sharedShellObject = systemObject is not null;
            } else {
                // The copy still works inside Wander - the model is right
                // here. Only the hand-off to other applications was lost.
                LastSystemIssue = SystemIssue.WriteFailed;
            }
        }

        RaiseChanged();
    }

    private void ClearLocal() {
        if (_paths.Count == 0 && !IsCut && !HasText && !HasImage && !HasAnything) {
            return;
        }
        _paths = new List<string>();
        IsCut = false;
        HasText = false;
        HasImage = false;
        HasAnything = false;
        RaiseChanged();
    }

    private static bool Same(IReadOnlyList<string> a, IReadOnlyList<string> b) {
        if (a.Count != b.Count) {
            return false;
        }
        for (int i = 0; i < a.Count; i++) {
            if (!string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase)) {
                return false;
            }
        }

        return true;
    }

    private void RaiseChanged() {
        Changed?.Invoke(this, EventArgs.Empty);
    }


    /// <summary>
    /// Marker values for <see cref="LastSystemIssue"/>. Strings, not an
    /// enum, because Core has no access to the resource file — the App layer
    /// maps them onto localized text.
    /// </summary>
    public static class SystemIssue {
        /// <summary>The clipboard holds files that are not on disk (see <see cref="ClipboardFiles.HasUnsupportedFiles"/>).</summary>
        public const string VirtualFiles = "virtual-files";

        /// <summary>The clipboard could not be written; the copy stayed inside Wander.</summary>
        public const string WriteFailed = "write-failed";
    }
}
