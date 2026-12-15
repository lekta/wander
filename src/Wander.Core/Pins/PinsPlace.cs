using Wander.Core.Navigation;
using Wander.Core.Shell;

namespace Wander.Core.Pins;

/// <summary>
/// The list of pins as a place (PLAN, "Pins", step 7): all of them -
/// <see cref="ShellPaths.Pins"/> - or one folder's, the folder's path after
/// it. A path, so history, "back" and the start-up place treat it as any other.
/// </summary>
public static class PinsPlace {
    private const string Separator = "\\";

    public static bool Is(string? path) {
        return path is not null
            && (string.Equals(path, ShellPaths.Pins, StringComparison.OrdinalIgnoreCase)
                || path.StartsWith(ShellPaths.Pins + Separator, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>The place of one folder's pins; null - all of them.</summary>
    public static string Of(string? folder) {
        return string.IsNullOrEmpty(folder) ? ShellPaths.Pins : ShellPaths.Pins + Separator + folder;
    }

    /// <summary>The folder whose pins the place shows; null for all pins or not a pins place.</summary>
    public static string? FolderOf(string? path) {
        if (!Is(path) || path!.Length <= ShellPaths.Pins.Length + Separator.Length) {
            return null;
        }

        return path[(ShellPaths.Pins.Length + Separator.Length)..];
    }

    /// <summary>
    /// The address bar: "Pins", and for a folder "Pins > folder" - the first
    /// crumb leads to all pins. <paramref name="header"/> is the word "Pins".
    /// </summary>
    public static IReadOnlyList<PathCrumb> Crumbs(string path, string header) {
        var all = new PathCrumb(header, ShellPaths.Pins);
        if (FolderOf(path) is not { } folder) {
            return new[] { all };
        }

        return new[] { all, new PathCrumb(NameOf(folder), path) };
    }

    /// <summary>A folder's name as the panel and the address show it: the last part, a root as it is.</summary>
    public static string NameOf(string folder) {
        string trimmed = folder.TrimEnd('\\');
        int cut = trimmed.LastIndexOf('\\');

        return cut < 0 ? folder : trimmed[(cut + 1)..];
    }
}
