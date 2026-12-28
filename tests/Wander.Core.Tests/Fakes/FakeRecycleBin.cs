using Wander.Core.FileSystem;

namespace Wander.Core.Tests.Fakes;

/// <summary>
/// In-memory recycle bin for tests: Send removes the entry from the fake fs
/// and records it; Restore puts it back. CallLog mirrors FakeFileSystem.
/// </summary>
internal sealed class FakeRecycleBin : IRecycleBin {
    private readonly FakeFileSystem _fs;
    private readonly Dictionary<RecycleHandle, (bool IsFile, byte[]? Bytes)> _bin = new();

    // What was inside a recycled folder, by its handle: the bin takes a
    // folder whole. Until 2026-12-28 the fake took the folder's name and
    // left its files in the file system, under a folder that was not there.
    private readonly Dictionary<RecycleHandle, (List<string> Folders, Dictionary<string, byte[]> Files)> _inside = new();


    public FakeRecycleBin(FakeFileSystem fs) {
        _fs = fs;
    }


    public List<string> CallLog { get; } = new();

    /// <summary>The bytes of every file the bin holds now - "nothing was lost" counts them as kept.</summary>
    public IEnumerable<byte[]> HeldFiles =>
        _bin.Values.Where(e => e.IsFile).Select(e => e.Bytes!).Concat(_inside.Values.SelectMany(i => i.Files.Values));

    /// <summary>How many more sends of a path fail "in use" before it goes; <see cref="int.MaxValue"/> never goes.</summary>
    public Dictionary<string, int> InUseFor { get; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>Paths the bin takes and names nothing to find them by - no item id, no file in the bin.</summary>
    public HashSet<string> Untraceable { get; } = new(StringComparer.OrdinalIgnoreCase);


    /// <summary>Paths the bin will not take - a drive without one; nothing is touched.</summary>
    public HashSet<string> Unavailable { get; } = new(StringComparer.OrdinalIgnoreCase);


    /// <summary>
    /// Paths that go away just before the bin's run reaches them: the item is
    /// removed and the run answers a plain failure, as the shell does.
    /// </summary>
    public HashSet<string> GoneBeforeTheRun { get; } = new(StringComparer.OrdinalIgnoreCase);


    public RecycleHandle Send(string path) {
        CallLog.Add($"Recycle:{path}");
        if (GoneBeforeTheRun.Contains(path)) {
            _fs.Files.Remove(path);
            _fs.Directories.Remove(path);

            throw new IOException($"Recycle failed (hr=0x80004005) for {path}");
        }
        if (Unavailable.Contains(path)) {
            throw new RecycleUnavailableException(path, RecycleUnavailableReason.NoBin);
        }
        if (InUseFor.TryGetValue(path, out int left) && left > 0) {
            if (left != int.MaxValue) {
                InUseFor[path] = left - 1;
            }

            throw FileInUse.Error(path);
        }
        var handle = Untraceable.Contains(path)
            ? new RecycleHandle(path, DateTime.UtcNow)
            : new RecycleHandle(path, DateTime.UtcNow, BinItemId: Guid.NewGuid().ToString("N"));
        if (_fs.Files.TryGetValue(path, out var bytes)) {
            _bin[handle] = (true, bytes);
            _fs.Files.Remove(path);
        } else if (_fs.Directories.Remove(path)) {
            _bin[handle] = (false, null);
            string prefix = path.TrimEnd('\\') + "\\";
            var folders = _fs.Directories.Where(d => d.StartsWith(prefix, StringComparison.OrdinalIgnoreCase)).ToList();
            var files = _fs.Files.Where(f => f.Key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase))
                .ToDictionary(f => f.Key, f => f.Value, StringComparer.OrdinalIgnoreCase);
            foreach (string folder in folders) {
                _fs.Directories.Remove(folder);
            }
            foreach (string file in files.Keys) {
                _fs.Files.Remove(file);
            }
            _inside[handle] = (folders, files);
        } else {
            throw new FileNotFoundException("Cannot recycle missing path", path);
        }
        return handle;
    }

    public void Restore(RecycleHandle handle) {
        CallLog.Add($"Restore:{handle.OriginalPath}");
        if (!_bin.TryGetValue(handle, out var entry)) {
            throw new IOException($"Handle not found in fake bin: {handle.OriginalPath}");
        }
        if (entry.IsFile) {
            _fs.Files[handle.OriginalPath] = entry.Bytes!;
        } else {
            _fs.Directories.Add(handle.OriginalPath);
            if (_inside.Remove(handle, out var inside)) {
                foreach (string folder in inside.Folders) {
                    _fs.Directories.Add(folder);
                }
                foreach (var (file, bytes) in inside.Files) {
                    _fs.Files[file] = bytes;
                }
            }
        }
        _bin.Remove(handle);
    }
}
