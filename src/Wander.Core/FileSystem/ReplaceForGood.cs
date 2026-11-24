using Wander.Core.Logging;
using Wander.Core.Undo;

namespace Wander.Core.FileSystem;

/// <summary>
/// "Replace" on a drive whose bin will not take the replaced file (audit
/// 2026-11-18, F6), for one operation. The first refusal asks
/// (<see cref="IConflictResolver.ReplaceForGood"/>), the answer holds to the
/// end. "No" skips. "Yes" sets the target aside under a scratch name beside
/// it - the same volume, so a rename - and it is deleted for good only once
/// the replacement has landed (<see cref="Landed"/>); a replacement that
/// failed or was cancelled puts it back (<see cref="PutBack"/>). Nothing
/// is deleted for a file that did not arrive.
/// </summary>
public sealed class ReplaceForGood {
    private readonly IFileSystem _fs;
    private readonly IConflictResolver _resolver;
    private readonly UndoService _undo;
    private readonly ILogger _log;


    public ReplaceForGood(IFileSystem fs, IConflictResolver resolver, UndoService undo, ILogger log) {
        _fs = fs;
        _resolver = resolver;
        _undo = undo;
        _log = log;
    }


    /// <summary>The answer given; null until the first refusal.</summary>
    public bool? Answer { get; private set; }


    /// <summary>
    /// The bin refused <paramref name="target"/>: asked about once an
    /// operation; "yes" sets it aside, "no" leaves it where it is.
    /// </summary>
    /// <returns>Where the target went; null when the answer is "no".</returns>
    public SetAside? Decide(string target, RecycleUnavailableException refusal) {
        if (Answer is null) {
            Answer = _resolver.ReplaceForGood(refusal);
            _log.Info($"Replace without the bin ({refusal.Reason}): {(Answer.Value ? "for good" : "skipped")}, asked at {target}");
        }
        if (!Answer.Value) {
            _log.Info($"Replace skipped: {target} - the bin will not take it");

            return null;
        }

        string scratch = ScratchFor(target);
        _fs.Rename(target, Path.GetFileName(scratch));

        return new SetAside(target, scratch);
    }

    /// <summary>The replacement landed: what it replaced goes for good, and so does whatever older undo steps needed of it.</summary>
    /// <exception cref="IOException">The delete failed - a folder part-way; what is left stays under the scratch name.</exception>
    public void Landed(SetAside aside) {
        try {
            if (_fs.DirectoryExists(aside.Scratch)) {
                _fs.DeleteDirectory(aside.Scratch, recursive: true);
            } else {
                _fs.DeleteFile(aside.Scratch);
            }
            // An audit line, as a permanent delete writes.
            _log.Info($"Permanent delete: {aside.Target} (replaced, no bin)");
        } finally {
            // Gone in whole or in part, the old content is no longer at its
            // path for any older step to find.
            _undo.Forget(new[] { aside.Target });
        }
    }

    /// <summary>
    /// The replacement did not land, or went back: the target returns under
    /// its name. Whatever stands there now is the operation's own - a
    /// part-copied folder, a copy put back - since the target was moved out
    /// of its way, and goes first. Never throws - says so.
    /// </summary>
    public void PutBack(SetAside aside) {
        try {
            if (_fs.DirectoryExists(aside.Target)) {
                _fs.DeleteDirectory(aside.Target, recursive: true);
            } else if (_fs.FileExists(aside.Target)) {
                _fs.DeleteFile(aside.Target);
            }
            _fs.Rename(aside.Scratch, Path.GetFileName(aside.Target));
            _log.Info($"Replace undone: {aside.Target} is back");
        } catch (Exception ex) {
            _log.Error($"Replace undone, and {aside.Target} could not go back - it is at {aside.Scratch}", ex);
        }
    }


    private string ScratchFor(string target) {
        string parent = Path.GetDirectoryName(target) ?? "";
        string name = Path.GetFileName(target);
        while (true) {
            string candidate = Path.Combine(parent, $"{name}.{Guid.NewGuid():N}"[..(name.Length + 9)] + TransientFiles.ReplaceSuffix);
            if (!_fs.FileExists(candidate) && !_fs.DirectoryExists(candidate)) {
                return candidate;
            }
        }
    }
}


/// <summary>A target moved out of the way of its replacement: <see cref="Target"/> is free, the old content is at <see cref="Scratch"/>.</summary>
public sealed record SetAside(string Target, string Scratch);
