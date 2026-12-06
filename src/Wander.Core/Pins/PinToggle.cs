namespace Wander.Core.Pins;

/// <summary>
/// What one press of the pin key means for everything it is about (PLAN,
/// "Pins", step 4): every target already pinned - the pins come off them
/// all; otherwise the ones without a pin get one, so one press leaves the
/// whole selection agreeing. The same shape as <c>RatingToggle</c>.
/// </summary>
public static class PinToggle {
    /// <summary>
    /// True - pin the targets that have no pin; false - take the pin off
    /// every target. <paramref name="pinned"/> is whether each target is
    /// pinned now. No targets: true, and there is nothing to pin.
    /// </summary>
    public static bool Pins(IEnumerable<bool> pinned) {
        bool any = false;
        foreach (bool on in pinned) {
            any = true;
            if (!on) {
                return true;
            }
        }

        return !any;
    }
}
