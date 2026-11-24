using Wander.App.Dialogs;
using Wander.App.Resources;
using Wander.Core.FileSystem;

namespace Wander.App.Conflict;

/// <summary>
/// Interactive resolver: one <see cref="ConflictWindow"/> per call, on the
/// UI thread. Always reached through <see cref="DispatcherConflictResolver"/>,
/// because batches run on the thread pool and this one has to be on the
/// dispatcher.
/// </summary>
public sealed class InteractiveConflictResolver : IConflictResolver {
    private readonly bool _skipIdentical;
    private readonly IDialogs _dialogs;


    /// <param name="skipIdentical">
    /// The user's "don't ask about files that are already there
    /// byte-for-byte" setting, read at the moment the batch starts - see
    /// <see cref="Wander.Core.Persistence.AppSettings.SkipIdenticalOnConflict"/>.
    /// </param>
    /// <param name="dialogs">Where "replace for good?" is asked.</param>
    public InteractiveConflictResolver(bool skipIdentical, IDialogs dialogs) {
        _skipIdentical = skipIdentical;
        _dialogs = dialogs;
    }


    public IReadOnlyList<ConflictAnswer>? ResolveAll(ConflictRequest request) {
        return ConflictWindow.Show(request, _skipIdentical);
    }

    public bool ReplaceForGood(RecycleUnavailableException refusal) {
        return _dialogs.Choose(Question(refusal)) == 0;
    }


    /// <summary>
    /// "No Recycle Bin: replace for good?" (audit 2026-11-18, F6) - why, by
    /// the bin's reason, and that the answer holds for the operation. Cancel
    /// - skip - is the default; "replace for good" arms half a second late,
    /// as the delete's own "for good" does: the question comes up in the
    /// middle of whatever the user was typing.
    /// </summary>
    public static ChoiceRequest Question(RecycleUnavailableException refusal) {
        string name = System.IO.Path.GetFileName(refusal.ItemPath.TrimEnd(System.IO.Path.DirectorySeparatorChar, System.IO.Path.AltDirectorySeparatorChar));
        string why = refusal.Reason == RecycleUnavailableReason.PathTooLong ? Strings.ReplaceForGoodTooLong : Strings.ReplaceForGoodNoBin;

        return new ChoiceRequest(
            DialogKind.ReplaceForGood, Strings.ReplaceForGoodTitle, string.Format(why, NameShown.Of(name)),
            new[] { Strings.ReplaceForGoodAction }, ArmDelay: TimeSpan.FromMilliseconds(500));
    }
}
