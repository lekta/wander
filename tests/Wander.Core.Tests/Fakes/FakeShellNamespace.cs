using Wander.Core.FileSystem;
using Wander.Core.Shell;

namespace Wander.Core.Tests.Fakes;

/// <summary>
/// An in-memory archive: a dictionary of "path inside" to contents, and a
/// <see cref="FakeFileSystem"/> that <see cref="CopyOut"/> writes into.
/// Enough to test extraction end to end - conflicts, undo, cancellation -
/// without a real zip or a real shell.
/// </summary>
internal sealed class FakeShellNamespace : IShellNamespace {
    private readonly FakeFileSystem _fs;
    private readonly HashSet<string> _extensions;

    private readonly Dictionary<string, string> _files = new(StringComparer.OrdinalIgnoreCase);
    private readonly Dictionary<string, long> _sizes = new(StringComparer.OrdinalIgnoreCase);
    private readonly HashSet<string> _folders = new(StringComparer.OrdinalIgnoreCase);


    public FakeShellNamespace(FakeFileSystem fs, params string[] extensions) {
        _fs = fs;
        _extensions = new HashSet<string>(
            extensions.Length > 0 ? extensions : new[] { ".zip" },
            StringComparer.OrdinalIgnoreCase);
    }


    /// <summary>Paths handed to the last <see cref="CopyOut"/>, in order.</summary>
    public List<CopyOutItem> CopiedOut { get; } = new();

    /// <summary>Set to make <see cref="CopyOut"/> throw - a broken or locked archive.</summary>
    public Exception? CopyOutFailure { get; set; }

    /// <summary>Entries <see cref="CopyOut"/> reports as done and never writes; the run then fails - a file cut between rar volumes.</summary>
    public HashSet<string> Lost { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How many listings were asked for: each one of a real zip may be its whole catalogue.</summary>
    public int EnumerateCalls { get; private set; }

    /// <summary>Runs after each path <see cref="CopyOut"/> reports - where a test looks at the progress.</summary>
    public Action<string>? AfterReport { get; set; }


    /// <summary>Adds a file inside an archive: full path, then its contents.</summary>
    /// <param name="size">
    /// What the listing reports, when that is not the length of
    /// <paramref name="content"/> - the way to have an entry of many
    /// megabytes in a test without allocating them.
    /// </param>
    public FakeShellNamespace AddFile(string fullPath, string content = "x", long? size = null) {
        _files[fullPath] = content;
        if (size is { } declared) {
            _sizes[fullPath] = declared;
        }
        AddParents(fullPath);

        return this;
    }

    /// <summary>Adds an empty folder inside an archive.</summary>
    public FakeShellNamespace AddFolder(string fullPath) {
        _folders.Add(fullPath);
        AddParents(fullPath);

        return this;
    }


    public bool IsShellPath(string path) {
        return ParseArchive(path) is not null;
    }

    public ArchivePath? ParseArchive(string path) {
        return ArchivePath.Parse(path, _extensions);
    }

    public bool CanNavigate(string path) {
        return _folders.Contains(path);
    }

    public long? SizeOf(string path) {
        return _sizes.TryGetValue(path, out long declared) ? declared
            : _files.TryGetValue(path, out string? content) ? content.Length
            : null;
    }

    public byte[]? ReadEntry(string path) {
        return _files.TryGetValue(path, out string? content) ? System.Text.Encoding.UTF8.GetBytes(content) : null;
    }

    public string? GetDisplayName(string shellPath) {
        return null;
    }

    public IReadOnlyList<FileSystemEntry> Enumerate(
        string shellPath, CancellationToken ct = default, IProgress<IReadOnlyList<FileSystemEntry>>? portions = null) {
        EnumerateCalls++;
        var children = new List<FileSystemEntry>();
        foreach (string folder in _folders) {
            if (IsChildOf(folder, shellPath)) {
                children.Add(Entry(folder, EntryKind.Directory, size: null));
            }
        }
        foreach (var (file, content) in _files) {
            if (IsChildOf(file, shellPath)) {
                children.Add(Entry(file, EntryKind.File, _sizes.TryGetValue(file, out long declared) ? declared : content.Length));
            }
        }

        return children;
    }

    /// <summary>
    /// Stands in for the shell's data object: a marker holding the paths,
    /// enough for a test to see that one went out instead of a file list.
    /// </summary>
    public object? CreateDataObject(IReadOnlyList<string> paths, IReadOnlyList<string>? fileList = null) {
        return paths.Count == 0 ? null : string.Join(";", paths);
    }

    public Task CopyOut(
        IReadOnlyList<CopyOutItem> items, string targetFolder,
        IProgress<string>? progress, CancellationToken ct,
        IProgress<CopyOutWork>? work = null) {

        if (CopyOutFailure is not null) {
            throw CopyOutFailure;
        }

        for (int i = 0; i < items.Count; i++) {
            ct.ThrowIfCancellationRequested();
            var item = items[i];
            CopiedOut.Add(item);
            string name = item.NewName ?? Path.GetFileName(item.Path);
            if (!Lost.Contains(item.Path)) {
                Write(item.Path, Path.Combine(targetFolder, name), progress);
            }
            Report(progress, item.Path);
            // One "work unit" per item, which is as much as the real engine
            // promises: only the ratio of the two numbers means anything.
            work?.Report(new CopyOutWork(i + 1, items.Count));
        }

        if (items.Any(item => Lost.Contains(item.Path))) {
            throw new IOException("unreadable entry");
        }

        return Task.CompletedTask;
    }


    /// <summary>Like the real engine, every file and folder inside a folder is reported as it lands too.</summary>
    private void Write(string source, string destination, IProgress<string>? progress) {
        if (_files.TryGetValue(source, out string? content)) {
            _fs.Files[destination] = System.Text.Encoding.UTF8.GetBytes(content);

            return;
        }

        _fs.Directories.Add(destination);
        foreach (var child in Enumerate(source)) {
            Write(child.FullPath, Path.Combine(destination, child.Name), progress);
            Report(progress, child.FullPath);
        }
    }

    private void Report(IProgress<string>? progress, string path) {
        progress?.Report(path);
        AfterReport?.Invoke(path);
    }

    private void AddParents(string fullPath) {
        // Everything between the archive and the entry is a folder, so a
        // test can add "pack.zip\a\b.txt" and get "a" for free.
        var archive = ParseArchive(fullPath);
        if (archive is null) {
            return;
        }

        string? parent = Path.GetDirectoryName(fullPath);
        while (parent is { Length: > 0 } && !parent.Equals(archive.Archive, StringComparison.OrdinalIgnoreCase)) {
            _folders.Add(parent);
            parent = Path.GetDirectoryName(parent);
        }
        _folders.Add(archive.Archive);
    }

    private static bool IsChildOf(string path, string folder) {
        return string.Equals(Path.GetDirectoryName(path), folder, StringComparison.OrdinalIgnoreCase);
    }

    private static FileSystemEntry Entry(string path, EntryKind kind, long? size) {
        return new FileSystemEntry(
            Name: Path.GetFileName(path),
            FullPath: path,
            Kind: kind,
            Size: size,
            ModifiedUtc: new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            IsHidden: false,
            IsReadOnly: false,
            IsSystem: false,
            LinksToDirectory: false);
    }
}
