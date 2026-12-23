using Wander.Core.Layout;

namespace Wander.Core.Tests;

public class FieldKeysTests {
    [Fact]
    public void TypedCharacter_GoesOn() {
        Assert.False(FieldKeys.Stops(ctrl: false, alt: false, character: true, leaves: false));
    }

    [Fact]
    public void AltGrCharacter_GoesOn() {
        Assert.False(FieldKeys.Stops(ctrl: true, alt: true, character: true, leaves: false));
    }

    [Fact]
    public void CtrlChord_Stops() {
        // Ctrl+Z, Ctrl+C with nothing to undo or copy: not the list's.
        Assert.True(FieldKeys.Stops(ctrl: true, alt: false, character: true, leaves: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AltKey_GoesOn(bool character) {
        // Alt+F4, Alt+Space, Alt+0151 on the keypad.
        Assert.False(FieldKeys.Stops(ctrl: false, alt: true, character, leaves: false));
    }

    [Fact]
    public void NonCharacterKey_Stops() {
        // Enter, Delete with nothing to delete, F5: the window's bindings.
        Assert.True(FieldKeys.Stops(ctrl: false, alt: false, character: false, leaves: false));
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    public void LeavingKey_GoesOn(bool ctrl, bool alt) {
        Assert.False(FieldKeys.Stops(ctrl, alt, character: false, leaves: true));
    }
}
