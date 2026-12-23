namespace Wander.Core.FileSystem;

/// <summary>
/// Strategy a batch copy / move / extract consults about name collisions.
/// Implementations are typically backed by a UI window (interactive
/// resolver) or a fixed policy (tests / scripts).
///
/// <para>
/// Push, not pull: the batch finds every collision before it touches
/// anything and asks about all of them in one call, so the window can show
/// the whole list, let the user decide in any order and change their mind
/// until they press OK - and Cancel there costs nothing, because nothing
/// has moved yet. A collision that appears while the batch is already
/// running (a file that landed in the target folder after the check, or a
/// name inside a merged folder nobody answered for) comes as a second call
/// with that one item.
/// </para>
/// </summary>
public interface IConflictResolver {
    /// <summary>
    /// An answer for every conflict in the request, plus answers for the
    /// pairs found inside folders the user chose to merge; null when the
    /// user backed out of the whole batch. A
    /// <see cref="ConflictResolution.Cancel"/> among the answers means the
    /// same as null - callers treat both as "apply nothing". Never called
    /// with an empty list.
    /// </summary>
    IReadOnlyList<ConflictAnswer>? ResolveAll(ConflictRequest request);

    /// <summary>
    /// "Replace" was the answer, and the recycle bin will not take the file
    /// it replaces - a drive without a bin, a path too long for it
    /// (<see cref="RecycleUnavailableException.Reason"/>): replace for good?
    /// Asked once an operation, at the first such file; the answer holds to
    /// its end (<see cref="ReplaceForGood"/>). True replaces, false skips;
    /// the default answer is false.
    /// </summary>
    bool ReplaceForGood(RecycleUnavailableException refusal);

    /// <summary>
    /// The batch carries .sfz files whose sample paths cannot be kept
    /// (<see cref="SfzRelinker"/>): move them without the path edit? Asked
    /// once, before anything moves. True moves them as plain files, false
    /// cancels the batch; the default answer is false.
    /// </summary>
    bool MoveWithoutRelink(IReadOnlyList<Sfz.SfzProblem> problems) => false;
}
