using Wander.Core.Undo;

namespace Wander.Core.FileSystem;

/// <summary>
/// <see cref="IUndoStepGate"/> over one <see cref="BusyGate"/>: an undo is a
/// file operation run backwards, and waits for held files the way the
/// operations do (FILEOPS, "undo is an operation").
/// </summary>
internal sealed class UndoStepGate : IUndoStepGate {
    private readonly BusyGate _gate;


    public UndoStepGate(BusyGate gate) {
        _gate = gate;
    }


    public void Run(string path, Action undo, CancellationToken ct) {
        _gate.Retry(path, undo, ct);
    }

    /// <remarks>
    /// The bin would not take what a copy or an extraction made (audit
    /// 2026-11-18, F6): the step stays, the app asks whether to delete it
    /// for good, and a "no" keeps it for the next <c>Ctrl+Z</c>.
    /// </remarks>
    public bool WorthAnotherTry(Exception error) {
        return FileInUse.Is(error)
            || error is ClaimedByOperationException or SourceNotEmptyException or RecycleUnavailableException
            || TransientIo.IsTransient(error);
    }

    public void Dispose() {
        _gate.Dispose();
    }
}
