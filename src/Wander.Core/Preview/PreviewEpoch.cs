using System.Diagnostics.CodeAnalysis;

namespace Wander.Core.Preview;

/// <summary>
/// Whose load the preview pane belongs to. Every change of what the pane
/// is on begins a load and cancels the one before; a load carries its
/// token, and what it finds is written to the pane only while it is the
/// current one. Asked at the door of every loader and after every wait:
/// work cancelled while it ran comes back as if nothing happened, and
/// written then, it put a file already left on show - a video playing
/// under another selection, its file held (review 2026-12-28).
/// UI thread only.
/// </summary>
[SuppressMessage("Design", "CA1001",
    Justification = "A load's source is cancelled when the next begins; its token is still held by work on the pool, so it is left to the collector.")]
public sealed class PreviewEpoch {
    private CancellationTokenSource? _load;

    /// <summary>The current load's token; <see cref="CancellationToken.None"/> before the first.</summary>
    public CancellationToken Current => _load?.Token ?? CancellationToken.None;

    /// <summary>A new load: the one before is cancelled, and nothing it finds from here on is the pane's.</summary>
    public CancellationToken Begin() {
        _load?.Cancel();
        _load = new CancellationTokenSource();

        return _load.Token;
    }

    /// <summary>The pane lets go of what it shows with no load to follow: the one in flight is cancelled.</summary>
    public void Leave() {
        _load?.Cancel();
    }

    /// <summary>Whether <paramref name="load"/> is the load the pane belongs to now - what it found may be written.</summary>
    public bool IsCurrent(CancellationToken load) {
        return _load is { IsCancellationRequested: false } current && load == current.Token;
    }

    /// <summary>The door of a loader: a load that is not the current one goes no further.</summary>
    /// <exception cref="OperationCanceledException">The load was overtaken.</exception>
    public void Enter(CancellationToken load) {
        if (!IsCurrent(load)) {
            throw new OperationCanceledException(load);
        }
    }
}
