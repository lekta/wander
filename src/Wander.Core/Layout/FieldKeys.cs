namespace Wander.Core.Layout;

/// <summary>
/// A key the text field left unhandled, on its way up to the window: does it
/// stop in the field? The window's bindings (Enter opens, Delete deletes,
/// Ctrl+Z undoes, Ctrl+C copies the file) are not for a field one types
/// into. But a key that types text must go on unhandled: WPF turns a key
/// into typed text only after its KeyDown, and only when nobody handled it,
/// so a field that stops every key types nothing.
/// </summary>
public static class FieldKeys {
    /// <param name="ctrl">Ctrl is held.</param>
    /// <param name="alt">Alt is held: goes on - Alt+F4, the window menu, Alt and the keypad's code; with Ctrl it is AltGr, which types.</param>
    /// <param name="character">The key types a character - a letter, a digit, a sign, Space, a dead key or the IME's.</param>
    /// <param name="leaves">The key leaves the field - Esc, Tab - and is the window's to act on.</param>
    public static bool Stops(bool ctrl, bool alt, bool character, bool leaves) {
        if (leaves) {
            return false;
        }

        if (alt) {
            return false;
        }

        return ctrl || !character;
    }
}
