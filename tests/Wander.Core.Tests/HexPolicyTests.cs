using Wander.Core.Preview;

namespace Wander.Core.Tests;

public class HexPolicyTests {
    [Fact]
    public void NothingElseShowsIt_Bytes() {
        Assert.True(HexPolicy.Shows(PreviewRoute.Unsupported, looksLikeText: false, choice: null));
    }

    [Theory]
    [InlineData(PreviewRoute.Text)]
    [InlineData(PreviewRoute.Code)]
    public void TextThatIsNotText_Bytes(PreviewRoute route) {
        Assert.True(HexPolicy.Shows(route, looksLikeText: false, choice: null));
        Assert.False(HexPolicy.Shows(route, looksLikeText: true, choice: null));
    }

    [Fact]
    public void TheSwitch_Wins() {
        Assert.True(HexPolicy.Shows(PreviewRoute.Text, looksLikeText: true, choice: true));
        Assert.False(HexPolicy.Shows(PreviewRoute.Text, looksLikeText: false, choice: false));
        Assert.False(HexPolicy.Shows(PreviewRoute.Unsupported, looksLikeText: false, choice: false));
    }

    [Theory]
    [InlineData(PreviewRoute.Image)]
    [InlineData(PreviewRoute.Video)]
    [InlineData(PreviewRoute.MaybeText)]
    [InlineData(PreviewRoute.Svg)]
    [InlineData(PreviewRoute.Executable)]
    public void OtherViewers_KeepTheirs(PreviewRoute route) {
        Assert.False(HexPolicy.Offers(route));
        Assert.False(HexPolicy.Shows(route, looksLikeText: false, choice: true));
    }
}
