using Wander.Core.Diagnostics;
using Wander.Core.Logging;
using Wander.Core.Operations;
using Wander.Core.Undo;

namespace Wander.Core.FileSystem;

/// <summary>
/// Single entry point for every file-modifying operation in Wander.
/// Registered as a singleton in the service locator so the same instance —
/// and the same undo stack — sees every call site (VM, drop handlers,
/// future scripting, etc.).
///
/// <para>
/// This class is a thin facade: single-item ops (copy / move / delete /
/// rename / create folder) are implemented inline, but the batch and async
/// variants are delegated to <see cref="BatchExecutor"/>. Result types
/// (<see cref="BatchItemResult"/>, <see cref="DeleteResult"/>) live at the
/// namespace level so callers don't need to reach through the facade.
/// </para>
///
/// <para>
/// From outside Core the surface is deliberately the batch API plus
/// <c>RenameMany</c> and <c>CreateNewFolder</c>: everything a user can do
/// applies to a multi-selection, and a file with sidecars is a group even
/// when one row was selected. The single-item ops are internal — the steps
/// the batch path is built from, kept visible to the tests that pin down
/// their guards, logging and undo records.
/// </para>
///
/// <para>
/// Each successful op also lands as an <see cref="IUndoableAction"/> on the
/// shared <see cref="UndoService"/>. Pure read paths still live on
/// <see cref="IFileSystem"/> and bypass this service.
/// </para>
/// </summary>
public sealed class FileOperationService {
    private readonly IFileSystem _fs;
    private readonly IRecycleBin _bin;
    private readonly UndoService _undo;
    private readonly ILogger _log;
    private readonly HeldPaths _held;
    private readonly BatchExecutor _batch;


    /// <summary>Full ctor — used by tests and the production registration in PlatformBootstrapper.</summary>
    /// <param name="kindOf">
    /// The kind of a source's volume, for whether its copy is read back
    /// (<see cref="Verify"/>). A parameter, not the locator (audit
    /// 2026-11-18, T5): without a provider a copy off a flash drive went
    /// unchecked, and no test could see it.
    /// </param>
    /// <param name="held">Claims and the wait for held paths; null has no probe and nobody to name a holder.</param>
    public FileOperationService(
        IFileSystem fs, IRecycleBin bin, UndoService undo, OperationTracker tracker, ILogger log,
        Func<string, VolumeKind> kindOf, HeldPaths? held = null) {
        _fs = fs;
        _bin = bin;
        _undo = undo;
        _log = log;
        _held = held ?? new HeldPaths(new PathClaims());
        _batch = new BatchExecutor(fs, bin, undo, tracker, log, _held) {
            CopyOptionsFor = source => new CopyOptions(CopyVerification.ShouldVerify(Verify, kindOf(source)), SystemCopyOnly),
        };
    }

    /// <summary>Convenience ctor that pulls collaborators from the locator. Used at app startup.</summary>
    public FileOperationService()
        : this(
            ServiceLocator.Get<IFileSystem>(),
            ServiceLocator.Get<IRecycleBin>(),
            ServiceLocator.Get<UndoService>(),
            ServiceLocator.Get<OperationTracker>(),
            Log.Current,
            ServiceLocator.Get<IVolumeInfoProvider>().KindOf,
            new HeldPaths(
                ServiceLocator.Get<PathClaims>(),
                ServiceLocator.TryGet<IFileBusyProbe>(),
                ServiceLocator.TryGet<IFileLockInspector>())) {
    }


    /// <summary>When copies are read back - the setting "Проверять скопированное"; the app copies it in.</summary>
    public VerifyPolicy Verify { get; set; } = VerifyPolicy.Removable;

    /// <summary>
    /// Every copy through Windows' engine, none through Wander's loop - the
    /// debug switch "Копировать средствами Windows", for a complaint about a
    /// copy. Said in the log at the start of every operation it applies to.
    /// </summary>
    public bool SystemCopyOnly { get; set; }


    /// <summary>
    /// The wait for held files for one undo - the same claims, probe and
    /// holder names the operations use (<see cref="UndoService.UndoAsync"/>).
    /// </summary>
    /// <param name="own">The undo's own claim - never in its own way.</param>
    public IUndoStepGate UndoGate(IDisposable? own) {
        return new UndoStepGate(_held.Begin(_log, own));
    }


    // --- Single-item ops (internal — see the note on the class) ---------

    internal void Copy(string source, string destination, bool overwrite = false) {
        using var _ = _undo.BeginOperation();
        if (_fs.DirectoryExists(source)) {
            _fs.CopyDirectory(source, destination, overwrite);
        } else if (_fs.FileExists(source)) {
            _fs.CopyFile(source, destination, overwrite);
        } else {
            throw new FileNotFoundException("Source not found", source);
        }
        _log.Info($"Copy: {source} -> {destination} (overwrite={overwrite})");
        _undo.Push(new CreateAction(_bin, destination, OperationVerbs.Copy));
    }

    internal void Move(string source, string destination) {
        GuardDestructive(source);
        using var _ = _undo.BeginOperation();
        if (!_fs.FileExists(source) && !_fs.DirectoryExists(source)) {
            throw new FileNotFoundException("Source not found", source);
        }
        _fs.MoveEntry(source, destination);
        _log.Info($"Move: {source} -> {destination}");
        _undo.Push(new MoveAction(_fs, source, destination));
    }

    /// <summary>Sends the item to the recycle bin so it remains restorable via Ctrl+Z.</summary>
    internal void Delete(string path) {
        GuardDestructive(path);
        using var _ = _undo.BeginOperation();
        var handle = _bin.Send(path);
        _log.Info($"Delete (recycle): {path}");
        if (RecycleUndo.Of(handle, _bin, _undo, _log) is { } restore) {
            _undo.Push(restore);
        }
    }

    /// <summary>
    /// Skips the recycle bin and removes the item from disk. Not undoable -
    /// and neither is any step whose undo needs the item
    /// (<see cref="UndoService.Forget"/>); the rest of the history stays.
    /// </summary>
    internal void PermanentDelete(string path) {
        GuardDestructive(path);
        using var _ = _undo.BeginOperation();
        if (_fs.DirectoryExists(path)) {
            _fs.DeleteTreeForGood(path);
        } else if (_fs.FileExists(path)) {
            _fs.DeleteFile(path);
        } else {
            throw new FileNotFoundException("Path not found", path);
        }
        // An audit line, not a warning (audit 2026-11-18, L11).
        _log.Info($"Permanent delete: {path}");
        _undo.Forget(new[] { path });
    }

    internal void Rename(string path, string newName) {
        if (string.IsNullOrWhiteSpace(newName)) {
            throw new ArgumentException("New name cannot be empty", nameof(newName));
        }
        newName = Checked(newName);
        GuardDestructive(path);
        using var _ = _undo.BeginOperation();
        using var gate = _held.Begin(_log);
        string oldName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        RenameHeld(gate, path, newName);
        string parent = Path.GetDirectoryName(path) ?? "";
        string newPath = Path.Combine(parent, newName);
        _log.Info($"Rename: {path} -> {Log.Path(newName)}");
        _undo.Push(new RenameAction(_fs, newPath, oldName));
    }

    /// <summary>
    /// Renames a group of files as one action — a main file together with
    /// its companion sidecars, or a whole batch from the rename window.
    /// All-or-nothing: a failure part-way through puts the already-renamed
    /// members back before the exception leaves this method, so the user
    /// never ends up with <c>Ship.png</c> next to <c>Sprite.png.meta</c>.
    ///
    /// <para>
    /// Members may trade names ("a to b, b to a") or shift along ("1 to 2,
    /// 2 to 3"): a member whose new name is still held by a later member
    /// goes through a scratch name first and gets its real one after the
    /// holder has moved. The scratch name carries
    /// <see cref="TransientFiles.ReplaceSuffix"/>, so the folder watcher
    /// does not report it as a file that came and went.
    /// </para>
    /// </summary>
    /// <param name="renames">Path → new name, main file first.</param>
    /// <param name="description">What the undo stack calls the step; the first new name when omitted.</param>
    public void RenameMany(IReadOnlyList<(string Path, string NewName)> renames, string? description = null) {
        if (renames.Count == 1) {
            Rename(renames[0].Path, renames[0].NewName);

            return;
        }

        foreach (var (path, newName) in renames) {
            if (string.IsNullOrWhiteSpace(newName)) {
                throw new ArgumentException("New name cannot be empty", nameof(renames));
            }
            GuardDestructive(path);
        }
        // Checked here, not in RenameStep: a scratch name is ours, and longer.
        renames = renames.Select(r => (r.Path, Checked(r.NewName))).ToList();

        using var _ = _undo.BeginOperation();
        // One wait for the call, not one a file: a hundred files held by a
        // program that is not letting go cost the budget once.
        using var gate = _held.Begin(_log);
        var steps = new List<IUndoableAction>(renames.Count);
        try {
            // Paths still occupied by members not yet renamed. A target
            // among them is taken only for now.
            var held = new HashSet<string>(renames.Select(r => r.Path), StringComparer.OrdinalIgnoreCase);
            var parked = new List<(string ScratchPath, string NewName)>();

            foreach (var (path, newName) in renames) {
                held.Remove(path);
                string parent = Path.GetDirectoryName(path) ?? "";
                if (held.Contains(Path.Combine(parent, newName))) {
                    string scratch = ScratchName(parent, newName);
                    RenameStep(gate, path, scratch, steps);
                    parked.Add((Path.Combine(parent, scratch), newName));
                } else {
                    RenameStep(gate, path, newName, steps);
                }
            }

            foreach (var (scratchPath, newName) in parked) {
                RenameStep(gate, scratchPath, newName, steps);
            }
        } catch (Exception failure) {
            // What would not go back stays undoable, and the user is told how
            // many names stayed new (audit 2026-11-18, F12).
            var left = Rollback(steps);
            if (left.Count == 0) {
                throw;
            }

            _undo.Push(new CompositeAction(description ?? $"Rename to '{renames[0].NewName}'", left, OperationVerbs.Rename, left.Count));
            throw new RenameSplitException(left.Count, failure);
        }

        _undo.Push(new CompositeAction(description ?? $"Rename to '{renames[0].NewName}'", steps, OperationVerbs.Rename, renames.Count));
    }


    /// <summary>
    /// "New folder": <paramref name="baseName"/> in <paramref name="parent"/>,
    /// or its first free "(2)", "(3)"... - a file of that name counts as
    /// taken. Explorer's rule and Explorer's numbers (decision of
    /// 2026-11-19), not <see cref="UniqueNames"/>: "New folder (2)" is what
    /// everybody expects to see next.
    /// </summary>
    /// <returns>The path of the folder made.</returns>
    /// <exception cref="IOException">The parent is in the Windows tree, or the create failed - the name taken meanwhile included.</exception>
    public string CreateNewFolder(string parent, string baseName) {
        string name = baseName;
        for (int i = 2; _fs.FileExists(Path.Combine(parent, name)) || _fs.DirectoryExists(Path.Combine(parent, name)); i++) {
            name = $"{baseName} ({i})";
        }
        CreateFolder(parent, name);

        return Path.Combine(parent, name);
    }

    /// <summary>A folder under exactly <paramref name="name"/>; taken by a file or a folder - refused, nothing to undo (audit 2026-11-18, F10).</summary>
    /// <exception cref="IOException">The parent is in the Windows tree (<see cref="SystemPathGuard.MayWriteInto"/>), the path is taken, or the create failed.</exception>
    internal void CreateFolder(string parent, string name) {
        if (!SystemPathGuard.MayWriteInto(parent, out string reason)) {
            throw new IOException(reason);
        }

        using var _ = _undo.BeginOperation();
        var path = Path.Combine(parent, name);
        _fs.CreateNewDirectory(path);
        _log.Info($"CreateFolder: {path}");
        _undo.Push(new CreateAction(_bin, path));
    }

    /// <summary>
    /// A new file of <paramref name="content"/> in <paramref name="folder"/>
    /// - text or a picture pasted from the clipboard. Named
    /// <paramref name="name"/>, or its next free "(N)"
    /// (<see cref="UniqueNames"/>); undone to the recycle bin, like a folder
    /// created. Nothing is replaced, so nothing is asked.
    /// </summary>
    /// <returns>The path of the file made.</returns>
    /// <exception cref="IOException">The folder is in the Windows tree (<see cref="SystemPathGuard.MayWriteInto"/>), or the write failed.</exception>
    public string CreateFile(string folder, string name, byte[] content) {
        if (!SystemPathGuard.MayWriteInto(folder, out string reason)) {
            throw new IOException(reason);
        }

        using var _ = _undo.BeginOperation();
        string path = UniqueNames.Resolve(
            Path.Combine(folder, name),
            p => _fs.FileExists(p) || _fs.DirectoryExists(p),
            dir => _fs.Enumerate(dir).Select(e => e.Name));
        _fs.WriteNew(path, content);
        _log.Info($"CreateFile: {path} ({content.Length} bytes)");
        _undo.Push(new CreateAction(_bin, path));

        return path;
    }


    private void RenameStep(BusyGate gate, string path, string newName, List<IUndoableAction> steps) {
        string oldName = Path.GetFileName(path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));
        RenameHeld(gate, path, newName);
        string parent = Path.GetDirectoryName(path) ?? "";
        steps.Add(new RenameAction(_fs, Path.Combine(parent, newName), oldName));
        _log.Info($"Rename: {path} -> {Log.Path(newName)}");
    }

    /// <summary>
    /// The rename itself, past whatever holds the path:
    /// an operation of the user's on it refuses the rename by name, a held
    /// file is waited for, a held folder is tried again while it answers
    /// "in use". Synchronous, like the rename: at most the budget.
    /// </summary>
    private void RenameHeld(BusyGate gate, string path, string newName) {
        gate.Check(path);
        if (_fs.DirectoryExists(path)) {
            gate.Retry(path, () => _fs.Rename(path, newName), CancellationToken.None);
        } else {
            gate.WaitForFile(path, CancellationToken.None);
            _fs.Rename(path, newName);
        }
    }

    /// <summary>A name nothing in <paramref name="parent"/> has, marked as ours and transient.</summary>
    private string ScratchName(string parent, string wanted) {
        while (true) {
            string candidate = $"{wanted}.{Guid.NewGuid():N}"[..(wanted.Length + 9)] + TransientFiles.ReplaceSuffix;
            string path = Path.Combine(parent, candidate);
            if (!_fs.FileExists(path) && !_fs.DirectoryExists(path)) {
                return candidate;
            }
        }
    }

    /// <returns>The steps that would not go back, in the order they were done.</returns>
    private List<IUndoableAction> Rollback(IReadOnlyList<IUndoableAction> steps) {
        var left = new List<IUndoableAction>();
        for (int i = steps.Count - 1; i >= 0; i--) {
            try {
                steps[i].Undo();
            } catch (Exception ex) {
                // The group is now split: what stayed new goes on the stack.
                _log.Error($"Rename rollback failed: {steps[i].Description}", ex);
                left.Add(steps[i]);
            }
        }
        left.Reverse();

        return left;
    }


    /// <summary>
    /// A new name as Windows would give it - the dots and spaces at its end
    /// dropped, as Win32 drops them - or a refusal: a separator, a drive,
    /// <c>..</c> or <c>CON</c> would put the file somewhere else.
    /// </summary>
    /// <exception cref="InvalidNameException">Not a name a file can have.</exception>
    private static string Checked(string newName) {
        string trimmed = FileNames.TrimTail(newName);

        return FileNames.IsValidName(trimmed) ? trimmed : throw new InvalidNameException(newName);
    }

    private static void GuardDestructive(string path) {
        if (SystemPathGuard.IsProtected(path, out string reason)) {
            throw new IOException(reason);
        }
    }


    // --- Batch ops (delegate to BatchExecutor) -------------------------

    internal IReadOnlyList<BatchItemResult> CopyMany(IReadOnlyList<string> sources, string targetFolder, IConflictResolver resolver)
        => _batch.CopyMany(sources, targetFolder, resolver);

    internal IReadOnlyList<BatchItemResult> MoveMany(IReadOnlyList<string> sources, string targetFolder, IConflictResolver resolver)
        => _batch.MoveMany(sources, targetFolder, resolver);

    public Task<IReadOnlyList<BatchItemResult>> CopyManyAsync(
        IReadOnlyList<string> sources, string targetFolder, IConflictResolver resolver,
        CancellationToken ct = default)
        => _batch.CopyManyAsync(sources, targetFolder, resolver, ct);

    public Task<IReadOnlyList<BatchItemResult>> MoveManyAsync(
        IReadOnlyList<string> sources, string targetFolder, IConflictResolver resolver,
        CancellationToken ct = default)
        => _batch.MoveManyAsync(sources, targetFolder, resolver, ct);

    // Group overloads: a main file and its companions count as one item for
    // conflicts, for progress and for the status bar. See <see cref="BatchGroup"/>.

    public Task<IReadOnlyList<BatchItemResult>> CopyManyAsync(
        IReadOnlyList<BatchGroup> groups, string targetFolder, IConflictResolver resolver,
        CancellationToken ct = default)
        => _batch.CopyManyAsync(groups, targetFolder, resolver, ct);

    public Task<IReadOnlyList<BatchItemResult>> MoveManyAsync(
        IReadOnlyList<BatchGroup> groups, string targetFolder, IConflictResolver resolver,
        CancellationToken ct = default)
        => _batch.MoveManyAsync(groups, targetFolder, resolver, ct);

    public Task<IReadOnlyList<DeleteResult>> DeleteManyAsync(
        IReadOnlyList<string> paths, bool permanent, CancellationToken ct = default)
        => _batch.DeleteManyAsync(paths, permanent, ct);
}
