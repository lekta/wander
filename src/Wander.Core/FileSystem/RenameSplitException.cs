namespace Wander.Core.FileSystem;

/// <summary>
/// A group rename failed part-way, and putting the renamed members back
/// failed too (audit 2026-11-18, F12): <see cref="StillNew"/> of them kept
/// their new names, and the undo stack has them. The failure that stopped
/// the rename is the inner exception, with its stack.
/// </summary>
public sealed class RenameSplitException : IOException {
    public RenameSplitException(int stillNew, Exception failure)
        : base($"Rename failed part-way, and {stillNew} name(s) would not go back: {failure.Message}", failure) {
        StillNew = stillNew;
    }


    /// <summary>How many members are still under the name the rename gave them - a scratch name included.</summary>
    public int StillNew { get; }
}
