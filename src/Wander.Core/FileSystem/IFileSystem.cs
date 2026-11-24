namespace Wander.Core.FileSystem;

public interface IFileSystem {
    bool DirectoryExists(string path);
    bool FileExists(string path);

    /// <summary>
    /// List directory contents. <paramref name="sort"/> picks the column /
    /// direction / folder-grouping; passing <c>null</c> uses
    /// <see cref="SortOptions.Default"/> (name A→Z, folders first) — the
    /// sane default for callers that don't expose sort to the user
    /// (tree view, tests, ad-hoc enumerations).
    ///
    /// <para>
    /// <paramref name="ct"/> is looked at between entries: a folder of tens
    /// of thousands of files, or one on a slow share, stops being read with
    /// <see cref="OperationCanceledException"/> once nobody waits for it.
    /// </para>
    /// </summary>
    IReadOnlyList<FileSystemEntry> Enumerate(string path, SortOptions? sort = null, CancellationToken ct = default);
    IReadOnlyList<FileSystemEntry> GetRoots();

    /// <summary>Returns metadata for a single path or null if it doesn't exist.</summary>
    FileSystemEntry? GetEntry(string path);

    /// <summary>
    /// Names of the files in <paramref name="directory"/> matching a
    /// wildcard <paramref name="pattern"/> (<c>IMG_*.CR2.xmp</c>); empty when
    /// the folder cannot be read. darktable's numbered duplicates of one
    /// photo, without listing the whole folder for each photo dropped.
    /// </summary>
    IReadOnlyList<string> FileNamesLike(string directory, string pattern);

    /// <summary>
    /// When the file or folder was created, or null when the path does not
    /// exist or the volume will not say. The second half of a folder's key
    /// in <c>folders.json</c>: a folder renamed outside Wander keeps it.
    /// </summary>
    DateTime? GetCreationTimeUtc(string path);

    /// <summary>
    /// Cheap probe: does <paramref name="path"/> contain at least one subdirectory?
    /// Used by the tree view to decide whether to draw an expand chevron without
    /// loading the full content of the directory.
    /// </summary>
    bool HasSubdirectories(string path);

    string? GetParent(string path);

    void CreateDirectory(string path);

    /// <summary>
    /// A folder that is new: <see cref="IOException"/> when a file or a
    /// folder already has the path, where <see cref="CreateDirectory"/> says
    /// nothing (audit 2026-11-18, F10) - what a create the user can undo is
    /// made with, or the undo would take somebody else's folder away.
    /// </summary>
    /// <exception cref="IOException">The path is taken.</exception>
    void CreateNewDirectory(string path);

    void DeleteFile(string path);
    void DeleteDirectory(string path, bool recursive);

    /// <summary>
    /// A folder and everything in it, for good, read-only files and folders
    /// inside included: what a delete for good the user said "yes" to
    /// means (decision of 2026-11-24). A mark is cleared only on the way of
    /// the delete, and never past a link out of the tree (junction, symlink).
    /// </summary>
    void DeleteTreeForGood(string path);

    /// <summary>Clear the read-only attribute on a file or folder, so it can be deleted/modified.</summary>
    void ClearReadOnly(string path);

    /// <summary>
    /// The mark of the internet of <paramref name="from"/> - its
    /// <c>Zone.Identifier</c> stream, as it is - onto <paramref name="to"/>,
    /// as Explorer carries it from a downloaded archive to what comes out
    /// of it (audit 2026-11-18, V6). No mark - nothing to do.
    /// </summary>
    /// <returns>False when there was a mark and it did not go on: a volume that keeps no streams (FAT, exFAT), a refusal.</returns>
    bool CopyZoneMark(string from, string to);

    /// <summary>
    /// Copy one file. <paramref name="bytesCopied"/> is told the delta after
    /// each chunk, so a single large file has a bar that moves; passing null
    /// asks for the plain copy. <paramref name="ct"/> stops it part-way and
    /// leaves no half-written tail behind. <paramref name="options"/> asks
    /// for the copy to be read back (<see cref="CopyOptions.Verify"/>): one
    /// that does not match throws <see cref="CopyMismatchException"/> and is
    /// not kept.
    /// </summary>
    /// <returns>What the copy went through: the engine, and whether it was read back.</returns>
    CopyReport CopyFile(string source, string destination, bool overwrite,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null);

    /// <summary>
    /// Copy a folder recursively, file by file - see <see cref="CopyFile"/> for
    /// the extra arguments. Verified when every file in it was.
    /// </summary>
    CopyReport CopyDirectory(string source, string destination, bool overwrite,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null);

    /// <summary>
    /// A new file at <paramref name="destination"/> from a stream somebody
    /// else opened - a file on a phone or a camera (PLAN Y4c) - made the way
    /// <see cref="CopyFile"/> makes its copy: under a temporary name, whole
    /// before it takes the real one, read back when
    /// <paramref name="options"/> ask (<see cref="CopyMismatchException"/>,
    /// nothing kept), and dated <paramref name="modifiedUtc"/> as its last
    /// change. Never over another: a name taken throws
    /// <see cref="IOException"/>. The stream is read to its end and not
    /// closed - it is the caller's.
    /// </summary>
    /// <param name="length">How many bytes the stream holds - claimed on the disk before any is written.</param>
    /// <param name="modifiedUtc">The source's time of last change; null leaves the copy's own.</param>
    CopyReport WriteFromStream(Stream source, long length, string destination, DateTime? modifiedUtc,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null);

    /// <summary>
    /// Move a file or folder. Within one volume this is a rename and the
    /// extra arguments never come into play; across volumes it is a copy
    /// followed by a delete, and they behave as in <see cref="CopyFile"/> -
    /// a copy that does not read back leaves the source where it was.
    /// </summary>
    CopyReport MoveEntry(string source, string destination,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null);

    void Rename(string path, string newName);

    /// <summary>
    /// Raw bytes of a small file. Bytes rather than text on purpose: the
    /// companion-sidecar path has to round-trip the original encoding and
    /// BOM, so decoding is the caller's decision, not the layer's.
    /// </summary>
    byte[] ReadAllBytes(string path);

    /// <summary>
    /// The same bytes, read to be changed and written back - a rating put
    /// into a sidecar. Not shared with a writer, unlike
    /// <see cref="ReadAllBytes"/> (which reads what Wander only looks at): a
    /// <c>.pp3</c> RawTherapee is in the middle of saving fails "in use"
    /// here, rather than being read half-written and written back so, with
    /// the edit settings cut off (2026-09-21).
    /// </summary>
    byte[] ReadAllBytesForUpdate(string path);

    /// <summary>
    /// The file's bytes as a stream, for the one reader that must not load
    /// the whole thing: "are these two the same?" over files of any size
    /// (<see cref="FileContentComparer"/>). Shared read access - the file
    /// may be open in an editor at the time.
    /// </summary>
    Stream OpenRead(string path);

    /// <summary>
    /// Replace a file's content without ever leaving it half-written: the
    /// new content goes to a temporary file next to the target, which is
    /// then swapped in. Used for edits to third-party formats, where a
    /// truncated file means somebody's lost work.
    /// </summary>
    void ReplaceAtomic(string path, byte[] content);

    /// <summary>
    /// A new file of <paramref name="content"/> - text or a picture pasted
    /// from the clipboard. Never over another: a name taken by the
    /// time the write comes throws <see cref="IOException"/>.
    /// </summary>
    void WriteNew(string path, byte[] content);
}
