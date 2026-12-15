namespace Wander.Core.Pins;

/// <summary>
/// Renames and moves Wander made itself, for a short while: the folder
/// watcher reports them again, and the pins have already followed them
/// (audit 2026-11-18, T2). Only the exact pair is its echo - a rename that
/// merely starts from the new name, or ends at the old one, is somebody
/// else's and is followed. A pair is spent by its first echo. The clock is
/// the caller's, so a test does not have to wait.
/// </summary>
public sealed class OwnMoves {
    /// <summary>How long a pair waits for its echo: the watcher answers within a tick or two, the margin is for a slow disk.</summary>
    public static readonly TimeSpan Memory = TimeSpan.FromSeconds(30);

    private readonly List<(string From, string To, DateTime At)> _moves = new();


    /// <summary>The moves just made, all at <paramref name="now"/>.</summary>
    public void Note(IEnumerable<(string From, string To)> moves, DateTime now) {
        // With the watcher off nothing asks IsEcho: old pairs go here too.
        _moves.RemoveAll(m => now - m.At > Memory);
        foreach (var (from, to) in moves) {
            _moves.Add((from, to, now));
        }
    }

    /// <summary>
    /// Whether the watcher's <paramref name="from"/> -> <paramref name="to"/>
    /// is the echo of a pair noted less than <see cref="Memory"/> ago; that
    /// pair is then spent. Older pairs are dropped on the way, as in <see cref="Note"/>.
    /// </summary>
    public bool IsEcho(string from, string to, DateTime now) {
        _moves.RemoveAll(m => now - m.At > Memory);
        int index = _moves.FindIndex(m => Same(m.From, from) && Same(m.To, to));
        if (index < 0) {
            return false;
        }

        _moves.RemoveAt(index);

        return true;
    }


    private static bool Same(string a, string b) {
        return string.Equals(Path.TrimEndingDirectorySeparator(a), Path.TrimEndingDirectorySeparator(b), StringComparison.OrdinalIgnoreCase);
    }
}
