using Wander.Core.Operations;

namespace Wander.Core.Undo;

/// <summary>
/// The bytes of one undo, for its bar (audit 2026-11-18, F8): a step that
/// copies - a move back to another volume - says how much it is about to
/// move and reports it as it goes; the total grows by each such step, as a
/// failed group's way back grows a batch's. Reports come on the thread that
/// copies and are counted there, not posted anywhere.
/// </summary>
public sealed class UndoBytes : IProgress<long> {
    private readonly IOperationHandle _operation;
    private long _total;


    public UndoBytes(IOperationHandle operation) {
        _operation = operation;
    }


    /// <summary>A step is about to move <paramref name="size"/> bytes.</summary>
    public void Expect(long size) {
        _total += size;
        _operation.SetTotalBytes(_total);
    }

    public void Report(long value) {
        _operation.AdvanceBytes(value);
    }
}
