using Wander.App.Conflict;
using Wander.App.Dialogs;
using Wander.Core.Actions;
using Wander.Core.FileSystem;

namespace Wander.Harness.Host;

/// <summary>
/// Answers every modal question by policy and remembers what was asked.
/// Default: accept (confirmations go through, so a scenario that deletes
/// deletes). A scenario changes the policy per kind with a <c>dialogs</c>
/// step; the report lists every question in order so a run that answered
/// something it should not have is visible, not silent.
/// </summary>
public sealed class ScriptedDialogs : IDialogs {
    /// <summary>
    /// Kinds answered the same whatever <see cref="DefaultAnswer"/> says - a
    /// scenario that turns the default to "cancel" must not leave the run
    /// hanging on its way out, and one that keeps "accept" must not restart
    /// the app. A <c>dialogs</c> step still overrides them.
    /// </summary>
    private readonly Dictionary<DialogKind, bool> _answers = new() {
        [DialogKind.ExitWithOperations] = true,
        // A restart would leave a real window behind the run.
        [DialogKind.RestartForLanguage] = false,
    };
    private readonly List<string> _records = new();

    /// <summary>
    /// Kinds that answer Cancel whatever <see cref="ChoiceAnswer"/> says:
    /// "try again" repeated by policy would never end while the file stays
    /// held, and "delete for good" is never a scenario's default. A
    /// <c>dialogs</c> step with <c>kind</c> and <c>choice</c> overrides.
    /// </summary>
    private readonly Dictionary<DialogKind, int> _choices = new() {
        [DialogKind.DeleteInUse] = -1,
        [DialogKind.RecycleUnavailable] = -1,
    };


    public bool DefaultAnswer { get; set; } = true;

    public ConflictResolution Conflict { get; set; } = ConflictResolution.Replace;

    /// <summary>What <see cref="Choose"/> returns: the answer's index, -1 cancels.</summary>
    public int ChoiceAnswer { get; set; }

    /// <summary>What <see cref="Prompt"/> returns; null cancels.</summary>
    public string? PromptAnswer { get; set; }

    /// <summary>What <see cref="PickFolder"/> returns; null cancels.</summary>
    public string? FolderAnswer { get; set; }

    /// <summary>What <see cref="PickFile"/> returns; null cancels.</summary>
    public string? FileAnswer { get; set; }

    public IReadOnlyList<string> Records {
        get {
            lock (_records) {
                return _records.ToList();
            }
        }
    }


    public void Answer(DialogKind kind, bool accept) {
        _answers[kind] = accept;
    }

    public bool Ask(DialogRequest request) {
        bool accept = request.Buttons == DialogButtons.Ok
            || (_answers.TryGetValue(request.Kind, out bool policy) ? policy : DefaultAnswer);
        Record($"{request.Kind} [{request.Buttons}] -> {(accept ? "accept" : "cancel")}: {OneLine(request.Message)}");

        return accept;
    }

    /// <summary>
    /// Answered like <see cref="Ask"/> under its kind - or, for "the bin
    /// refused", by its choice policy as it was when that was a choice:
    /// stop here unless a step says otherwise. Nothing is counted: the
    /// question is never on screen.
    /// </summary>
    public bool ConfirmDelete(DeleteConfirmation question) {
        var kind = question.Kind switch {
            DeleteQuestionKind.Permanent => DialogKind.PermanentDeleteConfirm,
            DeleteQuestionKind.Refused => DialogKind.RecycleUnavailable,
            _ => DialogKind.RecycleConfirm,
        };
        bool accept = _answers.TryGetValue(kind, out bool policy) ? policy
            : _choices.TryGetValue(kind, out int choice) ? choice == 0
            : DefaultAnswer;
        Record($"{kind} [{question.Rows.Count} rows] -> {(accept ? "accept" : "cancel")}: {OneLine(question.Headline)}");

        return accept;
    }

    public void AnswerChoice(DialogKind kind, int choice) {
        _choices[kind] = choice;
    }

    public int Choose(ChoiceRequest request) {
        int pick = _choices.TryGetValue(request.Kind, out int policy) ? policy : ChoiceAnswer;
        if (pick >= request.Choices.Count) {
            pick = -1;
        }
        string answer = pick >= 0 ? request.Choices[pick] : "cancel";
        Record($"{request.Kind} [{string.Join(" | ", request.Choices)}] -> {answer}: {OneLine(request.Message)}");

        return pick;
    }

    public string? Prompt(string title, string label, string initial, bool filenameMode) {
        Record($"Prompt '{title}' initial='{initial}' -> {PromptAnswer ?? "(cancel)"}");

        return PromptAnswer;
    }

    public string? PickFolder(string title, string? startAt = null) {
        Record($"PickFolder '{title}' at='{startAt}' -> {FolderAnswer ?? "(cancel)"}");

        return FolderAnswer;
    }

    public string? PickFile(string title, string filter, string? startAt = null, string? fileName = null) {
        Record($"PickFile '{title}' at='{startAt}' -> {FileAnswer ?? "(cancel)"}");

        return FileAnswer;
    }

    public IConflictResolver CreateConflictResolver(bool skipIdentical) {
        return new PolicyConflictResolver(this);
    }


    private void Record(string text) {
        lock (_records) {
            _records.Add(text);
        }
    }

    private static string OneLine(string text) {
        string flat = text.Replace("\r", "").Replace("\n", " | ");

        return flat.Length > 160 ? flat[..160] + "..." : flat;
    }


    private sealed class PolicyConflictResolver : IConflictResolver {
        private readonly ScriptedDialogs _owner;


        public PolicyConflictResolver(ScriptedDialogs owner) {
            _owner = owner;
        }


        public IReadOnlyList<ConflictAnswer>? ResolveAll(ConflictRequest request) {
            _owner.Record($"Conflicts: {request.Conflicts.Count} of {request.ItemCount} -> {_owner.Conflict}");

            return _owner.Conflict == ConflictResolution.Cancel
                ? null
                : request.Conflicts.Select(c => new ConflictAnswer(c, _owner.Conflict)).ToList();
        }

        /// <summary>By the scenario's answer for the kind, as any other choice.</summary>
        public bool ReplaceForGood(RecycleUnavailableException refusal) {
            return _owner.Choose(InteractiveConflictResolver.Question(refusal)) == 0;
        }

        /// <summary>By the scenario's answer for the kind, as any other choice.</summary>
        public bool MoveWithoutRelink(IReadOnlyList<Wander.Core.Sfz.SfzProblem> problems) {
            return _owner.Choose(InteractiveConflictResolver.Question(problems)) == 0;
        }
    }
}
