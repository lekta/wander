using Wander.Core.Pins;

namespace Wander.Core.Tests;

/// <summary>The pin key over several targets (PLAN, "Pins", step 4).</summary>
public class PinToggleTests {
    [Fact]
    public void EveryTargetPinned_TakesThemAllOff() {
        Assert.False(PinToggle.Pins(new[] { true, true, true }));
    }

    [Fact]
    public void SomeTargetsWithoutAPin_PinsThem() {
        Assert.True(PinToggle.Pins(new[] { true, false, true }));
    }

    [Fact]
    public void NoTargetPinned_Pins() {
        Assert.True(PinToggle.Pins(new[] { false, false }));
    }

    /// <summary>One file: the press that toggles it.</summary>
    [Fact]
    public void OneTarget_Toggles() {
        Assert.False(PinToggle.Pins(new[] { true }));
        Assert.True(PinToggle.Pins(new[] { false }));
    }

    [Fact]
    public void NoTargets_SaysPin_AndThereIsNothingToPin() {
        Assert.True(PinToggle.Pins(Array.Empty<bool>()));
    }
}
