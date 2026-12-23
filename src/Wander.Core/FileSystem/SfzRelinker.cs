using Wander.Core.Logging;
using Wander.Core.Sfz;
using Wander.Core.Undo;

namespace Wander.Core.FileSystem;

/// <summary>
/// The SFZ half of a move or copy (FILEOPS, SFZ path edits): the
/// moved .sfz files keep their references to samples that stay. Before the
/// batch, <c>Collect</c> finds the SFZ files among the items and in the
/// folders (with the weighing walk), and <see cref="Check"/> plans the
/// edits for the intended places - a plan that
/// does not come out is put to the user (move without the edit, or cancel
/// the batch). After each group, <see cref="Apply"/> plans again by where
/// things actually landed and writes the new bytes there; for a move, the
/// edit joins the move's undo step (<see cref="SfzRelinkAction"/>). A copy's
/// undo deletes the copy, edited or not. Only the moving files are ever
/// written; a failed edit leaves the file moved as it was, with a warning.
/// </summary>
internal sealed class SfzRelinker {
    private const int MaxDepth = 32;

    private readonly IFileSystem _fs;
    private readonly ILogger _log;
    private readonly List<string> _found = new();


    public SfzRelinker(IFileSystem fs, ILogger log) {
        _fs = fs;
        _log = log;
    }


    /// <summary>The SFZ files the batch carries: the items themselves and those inside folders.</summary>
    public void Collect(IReadOnlyList<(string From, string To)> items, CancellationToken ct) {
        try {
            foreach (var (from, _) in items) {
                Collect(from, 0, ct);
            }
        } catch (OperationCanceledException) {
            // Cancelled while weighing: the batch marks its items Cancelled itself.
            _found.Clear();
        }
    }


    /// <summary>
    /// The plan for the intended places. False when it has problems and the
    /// user did not agree to move without the edit.
    /// </summary>
    public bool Check(IReadOnlyList<(string From, string To)> items, IConflictResolver resolver, string verb) {
        if (_found.Count == 0) {
            return true;
        }

        SfzRelinkPlan plan;
        try {
            plan = SfzRelink.Plan(items, _found, Read, Exists);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            _log.Warn($"{verb}: SFZ paths not planned ({ex.Message}) - the files move as they are");
            _found.Clear();

            return true;
        }
        if (plan.Problems.Count == 0) {
            return true;
        }

        foreach (var p in plan.Problems) {
            _log.Warn($"{verb}: SFZ paths cannot be kept - {p}");
        }
        if (!resolver.MoveWithoutRelink(plan.Problems)) {
            return false;
        }

        _log.Warn($"{verb}: the user moves the SFZ files without the path edit");
        _found.Clear();

        return true;
    }


    /// <summary>
    /// The edits for one landed group. <paramref name="landed"/> - source and
    /// actual place of each entry that landed; for a move, the edited
    /// file's undo joins the move step in <paramref name="steps"/> from
    /// <paramref name="from"/> on.
    /// </summary>
    /// <returns>How many files were edited.</returns>
    public int Apply(IReadOnlyList<(string From, string To)> landed, bool isMove, List<IUndoableAction> steps, int from, string verb) {
        var moved = _found.Where(f => landed.Any(l => Under(f, l.From))).ToList();
        if (moved.Count == 0) {
            return 0;
        }

        SfzRelinkPlan plan;
        try {
            plan = isMove
                ? SfzRelink.Plan(landed, moved, p => Read(Mapped(p, landed)), p => Exists(Mapped(p, landed)))
                : SfzRelink.Plan(landed, moved, Read, Exists);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            _log.Warn($"{verb}: SFZ paths not planned after the move ({ex.Message}) - not edited");

            return 0;
        }
        if (plan.Problems.Count > 0) {
            foreach (var p in plan.Problems) {
                _log.Warn($"{verb}: SFZ paths not edited - {p}");
            }

            return 0;
        }

        int edited = 0;
        foreach (var edit in plan.Edits) {
            if (Write(edit, isMove, steps, from, verb)) {
                edited++;
            }
        }

        return edited;
    }


    private bool Write(SfzEdit edit, bool isMove, List<IUndoableAction> steps, int from, string verb) {
        string path = edit.NewPath;
        int at = -1;
        if (isMove) {
            at = steps.FindIndex(from, s => s.PathsBeforeUndo.Count == 1 && Under(path, s.PathsBeforeUndo[0]) && s is MoveAction or SfzRelinkAction);
            if (at < 0) {
                _log.Warn($"{verb}: SFZ paths not edited - no undo step for {path}");

                return false;
            }
        }

        try {
            if (SystemPathGuard.IsProtected(path, out string reason)) {
                throw new IOException(reason);
            }
            if (!_fs.ReadAllBytesForUpdate(path).AsSpan().SequenceEqual(edit.OldBytes)) {
                throw new IOException("changed during the operation");
            }

            _fs.ReplaceAtomic(path, edit.NewBytes);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            _log.Warn($"{verb}: SFZ paths not edited in {path} ({ex.Message}) - the references are broken");

            return false;
        }

        var rewrite = new SfzRewrite(path, edit.OldBytes, edit.NewBytes);
        if (at >= 0) {
            steps[at] = steps[at] switch {
                SfzRelinkAction r => r with { Rewrites = r.Rewrites.Append(rewrite).ToList() },
                var move => new SfzRelinkAction(_fs, move, move.PathsAfterUndo[0], new[] { rewrite }),
            };
        }
        _log.Info($"{verb}: SFZ paths edited in {path}: "
            + string.Join("; ", edit.Changes.Select(c => $"line {c.Line}: {c.Was ?? "(new)"} -> {c.Now.Replace("\r", "").Replace("\n", " ")}")));

        return true;
    }


    private void Collect(string path, int depth, CancellationToken ct) {
        ct.ThrowIfCancellationRequested();
        if (SfzFile.IsSfzPath(path) && _fs.FileExists(path)) {
            _found.Add(path);

            return;
        }
        if (depth > MaxDepth || !_fs.DirectoryExists(path)) {
            return;
        }

        IReadOnlyList<FileSystemEntry> entries;
        try {
            entries = _fs.Enumerate(path, ct: ct);
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return;
        }
        foreach (var e in entries) {
            if (e.Kind == EntryKind.Directory) {
                Collect(e.FullPath, depth + 1, ct);
            } else if (SfzFile.IsSfzPath(e.Name)) {
                _found.Add(e.FullPath);
            }
        }
    }


    private byte[]? Read(string path) => _fs.FileExists(path) ? _fs.ReadAllBytes(path) : null;


    private bool Exists(string path) => _fs.FileExists(path);


    private static string Mapped(string path, IReadOnlyList<(string From, string To)> landed) {
        foreach (var (from, to) in landed) {
            if (string.Equals(path, from, StringComparison.OrdinalIgnoreCase)) {
                return to;
            }
            if (path.StartsWith(from.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase)) {
                return to + path[from.TrimEnd('\\').Length..];
            }
        }

        return path;
    }


    private static bool Under(string path, string folder) {
        return string.Equals(path, folder, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(folder.TrimEnd('\\') + "\\", StringComparison.OrdinalIgnoreCase);
    }
}
