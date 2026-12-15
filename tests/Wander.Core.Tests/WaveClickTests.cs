using Wander.Core.Preview;

namespace Wander.Core.Tests;

public class WaveClickTests {
    [Fact]
    public void Left_Stopped_Plays() {
        var (act, share) = WaveClick.Decide(right: false, isPlaying: false, x: 50, columns: 100, snapPx: 14);

        Assert.Equal(WaveAct.Play, act);
        Assert.Equal(0.5, share, 6);
    }

    [Fact]
    public void Left_Playing_Seeks() {
        var (act, share) = WaveClick.Decide(right: false, isPlaying: true, x: 25, columns: 100, snapPx: 14);

        Assert.Equal(WaveAct.Seek, act);
        Assert.Equal(0.25, share, 6);
    }

    [Fact]
    public void Right_Playing_Stops() {
        Assert.Equal(WaveAct.Stop, WaveClick.Decide(right: true, isPlaying: true, x: 50, columns: 100, snapPx: 14).Act);
    }

    [Fact]
    public void Right_Stopped_DoesNothing() {
        Assert.Equal(WaveAct.None, WaveClick.Decide(right: true, isPlaying: false, x: 50, columns: 100, snapPx: 14).Act);
    }

    [Fact]
    public void NearTheLeftEdge_StartsFromTheStart() {
        Assert.Equal(0, WaveClick.Decide(right: false, isPlaying: false, x: 14, columns: 100, snapPx: 14).Share);
        Assert.True(WaveClick.Decide(right: false, isPlaying: false, x: 15, columns: 100, snapPx: 14).Share > 0);
    }

    [Fact]
    public void PastAShortShape_StartsFromTheStart() {
        Assert.Equal(0, WaveClick.Decide(right: false, isPlaying: true, x: 80, columns: 60, snapPx: 14).Share);
    }

    [Fact]
    public void FewerThanTwoColumns_CountAsTwo() {
        var (act, share) = WaveClick.Decide(right: false, isPlaying: false, x: 1, columns: 0, snapPx: 0);

        Assert.Equal(WaveAct.Play, act);
        Assert.Equal(0.5, share, 6);
    }
}
