using Wander.Core.FileSystem;

namespace Wander.Core.Tests.Fakes;

/// <summary>
/// "The k-th write to the disk fails": one counter over every call that
/// changes something, shared by <see cref="FaultyFileSystem"/> and
/// <see cref="FaultyRecycleBin"/>. A sweep runs an operation once to count
/// its writes, then once per write with that one failing - what a full
/// disk, a pulled drive or a kill does at a point nobody chose.
/// </summary>
internal sealed class FaultPlan {
    /// <summary>The 1-based write that fails; 0 - none does.</summary>
    public int FailAt { get; set; }

    /// <summary>Writes seen so far.</summary>
    public int Writes { get; private set; }

    /// <summary>The call that was failed, as the fakes' <c>CallLog</c> would name it; null when none was.</summary>
    public string? Failed { get; private set; }


    public void Write(string call) {
        Writes++;
        if (Writes == FailAt) {
            Failed = call;

            throw new IOException($"Simulated fault at write {Writes}: {call}");
        }
    }
}


/// <summary>A file system whose writes go through a <see cref="FaultPlan"/> first; reads go straight.</summary>
internal sealed class FaultyFileSystem : IFileSystem {
    private readonly IFileSystem _inner;
    private readonly FaultPlan _plan;


    public FaultyFileSystem(IFileSystem inner, FaultPlan plan) {
        _inner = inner;
        _plan = plan;
    }


    public bool DirectoryExists(string path) => _inner.DirectoryExists(path);

    public bool FileExists(string path) => _inner.FileExists(path);

    public IReadOnlyList<FileSystemEntry> Enumerate(string path, SortOptions? sort = null, CancellationToken ct = default) =>
        _inner.Enumerate(path, sort, ct);

    public IReadOnlyList<FileSystemEntry> GetRoots() => _inner.GetRoots();

    public FileSystemEntry? GetEntry(string path) => _inner.GetEntry(path);

    public IReadOnlyList<string> FileNamesLike(string directory, string pattern) => _inner.FileNamesLike(directory, pattern);

    public DateTime? GetCreationTimeUtc(string path) => _inner.GetCreationTimeUtc(path);

    public bool HasSubdirectories(string path) => _inner.HasSubdirectories(path);

    public string? GetParent(string path) => _inner.GetParent(path);

    public byte[] ReadAllBytes(string path) => _inner.ReadAllBytes(path);

    public byte[] ReadAllBytesForUpdate(string path) => _inner.ReadAllBytesForUpdate(path);

    public Stream OpenRead(string path) => _inner.OpenRead(path);


    public void CreateDirectory(string path) {
        _plan.Write($"CreateDirectory:{path}");
        _inner.CreateDirectory(path);
    }

    public void CreateNewDirectory(string path) {
        _plan.Write($"CreateNewDirectory:{path}");
        _inner.CreateNewDirectory(path);
    }

    public void DeleteFile(string path) {
        _plan.Write($"DeleteFile:{path}");
        _inner.DeleteFile(path);
    }

    public void DeleteDirectory(string path, bool recursive) {
        _plan.Write($"DeleteDirectory:{path}");
        _inner.DeleteDirectory(path, recursive);
    }

    public void DeleteTreeForGood(string path) {
        _plan.Write($"DeleteTreeForGood:{path}");
        _inner.DeleteTreeForGood(path);
    }

    public void ClearReadOnly(string path) {
        _plan.Write($"ClearReadOnly:{path}");
        _inner.ClearReadOnly(path);
    }

    public bool CopyZoneMark(string from, string to) {
        _plan.Write($"CopyZoneMark:{from}->{to}");

        return _inner.CopyZoneMark(from, to);
    }

    public CopyReport CopyFile(string source, string destination, bool overwrite,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null) {
        _plan.Write($"CopyFile:{source}->{destination}");

        return _inner.CopyFile(source, destination, overwrite, bytesCopied, ct, options);
    }

    public CopyReport CopyDirectory(string source, string destination, bool overwrite,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null) {
        _plan.Write($"CopyDirectory:{source}->{destination}");

        return _inner.CopyDirectory(source, destination, overwrite, bytesCopied, ct, options);
    }

    public CopyReport WriteFromStream(Stream source, long length, string destination, DateTime? modifiedUtc,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null) {
        _plan.Write($"WriteFromStream:{destination}");

        return _inner.WriteFromStream(source, length, destination, modifiedUtc, bytesCopied, ct, options);
    }

    public CopyReport MoveEntry(string source, string destination,
        IProgress<long>? bytesCopied = null, CancellationToken ct = default, CopyOptions? options = null) {
        _plan.Write($"MoveEntry:{source}->{destination}");

        return _inner.MoveEntry(source, destination, bytesCopied, ct, options);
    }

    public void Rename(string path, string newName) {
        _plan.Write($"Rename:{path}->{newName}");
        _inner.Rename(path, newName);
    }

    public void ReplaceAtomic(string path, byte[] content) {
        _plan.Write($"ReplaceAtomic:{path}");
        _inner.ReplaceAtomic(path, content);
    }

    public void WriteNew(string path, byte[] content) {
        _plan.Write($"WriteNew:{path}");
        _inner.WriteNew(path, content);
    }
}


/// <summary>A recycle bin whose sends and restores go through a <see cref="FaultPlan"/> first.</summary>
internal sealed class FaultyRecycleBin : IRecycleBin {
    private readonly IRecycleBin _inner;
    private readonly FaultPlan _plan;


    public FaultyRecycleBin(IRecycleBin inner, FaultPlan plan) {
        _inner = inner;
        _plan = plan;
    }


    public RecycleHandle Send(string path) {
        _plan.Write($"Recycle:{path}");

        return _inner.Send(path);
    }

    public void Restore(RecycleHandle handle) {
        _plan.Write($"Restore:{handle.OriginalPath}");
        _inner.Restore(handle);
    }
}
