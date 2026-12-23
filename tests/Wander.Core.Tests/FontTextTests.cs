using Wander.Core.Preview;

namespace Wander.Core.Tests;

public class FontTextTests {
    /// <summary>A font of Latin letters and figures only.</summary>
    private static bool Latin(int code) {
        return code is (>= 'A' and <= 'Z') or (>= 'a' and <= 'z') or (>= '0' and <= '9');
    }


    [Fact]
    public void Runs_SplitOwnFromMissing_SpacesAreOwn() {
        var runs = FontText.Runs("Hi Мир 1", Latin);

        Assert.Equal(new[] {
            new FontRun("Hi ", false),
            new FontRun("□□□", true),
            new FontRun(" 1", false),
        }, runs);
    }

    [Fact]
    public void Runs_ASurrogatePair_IsOneCharacter() {
        string smile = char.ConvertFromUtf32(0x1F600);

        Assert.Equal(new[] { new FontRun("a", false), new FontRun("□", true) }, FontText.Runs("a" + smile, Latin));
        Assert.Equal(new[] { new FontRun("a" + smile, false) }, FontText.Runs("a" + smile, c => c == 'a' || c == 0x1F600));
    }

    [Fact]
    public void Runs_Empty_IsNone() {
        Assert.Empty(FontText.Runs("", Latin));
    }

    [Fact]
    public void Pick_TheUsersOwn_ElseTheFirstCoveredPangram() {
        string[] pangrams = { "Съешь же", "The fox" };

        Assert.Equal("Мой текст", FontText.Pick("Мой текст", pangrams, Latin));
        Assert.Equal("The fox", FontText.Pick("", pangrams, Latin));
        Assert.Equal("The fox", FontText.Pick("  ", pangrams, Latin));
        Assert.Equal("Съешь же", FontText.Pick(null, pangrams, _ => true));
        Assert.Null(FontText.Pick(null, pangrams, _ => false));
    }

    [Fact]
    public void Covers_IgnoresSpaces() {
        Assert.True(FontText.Covers("ab 12", Latin));
        Assert.False(FontText.Covers("ab ё", Latin));
    }
}
