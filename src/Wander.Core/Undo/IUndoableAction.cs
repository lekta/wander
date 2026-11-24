using Wander.Core.Operations;

namespace Wander.Core.Undo;

/// <summary>
/// A single reversible step pushed onto <see cref="UndoService"/>. Concrete
/// implementations live in <c>UndoableActions.cs</c> (rename, move,
/// create, delete, composite).
/// </summary>
public interface IUndoableAction {
    /// <summary>
    /// Short phrase for the log. English, like every log line: the user is
    /// told what an undo takes back by <see cref="Verb"/> and
    /// <see cref="ItemCount"/>, in the app's words.
    /// </summary>
    string Description { get; }

    /// <summary>What the action did, as a key into the app's string table (<see cref="OperationVerbs"/>).</summary>
    string Verb => OperationVerbs.Undo;

    /// <summary>How many items the user would count in it - the files of a batch, not its steps.</summary>
    int ItemCount => 1;

    /// <summary>
    /// What the undo has to find where the action left it: the item under
    /// its new name or in its new place for a rename or a move, the created
    /// item for a create, the sidecar for a rating. Empty when the undo
    /// needs nothing on disk - a restore from the recycle bin. A bundle
    /// answers through its <see cref="Steps"/>. <see cref="UndoService.Forget"/>
    /// reads it to drop what a permanent delete made impossible to undo.
    /// </summary>
    IReadOnlyList<string> PathsBeforeUndo => Array.Empty<string>();

    /// <summary>
    /// Where the undone items end up. The UI re-selects these after the
    /// listing refreshes, so Ctrl+Z leaves the user pointing at what just
    /// came back instead of at nothing. Empty when undoing removes the item
    /// (undo of "create") or when the action cannot say.
    /// </summary>
    IReadOnlyList<string> PathsAfterUndo => Array.Empty<string>();

    /// <summary>
    /// Files whose <em>metadata</em> this action changes — the photographs,
    /// not the sidecars beside them. Non-empty only for actions that leave
    /// the folder listing itself alone: nothing appears, disappears or
    /// changes name, so the UI can re-read those few rows instead of
    /// re-listing the folder around the user.
    ///
    /// <para>
    /// Empty is the safe answer and the default. A caller that gets an
    /// empty list refreshes everything, which is always correct and only
    /// sometimes wasteful.
    /// </para>
    /// </summary>
    IReadOnlyList<string> MetadataTargets => Array.Empty<string>();

    /// <summary>
    /// What the undo carries from one path to another: where an item is
    /// now, and where it goes back to - in the order the undo moves them.
    /// Everything that remembers a path (the folder on screen, the history,
    /// a bookmark) follows these through <see cref="FileSystem.PathRewrite"/>,
    /// so undoing the move of the open folder takes the listing back with
    /// it instead of leaving it on a path that is now empty. Empty when the
    /// undo relocates nothing.
    /// </summary>
    IReadOnlyList<(string From, string To)> MovesOnUndo => Array.Empty<(string, string)>();

    /// <summary>
    /// The independent steps this action is made of, in the order they were
    /// done - itself, unless it is a bundle. <see cref="UndoService.UndoAsync"/>
    /// unwinds a bundle step by step, last first: that is where its progress,
    /// its cancellation and "the rest still came back" after one failure
    /// come from.
    /// </summary>
    IReadOnlyList<IUndoableAction> Steps => new[] { this };

    /// <summary>
    /// A bundle of some of <see cref="Steps"/>, under the same description -
    /// what was undone and what is left of an undo stopped half-way. Never
    /// asked of an action that is its own only step.
    /// </summary>
    IUndoableAction WithSteps(IReadOnlyList<IUndoableAction> steps) => this;

    /// <summary>
    /// The action with every item it moves back into a folder named among
    /// the keys of <paramref name="folders"/> going into the folder under
    /// that key instead - the user's answer to "the folder it came from is
    /// gone" (<see cref="UndoDestinations"/>). Itself when it moves nothing
    /// back into those. The keys compare as the caller's dictionary does.
    /// </summary>
    IUndoableAction Redirected(IReadOnlyDictionary<string, string> folders) => this;

    /// <summary>Reverse the original effect. May throw — caller logs.</summary>
    void Undo();

    /// <summary>
    /// <see cref="Undo()"/> as a step of <see cref="UndoService.UndoAsync"/>:
    /// a step that copies - a move back across volumes - stops on
    /// <paramref name="ct"/> between files and reports its
    /// <paramref name="bytes"/> (audit 2026-11-18, F8). The rest are quick
    /// and ignore both.
    /// </summary>
    /// <exception cref="OperationCanceledException">Stopped part-way; nothing is left half-done under a real name.</exception>
    void Undo(CancellationToken ct, UndoBytes bytes) => Undo();
}
