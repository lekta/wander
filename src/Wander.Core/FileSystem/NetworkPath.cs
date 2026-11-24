namespace Wander.Core.FileSystem;

/// <summary>
/// Where the network starts, for the rule that the preview and the list do
/// not go out to what a file refers to (decision of 2026-11-24: the
/// network is reached only by an action the user takes knowing it needs
/// one). A share the user walked into is theirs - its host is "own" for
/// what lies there; any other address is foreign, and not looked at on its
/// own (audit 2026-11-18, V2, V3). No disk, no network here: a drive
/// letter is judged by the kind of its volume, asked by the caller
/// (<c>GetDriveType</c>, which does not go out either).
/// </summary>
public static class NetworkPath {
    /// <summary>
    /// <paramref name="path"/> is on the network: <c>\\host\share\...</c>,
    /// <c>\\?\UNC\host\...</c>, or a letter whose volume is a network drive.
    /// <c>\\?\C:\</c>, <c>\\.\</c> and the rest of the local forms are not.
    /// </summary>
    public static bool Is(string path, Func<string, VolumeKind> kindOf) {
        return PlaceOf(path, kindOf) is not null;
    }

    /// <summary>
    /// <paramref name="target"/> is on the network, somewhere else than
    /// <paramref name="here"/> - another host, another network drive. A
    /// shortcut on a share to a file on the same share is as local as the
    /// shortcut; one on a flash drive to a share is not.
    /// </summary>
    /// <param name="here">Where the file that refers to the target lies; null when nowhere - every network target is foreign.</param>
    public static bool IsForeign(string target, string? here, Func<string, VolumeKind> kindOf) {
        if (PlaceOf(target, kindOf) is not { } there) {
            return false;
        }

        return here is null || !string.Equals(PlaceOf(here, kindOf), there, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A web address that reaches a host other than the page's own:
    /// <c>file://host/...</c> - a UNC path in a page - from a page that is
    /// not on that host. A page built from a string (Markdown, a book, a
    /// table) has no host, and every host is foreign to it. Anything but
    /// <c>file:</c> is not this rule's to judge.
    /// </summary>
    /// <param name="page">The address of the page shown; null for a page built from a string.</param>
    public static bool IsForeignAddress(string address, string? page) {
        if (!Uri.TryCreate(address, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeFile || uri.Host.Length == 0) {
            return false;
        }

        string own = page is not null && Uri.TryCreate(page, UriKind.Absolute, out var shown) && shown.Scheme == Uri.UriSchemeFile
            ? shown.Host
            : "";

        return !string.Equals(uri.Host, own, StringComparison.OrdinalIgnoreCase);
    }


    /// <summary>"host" for a UNC path, "Z:" for a network drive; null for a local path.</summary>
    private static string? PlaceOf(string path, Func<string, VolumeKind> kindOf) {
        if (string.IsNullOrEmpty(path)) {
            return null;
        }
        if (path.StartsWith(@"\\?\UNC\", StringComparison.OrdinalIgnoreCase)) {
            return HostOf(path[@"\\?\UNC\".Length..]);
        }
        if (path.StartsWith(@"\\?\", StringComparison.Ordinal) || path.StartsWith(@"\\.\", StringComparison.Ordinal)) {
            return null;
        }
        if (path.StartsWith(@"\\", StringComparison.Ordinal)) {
            return HostOf(path[2..]);
        }
        if (path.Length >= 2 && char.IsAsciiLetter(path[0]) && path[1] == ':') {
            return kindOf(path[..2] + @"\") == VolumeKind.Network ? path[..2] : null;
        }

        return null;
    }

    private static string? HostOf(string rest) {
        int slash = rest.IndexOfAny(['\\', '/']);
        string host = slash < 0 ? rest : rest[..slash];

        return host.Length > 0 ? host : null;
    }
}
