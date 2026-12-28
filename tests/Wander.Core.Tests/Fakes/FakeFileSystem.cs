using Wander.Core.FileSystem;
using Wander.Core.Operations;

namespace Wander.Core.Tests.Fakes;

// Not sealed: FolderStatisticsTests needs a variant that refuses to list one
// particular folder, and overriding Enumerate is cheaper than a second fake.
internal class FakeFileSystem : IFileSystem {
    public HashSet<string> Directories { get; } = new(StringComparer.OrdinalIgnoreCase);
    public Dictionary<string, byte[]> Files { get; } = new(StringComparer.OrdinalIgnoreCase);
    public List<string> CallLog { get; } = new();


    /// <summary>Marked read-only: a delete of the file - or of a folder over it - is refused, as Windows refuses it.</summary>
    public HashSet<string> ReadOnly { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Drive roots of volumes that are not there - a flash drive pulled out; every other root "C:\" is.</summary>
    public HashSet<string> UnpluggedRoots { get; } = new(StringComparer.OrdinalIgnoreCase);


    public bool DirectoryExists(string path) {
        return Directories.Contains(path) || (IsDriveRoot(path) && !UnpluggedRoots.Contains(path));
    }

    /// <summary>"C:\" or "\\server\share" - what <c>Path.GetPathRoot</c> gives.</summary>
    private static bool IsDriveRoot(string path) {
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal)) {
            path = path[4..];
        } else if (path.StartsWith(@"\\", StringComparison.Ordinal)) {
            string[] parts = path[2..].TrimEnd('\\').Split('\\');

            return parts.Length == 2 && parts.All(p => p.Length > 0);
        }

        return path.Length == 3 && char.IsAsciiLetter(path[0]) && path[1] == ':' && path[2] == '\\';
    }

    private static bool Under(string path, string folder) {
        return path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }

    public bool FileExists(string path) {
        return Files.ContainsKey(path);
    }


    public virtual IReadOnlyList<FileSystemEntry> Enumerate(string path, SortOptions? sort = null, CancellationToken ct = default) {
        if (EnumerateFailures.Contains(path)) {
            throw new UnauthorizedAccessException($"Access to '{path}' is denied.");
        }

        var options = sort ?? SortOptions.Default;

        var folderLikes = new List<FileSystemEntry>();
        var files = new List<FileSystemEntry>();

        foreach (string d in Directories) {
            string? parent = System.IO.Path.GetDirectoryName(d);
            if (string.Equals(parent, path, StringComparison.OrdinalIgnoreCase)) {
                folderLikes.Add(new FileSystemEntry(System.IO.Path.GetFileName(d), d, EntryKind.Directory, null, DateTime.MinValue, false, false, false, false));
            }
        }

        foreach (string f in Files.Keys) {
            string? parent = System.IO.Path.GetDirectoryName(f);
            if (string.Equals(parent, path, StringComparison.OrdinalIgnoreCase)) {
                files.Add(new FileSystemEntry(System.IO.Path.GetFileName(f), f, EntryKind.File, Files[f].Length, DateTime.MinValue, false, ReadOnly.Contains(f), false, false));
            }
        }

        var all = new List<FileSystemEntry>(folderLikes.Count + files.Count);
        all.AddRange(folderLikes);
        all.AddRange(files);

        return EntryComparers.Sort(all, options);
    }

    public IReadOnlyList<FileSystemEntry> GetRoots() {
        return Array.Empty<FileSystemEntry>();
    }

    public FileSystemEntry? GetEntry(string path) {
        if (Directories.Contains(path)) {
            return new FileSystemEntry(System.IO.Path.GetFileName(path), path, EntryKind.Directory, null, DateTime.MinValue, false, false, false, false);
        }
        if (Files.TryGetValue(path, out var bytes)) {
            var modified = ModifiedTimes.TryGetValue(path, out var at) ? at : DateTime.MinValue;

            return new FileSystemEntry(System.IO.Path.GetFileName(path), path, EntryKind.File, bytes.Length, modified, false, ReadOnly.Contains(path), false, false);
        }
        return null;
    }

    public IReadOnlyList<string> FileNamesLike(string directory, string pattern) {
        var like = new System.Text.RegularExpressions.Regex(
            "^" + System.Text.RegularExpressions.Regex.Escape(pattern).Replace(@"\*", ".*").Replace(@"\?", ".") + "$",
            System.Text.RegularExpressions.RegexOptions.IgnoreCase);

        return Files.Keys
            .Where(p => string.Equals(System.IO.Path.GetDirectoryName(p), directory, StringComparison.OrdinalIgnoreCase))
            .Select(p => System.IO.Path.GetFileName(p))
            .Where(name => like.IsMatch(name))
            .ToArray();
    }

    /// <summary>Creation times by path; a path without one answers "unknown", like a volume that keeps none.</summary>
    public Dictionary<string, DateTime> CreationTimes { get; } = new(StringComparer.OrdinalIgnoreCase);

    public DateTime? GetCreationTimeUtc(string path) {
        if (!Directories.Contains(path) && !Files.ContainsKey(path)) {
            return null;
        }

        return CreationTimes.TryGetValue(path, out var created) ? created : null;
    }

    public bool HasSubdirectories(string path) {
        foreach (string d in Directories) {
            string? parent = System.IO.Path.GetDirectoryName(d);
            if (string.Equals(parent, path, StringComparison.OrdinalIgnoreCase)) {
                return true;
            }
        }
        return false;
    }

    public string? GetParent(string path) {
        return System.IO.Path.GetDirectoryName(path);
    }


    public void CreateDirectory(string path) {
        CallLog.Add($"CreateDirectory:{path}");
        Directories.Add(path);
    }

    public void CreateNewDirectory(string path) {
        CallLog.Add($"CreateNewDirectory:{path}");
        if (Files.ContainsKey(path) || Directories.Contains(path)) {
            throw new System.IO.IOException($"'{path}' already exists");
        }
        Directories.Add(path);
    }

    public void DeleteFile(string path) {
        CallLog.Add($"DeleteFile:{path}");
        if (ReadOnly.Contains(path)) {
            throw new UnauthorizedAccessException($"Access to the path '{path}' is denied.");
        }
        Files.Remove(path);
    }

    /// <summary>What a delete of a folder takes before it fails half-way, by folder; the rest stays.</summary>
    public Dictionary<string, string[]> DeleteDirectoryFailsAfter { get; } = new(StringComparer.OrdinalIgnoreCase);


    public void DeleteDirectory(string path, bool recursive) {
        CallLog.Add($"DeleteDirectory:{path}:{recursive}");
        if (DeleteDirectoryFailsAfter.TryGetValue(path, out string[]? went)) {
            foreach (string p in went) {
                Files.Remove(p);
                Directories.Remove(p);
            }

            throw new IOException($"Delete stopped half-way: {path}");
        }
        if (recursive && ReadOnly.FirstOrDefault(p => Under(p, path)) is { } held) {
            throw new UnauthorizedAccessException($"Access to the path '{held}' is denied.");
        }
        Directories.Remove(path);
    }

    public void DeleteTreeForGood(string path) {
        CallLog.Add($"DeleteTreeForGood:{path}");
        if (DeleteDirectoryFailsAfter.TryGetValue(path, out string[]? went)) {
            foreach (string p in went) {
                Files.Remove(p);
                Directories.Remove(p);
            }

            throw new IOException($"Delete stopped half-way: {path}");
        }
        ReadOnly.RemoveWhere(p => Under(p, path));
        foreach (string file in Files.Keys.Where(p => Under(p, path)).ToList()) {
            Files.Remove(file);
        }
        Directories.RemoveWhere(p => Under(p, path));
        Directories.Remove(path);
    }

    public byte[] ReadAllBytes(string path) {
        return Files.TryGetValue(path, out byte[]? data)
            ? data
            : throw new System.IO.FileNotFoundException("Not found", path);
    }

    public byte[] ReadAllBytesForUpdate(string path) {
        return ReadAllBytes(path);
    }

    public System.IO.Stream OpenRead(string path) {
        return new System.IO.MemoryStream(ReadAllBytes(path), writable: false);
    }

    /// <summary>Paths <see cref="ReplaceAtomic"/> refuses with an IOException - a write that fails.</summary>
    public HashSet<string> ReplaceFailures { get; } = new(StringComparer.OrdinalIgnoreCase);

    public void ReplaceAtomic(string path, byte[] content) {
        CallLog.Add($"ReplaceAtomic:{path}");
        if (ReplaceFailures.Contains(path)) {
            throw new IOException($"Simulated write failure: {path}");
        }
        Files[path] = content;
    }

    public void WriteNew(string path, byte[] content) {
        CallLog.Add($"WriteNew:{path}");
        if (Files.ContainsKey(path) || Directories.Contains(path)) {
            throw new IOException($"The file '{path}' already exists.");
        }
        Files[path] = content;
    }

    /// <summary>The <c>Zone.Identifier</c> stream of a file, by path: the mark of the internet.</summary>
    public Dictionary<string, byte[]> ZoneMarks { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The volume written to keeps no streams (FAT): a mark does not go on.</summary>
    public bool ZoneMarksRefused { get; set; }

    public bool CopyZoneMark(string from, string to) {
        CallLog.Add($"CopyZoneMark:{from}->{to}");
        if (!ZoneMarks.TryGetValue(from, out byte[]? mark)) {
            return true;
        }
        if (ZoneMarksRefused) {
            return false;
        }
        ZoneMarks[to] = mark.ToArray();

        return true;
    }

    public void ClearReadOnly(string path) {
        CallLog.Add($"ClearReadOnly:{path}");
        ReadOnly.Remove(path);
    }

    /// <summary>
    /// How much of a file goes out per progress report. Small on purpose:
    /// the real copy reports many times inside one file, and a test that
    /// wants to see a bar move part-way through has to be able to.
    /// </summary>
    public int CopyChunk { get; set; } = 4;

    /// <summary>What copies of a source throw, one per call, before one goes through.</summary>
    public Dictionary<string, Queue<Exception>> CopyFailures { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// How many more copies of a source come out different from it - what a
    /// verified copy finds on reading it back.
    /// </summary>
    public Dictionary<string, int> CorruptCopies { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The options every copy was asked with, in order.</summary>
    public List<CopyOptions> CopyOptionsSeen { get; } = new();


    public CopyReport CopyFile(string source, string destination, bool overwrite,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null) {
        CallLog.Add($"CopyFile:{source}->{destination}:{overwrite}");
        options ??= CopyOptions.Plain;
        CopyOptionsSeen.Add(options);
        ct.ThrowIfCancellationRequested();
        if (CopyFailures.TryGetValue(source, out var failures) && failures.Count > 0) {
            throw failures.Dequeue();
        }

        // Lands at its name only whole, as the real copy does under a
        // temporary name: a cancel in the middle leaves nothing there.
        byte[] data = Files[source];
        Files[destination] = data;
        try {
            Report(data.Length, bytesCopied, ct);
        } catch (OperationCanceledException) {
            Files.Remove(destination);

            throw;
        }

        // Read back: a copy that came out different is not kept.
        if (options.Verify && CorruptCopies.TryGetValue(source, out int bad) && bad > 0) {
            CorruptCopies[source] = bad - 1;
            Files.Remove(destination);

            throw new CopyMismatchException(source, destination);
        }

        return new CopyReport(options.SystemOnly ? CopyEngine.System : CopyEngine.Own, options.Verify);
    }

    public CopyReport CopyDirectory(string source, string destination, bool overwrite,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null) {
        CallLog.Add($"CopyDirectory:{source}->{destination}:{overwrite}");
        ct.ThrowIfCancellationRequested();
        Directories.Add(destination);

        return LinksIn.TryGetValue(source, out var links) ? new CopyReport(CopyEngine.None, false, links) : CopyReport.None;
    }

    /// <summary>The links to folders a copy of a folder finds inside it and leaves out, by folder.</summary>
    public Dictionary<string, string[]> LinksIn { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>The time of last change each file written from a stream was given.</summary>
    public Dictionary<string, DateTime> ModifiedTimes { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>How many more writes to a destination come out different from what was read - what a verified write finds.</summary>
    public Dictionary<string, int> CorruptWrites { get; } = new(StringComparer.OrdinalIgnoreCase);


    public CopyReport WriteFromStream(Stream source, long length, string destination, DateTime? modifiedUtc,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null) {
        CallLog.Add($"WriteFromStream:{destination}");
        options ??= CopyOptions.Plain;
        CopyOptionsSeen.Add(options);
        ct.ThrowIfCancellationRequested();
        if (Files.ContainsKey(destination) || Directories.Contains(destination)) {
            throw new IOException($"The file '{destination}' already exists.");
        }

        // Read whole before anything lands, as the real write lands under a
        // temporary name: a stream that breaks half-way leaves nothing.
        using var copy = new MemoryStream();
        byte[] buffer = new byte[Math.Max(1, CopyChunk)];
        int read;
        while ((read = source.Read(buffer, 0, buffer.Length)) > 0) {
            ct.ThrowIfCancellationRequested();
            copy.Write(buffer, 0, read);
            bytesCopied?.Report(read);
        }

        if (options.Verify && CorruptWrites.TryGetValue(destination, out int bad) && bad > 0) {
            CorruptWrites[destination] = bad - 1;

            throw new CopyMismatchException("stream", destination);
        }

        Files[destination] = copy.ToArray();
        if (modifiedUtc is { } modified) {
            ModifiedTimes[destination] = modified;
        }

        return new CopyReport(CopyEngine.Own, options.Verify);
    }

    /// <summary>How many more moves (and renames) of a path fail "in use" before it goes.</summary>
    public Dictionary<string, int> MoveInUseFor { get; } = new(StringComparer.OrdinalIgnoreCase);


    public CopyReport MoveEntry(string source, string destination,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null) {
        CallLog.Add($"MoveEntry:{source}->{destination}");
        ct.ThrowIfCancellationRequested();
        if (MoveInUseFor.TryGetValue(source, out int left) && left > 0) {
            MoveInUseFor[source] = left - 1;

            throw FileInUse.Error(source);
        }
        // A name taken is refused, as File.Move and Directory.Move refuse it:
        // the fake used to write over the file there, and a rename onto a
        // neighbour "worked" in tests and lost the neighbour (2026-12-28).
        // The same name in another case is the item itself.
        if (!string.Equals(source, destination, StringComparison.OrdinalIgnoreCase)
            && (Files.ContainsKey(source) || Directories.Contains(source))
            && (Files.ContainsKey(destination) || (Directories.Contains(destination) && !LeftOnMove.ContainsKey(source)))) {
            throw new IOException($"Cannot create a file when that file already exists: {destination}");
        }

        if (Files.TryGetValue(source, out byte[]? data)) {
            // Across volumes a move is a copy: it reports its bytes, and a
            // cancel in the middle leaves the file where it was.
            if (!string.Equals(Path.GetPathRoot(source), Path.GetPathRoot(destination), StringComparison.OrdinalIgnoreCase)) {
                Report(data.Length, bytesCopied, ct);
            }
            Files.Remove(source);
            Files[destination] = data;
        }

        if (LeftOnMove.TryGetValue(source, out var leftover) && Directories.Contains(source)) {
            // A folder off its volume that kept some of its files: the copy
            // is whole, the source stays with what was left.
            Directories.Add(destination);

            return CopyReport.None with { LeftInSource = leftover };
        }

        if (Directories.Remove(source)) {
            Directories.Add(destination);
            // What is inside goes with the folder.
            foreach (string dir in Directories.Where(d => Under(d, source)).ToList()) {
                Directories.Remove(dir);
                Directories.Add(destination + dir[source.TrimEnd('\\').Length..]);
            }
            foreach (string file in Files.Keys.Where(f => Under(f, source)).ToList()) {
                byte[] content = Files[file];
                Files.Remove(file);
                Files[destination + file[source.TrimEnd('\\').Length..]] = content;
            }
        }

        return CopyReport.None;
    }

    /// <summary>Folders whose move leaves these files at the source - as one off its volume does when they changed during the copy.</summary>
    public Dictionary<string, SourceLeftover[]> LeftOnMove { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Paths whose rename must fail — for exercising rollback paths.</summary>
    public HashSet<string> RenameFailures { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folders <see cref="Enumerate"/> is refused on - access denied.</summary>
    public HashSet<string> EnumerateFailures { get; } = new(StringComparer.OrdinalIgnoreCase);


    public void Rename(string path, string newName) {
        CallLog.Add($"Rename:{path}->{newName}");
        if (RenameFailures.Contains(path)) {
            throw new System.IO.IOException($"Rename refused: {path}");
        }
        string parent = System.IO.Path.GetDirectoryName(path)!;
        MoveEntry(path, System.IO.Path.Combine(parent, newName));
    }


    /// <summary>Hands out <paramref name="length"/> bytes a chunk at a time.</summary>
    private void Report(int length, IProgress<long>? bytesCopied, CancellationToken ct) {
        if (bytesCopied is null) {
            return;
        }

        int chunk = Math.Max(1, CopyChunk);
        for (int sent = 0; sent < length; sent += chunk) {
            ct.ThrowIfCancellationRequested();
            bytesCopied.Report(Math.Min(chunk, length - sent));
        }
    }
}
