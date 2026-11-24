using Wander.Core.Pins;

namespace Wander.Core.Tests;

/// <summary>
/// Which renames the watcher reports are the echo of Wander's own (audit
/// 2026-11-18, T2): only the exact pair, within the memory, once.
/// </summary>
public class OwnMovesTests {
    private static readonly DateTime _now = new(2026, 11, 19, 12, 0, 0, DateTimeKind.Utc);


    [Fact]
    public void TheExactPair_IsAnEcho() {
        var own = new OwnMoves();
        own.Note(new[] { (@"D:\shoot\a.jpg", @"D:\shoot\b.jpg") }, _now);

        Assert.True(own.IsEcho(@"D:\shoot\a.jpg", @"D:\shoot\b.jpg", _now.AddSeconds(1)));
    }

    [Fact]
    public void ARenameStartingFromTheNewName_IsNotAnEcho() {
        var own = new OwnMoves();
        own.Note(new[] { (@"D:\shoot\a.jpg", @"D:\shoot\b.jpg") }, _now);

        // Another program renames b -> c ten seconds later: the pin follows.
        Assert.False(own.IsEcho(@"D:\shoot\b.jpg", @"D:\shoot\c.jpg", _now.AddSeconds(10)));
    }

    [Fact]
    public void ARenameEndingAtTheOldName_IsNotAnEcho() {
        var own = new OwnMoves();
        own.Note(new[] { (@"D:\shoot\a.jpg", @"D:\shoot\b.jpg") }, _now);

        Assert.False(own.IsEcho(@"D:\shoot\x.jpg", @"D:\shoot\a.jpg", _now.AddSeconds(5)));
    }

    [Fact]
    public void APairOlderThanTheMemory_IsNotAnEcho() {
        var own = new OwnMoves();
        own.Note(new[] { (@"D:\shoot\a.jpg", @"D:\shoot\b.jpg") }, _now);

        Assert.False(own.IsEcho(@"D:\shoot\a.jpg", @"D:\shoot\b.jpg", _now + OwnMoves.Memory + TimeSpan.FromSeconds(1)));
    }

    [Fact]
    public void ThePairIsSpentByItsFirstEcho() {
        var own = new OwnMoves();
        own.Note(new[] { (@"D:\shoot\a.jpg", @"D:\shoot\b.jpg") }, _now);

        Assert.True(own.IsEcho(@"D:\shoot\a.jpg", @"D:\shoot\b.jpg", _now.AddSeconds(1)));
        // The same rename again - made by somebody else this time.
        Assert.False(own.IsEcho(@"D:\shoot\a.jpg", @"D:\shoot\b.jpg", _now.AddSeconds(2)));
    }

    [Fact]
    public void ASwapThroughAScratchName_ComesBackAsOnePair_AndIsAnEcho() {
        // a <-> b by RenameMany: a -> scratch, b -> a, scratch -> b. The
        // watcher drops both halves of the scratch name and reports b -> a
        // alone; the pins already went with the swap.
        var own = new OwnMoves();
        own.Note(new[] { (@"D:\shoot\a.jpg", @"D:\shoot\b.jpg"), (@"D:\shoot\b.jpg", @"D:\shoot\a.jpg") }, _now);

        Assert.True(own.IsEcho(@"D:\shoot\b.jpg", @"D:\shoot\a.jpg", _now.AddSeconds(1)));
    }

    [Fact]
    public void ASwap_EchoesAsBothPairs_WithoutCase() {
        var own = new OwnMoves();
        own.Note(new[] { (@"D:\shoot\a.jpg", @"D:\shoot\b.jpg"), (@"D:\shoot\b.jpg", @"D:\shoot\a.jpg") }, _now);

        Assert.True(own.IsEcho(@"d:\SHOOT\B.jpg", @"D:\shoot\a.JPG", _now.AddSeconds(1)));
        Assert.True(own.IsEcho(@"D:\shoot\a.jpg", @"D:\shoot\b.jpg", _now.AddSeconds(1)));
    }
}
