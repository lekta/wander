namespace Wander.Core;

/// <summary>
/// What one file may cost the reader that opens it, counted in the reader's
/// own unit: steps of a walk, placements of a part, vertices, nodes. Bounds
/// taken from the file - lengths, offsets, depth - say where it ends; they do
/// not say how much work it asks for: a part placed a thousand times, a file
/// that includes itself, a list whose last link points at its first are each
/// a few bytes (review of 2026-12-28). The count is the reader's, one per
/// file, and whatever repeats spends from it.
///
/// <para>
/// Two ways to run out: <see cref="Spend"/> for a reader whose answer past
/// the limit is "not a file of mine" (<see cref="ReadLimitException"/>, a
/// <see cref="FormatException"/> - what every caller of a reader already
/// catches), <see cref="TrySpend"/> for one that keeps what it has read.
/// </para>
/// </summary>
internal sealed class ReadBudget {
    private readonly string _what;
    private long _left;


    /// <param name="what">What is counted, for the message: "3MF placements".</param>
    public ReadBudget(string what, long amount) {
        _what = what;
        _left = amount;
    }


    /// <summary>More was asked than there was.</summary>
    public bool IsSpent => _left < 0;


    /// <summary>Takes <paramref name="count"/>; false once the budget is overdrawn, and from then on.</summary>
    public bool TrySpend(long count = 1) {
        _left = count > _left ? -1 : _left - count;

        return _left >= 0;
    }


    /// <exception cref="ReadLimitException">The budget is overdrawn.</exception>
    public void Spend(long count = 1) {
        if (!TrySpend(count)) {
            throw new ReadLimitException(_what);
        }
    }
}


/// <summary>A file asked its reader for more than a preview gives (<see cref="ReadBudget"/>).</summary>
internal sealed class ReadLimitException : FormatException {
    public ReadLimitException(string what)
        : base($"{what} past the limit") {
    }
}
