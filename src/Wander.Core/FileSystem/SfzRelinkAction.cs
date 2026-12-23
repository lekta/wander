using Wander.Core.Undo;

namespace Wander.Core.FileSystem;

/// <summary>An SFZ file rewritten after its move: where it is now, its bytes before and after.</summary>
internal sealed record SfzRewrite(string Path, byte[] OldBytes, byte[] NewBytes);


/// <summary>
/// A rewritten SFZ file changed since the move, or its way back is taken:
/// the undo of the move refuses before touching anything.
/// </summary>
public sealed class SfzChangedException : IOException {
    public SfzChangedException(string path)
        : base($"Changed since the move, the undo is not done: {path}") {
        ItemPath = path;
    }


    public string ItemPath { get; }
}


/// <summary>
/// The move of a file or folder whose SFZ files had their paths rewritten
/// after it (FILEOPS, SFZ path edits): one undo step. Everything is
/// checked before the first action - every rewritten file still holds the
/// bytes written (or already the old ones, from an undo stopped half-way),
/// the old place is free - else <see cref="SfzChangedException"/> and
/// nothing is touched. Then the old bytes go back, at the new place, and
/// the move goes back.
/// </summary>
internal sealed record SfzRelinkAction(IFileSystem Fs, IUndoableAction Inner, string OldPath, IReadOnlyList<SfzRewrite> Rewrites)
    : IUndoableAction {
    public string Description => Inner.Description;
    public string Verb => Inner.Verb;
    public int ItemCount => Inner.ItemCount;
    public IReadOnlyList<string> PathsBeforeUndo => Inner.PathsBeforeUndo;
    public IReadOnlyList<string> PathsAfterUndo => Inner.PathsAfterUndo;
    public IReadOnlyList<(string From, string To)> MovesOnUndo => Inner.MovesOnUndo;


    /// <summary>
    /// Back into another folder: the move follows it; the files get their
    /// old bytes all the same - written for the old folder, the undo gives
    /// back what was there.
    /// </summary>
    public IUndoableAction Redirected(IReadOnlyDictionary<string, string> folders) {
        var inner = Inner.Redirected(folders);

        return ReferenceEquals(inner, Inner) ? this : this with { Inner = inner, OldPath = inner.PathsAfterUndo.FirstOrDefault() ?? OldPath };
    }


    public void Undo() {
        Restore();
        Inner.Undo();
    }


    public void Undo(CancellationToken ct, UndoBytes bytes) {
        Restore();
        Inner.Undo(ct, bytes);
    }


    private void Restore() {
        var write = new List<SfzRewrite>();
        foreach (var r in Rewrites) {
            byte[]? now = Fs.FileExists(r.Path) ? Fs.ReadAllBytes(r.Path) : null;
            if (now is not null && now.AsSpan().SequenceEqual(r.NewBytes)) {
                write.Add(r);
            } else if (now is null || !now.AsSpan().SequenceEqual(r.OldBytes)) {
                throw new SfzChangedException(r.Path);
            }
        }

        string newPath = Inner.PathsBeforeUndo.FirstOrDefault() ?? "";
        if (!string.Equals(OldPath, newPath, StringComparison.OrdinalIgnoreCase) && (Fs.FileExists(OldPath) || Fs.DirectoryExists(OldPath))) {
            throw new SfzChangedException(OldPath);
        }

        foreach (var r in write) {
            Fs.ReplaceAtomic(r.Path, r.OldBytes);
        }
    }
}
