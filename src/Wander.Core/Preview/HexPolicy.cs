namespace Wander.Core.Preview;

/// <summary>
/// When the pane shows a file's bytes (decisions 2026-12-15): a file
/// nothing else shows - no route and no signature; a text or code file
/// whose first bytes are not text (UTF-16 without a mark, a binary under
/// a text name); and any of these when the person turns the <c>0x</c>
/// switch, for that file. Everything else keeps its viewer, and a reason
/// the pane gives in words (a codec, a lock, an entry too big) stays words.
/// </summary>
public static class HexPolicy {
    /// <summary>The routes whose files have the <c>0x</c> switch.</summary>
    public static bool Offers(PreviewRoute route) {
        return route is PreviewRoute.Unsupported or PreviewRoute.Text or PreviewRoute.Code;
    }

    /// <summary>
    /// Whether the bytes are shown: the person's <paramref name="choice"/>
    /// for this file first; without one, when nothing else would show the
    /// file or its text is not text.
    /// </summary>
    public static bool Shows(PreviewRoute route, bool looksLikeText, bool? choice) {
        return Offers(route) && (choice ?? (route == PreviewRoute.Unsupported || !looksLikeText));
    }
}
