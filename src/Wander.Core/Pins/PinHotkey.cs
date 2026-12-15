namespace Wander.Core.Pins;

/// <summary>
/// The key that puts a pin on and takes it off (LISTING, "Pins": a choice in
/// the settings from a list). Bound by the physical key, not by the letter
/// it types: <see cref="Backtick"/> is the Cyrillic yo in the Russian layout.
/// </summary>
public enum PinHotkey {
    /// <summary><c>\</c> - not allowed in a name, so it never meets type-ahead.</summary>
    Backslash,

    /// <summary>The key left of 1: <c>`</c>, the Cyrillic yo in the Russian layout.</summary>
    Backtick,

    /// <summary><c>Insert</c> - the mark key of the two-panel file managers.</summary>
    Insert,
}
