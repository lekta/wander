using Wander.Core.Preview;

namespace Wander.Core.Tests;

public class PreviewEpochTests {
    [Fact]
    public void TheLoadBegunLast_IsCurrent() {
        var epoch = new PreviewEpoch();

        var load = epoch.Begin();

        Assert.True(epoch.IsCurrent(load));
        Assert.Equal(load, epoch.Current);
        epoch.Enter(load);
    }

    /// <summary>The answer of a load another one overtook is not applied, and the load is told so.</summary>
    [Fact]
    public void AnOvertakenLoad_IsNotCurrent_AndIsCancelled() {
        var epoch = new PreviewEpoch();
        var stale = epoch.Begin();

        var load = epoch.Begin();

        Assert.False(epoch.IsCurrent(stale));
        Assert.True(stale.IsCancellationRequested);
        Assert.Throws<OperationCanceledException>(() => epoch.Enter(stale));
        Assert.True(epoch.IsCurrent(load));
    }

    /// <summary>The pane let go of its file (an operation takes it away): the load in flight answers about nothing.</summary>
    [Fact]
    public void AfterLeave_NoLoadIsCurrent() {
        var epoch = new PreviewEpoch();
        var load = epoch.Begin();

        epoch.Leave();

        Assert.False(epoch.IsCurrent(load));
        Assert.Throws<OperationCanceledException>(() => epoch.Enter(load));
    }

    /// <summary>A token that is nobody's load - none begun yet, or another source's - writes nothing.</summary>
    [Fact]
    public void ATokenOfNoLoad_IsNotCurrent() {
        var epoch = new PreviewEpoch();

        Assert.False(epoch.IsCurrent(CancellationToken.None));
        Assert.Equal(CancellationToken.None, epoch.Current);

        epoch.Begin();
        using var other = new CancellationTokenSource();

        Assert.False(epoch.IsCurrent(CancellationToken.None));
        Assert.False(epoch.IsCurrent(other.Token));
    }
}
