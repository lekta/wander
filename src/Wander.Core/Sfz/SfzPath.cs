using System.Text;
using System.Text.RegularExpressions;

namespace Wander.Core.Sfz;

/// <summary>
/// Path arithmetic of SFZ references, on forward-slash strings: a full
/// path (<c>D:/lib/a.sfz</c>, <c>//server/share/a.sfz</c>) or a relative
/// one as written in the file. The rule (sforzando/ARIA): <c>#include</c>
/// and <c>sample</c> count from the folder of the root .sfz - the one opened
/// in the player - and <c>default_path</c> is glued to <c>sample</c> as a
/// string. Case does not matter. Absolute values are never rewritten.
/// </summary>
public static partial class SfzPath {
    /// <summary>
    /// The longest a value grows to with its names replaced - the longest
    /// path Windows takes. Names defined through each other double it at
    /// every step.
    /// </summary>
    public const int MaxExpanded = 32_767;


    /// <summary>"D:\x\..\y" -> "D:/y"; the root (drive, or server and share) is never climbed out of.</summary>
    public static string Norm(string path) {
        string s = path.Replace('\\', '/');
        string prefix = "";
        if (s.StartsWith("//", StringComparison.Ordinal)) {
            prefix = "//";
            s = s[2..];
        }

        var parts = new List<string>();
        int fixedParts = prefix.Length > 0 ? 2 : -1;
        foreach (string x in s.Split('/')) {
            if (x.Length == 0 || x == ".") {
                continue;
            }

            if (parts.Count == 0 && fixedParts < 0) {
                fixedParts = DrivePattern().IsMatch(x) ? 1 : 0;
            }
            if (x == ".." && parts.Count > Math.Max(fixedParts, 0) && parts[^1] != "..") {
                parts.RemoveAt(parts.Count - 1);
            } else if (x == ".." && parts.Count > 0 && parts.Count <= fixedParts) {
                continue;
            } else {
                parts.Add(x);
            }
        }

        return prefix + string.Join('/', parts);
    }


    public static string Join(string folder, string path) {
        return folder.Length > 0 ? Norm(folder + "/" + path) : Norm(path);
    }


    /// <summary>A value that names a place on its own: "C:..." or "\\...".</summary>
    public static bool IsAbsolute(string value) {
        return DriveStart().IsMatch(value) || value.StartsWith(@"\\", StringComparison.Ordinal)
            || value.StartsWith("//", StringComparison.Ordinal);
    }


    public static string DirName(string path) {
        int i = path.LastIndexOf('/');

        return i < 0 ? "" : path[..i];
    }


    public static bool SameAs(string a, string b) => string.Equals(a, b, StringComparison.OrdinalIgnoreCase);


    /// <summary>Where a reference points: root folder + default_path + sample, as one string.</summary>
    public static string Target(string rootFolder, string defaultPath, string value) {
        string p = defaultPath + value;

        return IsAbsolute(p) ? Norm(p) : Join(rootFolder, p);
    }


    /// <summary>
    /// The relative path from <paramref name="folder"/> to <paramref name="target"/>,
    /// slashes as in <paramref name="like"/>; null when they are on different roots.
    /// </summary>
    public static string? Relative(string target, string folder, string like) {
        string[] t = target.Length > 0 ? target.Split('/') : Array.Empty<string>();
        string[] b = folder.Length > 0 ? folder.Split('/') : Array.Empty<string>();
        int i = 0;
        while (i < t.Length && i < b.Length && SameAs(t[i], b[i])) {
            i++;
        }
        if (!SameAs(Root(target), Root(folder))) {
            return null;
        }

        string r = string.Join('/', Enumerable.Repeat("..", b.Length - i).Concat(t.Skip(i)));

        return like.Contains('\\') ? r.Replace('/', '\\') : r;
    }


    /// <summary>"D:", "//server/share", or "" for a relative path.</summary>
    private static string Root(string path) {
        if (path.StartsWith("//", StringComparison.Ordinal)) {
            string[] parts = path[2..].Split('/');

            return "//" + string.Join('/', parts.Take(2));
        }

        return DriveStart().Match(path) is { Success: true } m ? m.Value : "";
    }


    /// <summary>
    /// "$VAR" names replaced, the longest first; the result is cut at
    /// <see cref="MaxExpanded"/> as it grows, not after.
    /// </summary>
    public static string Expand(string value, IReadOnlyDictionary<string, string> defines) {
        // Every name starts with "$" (SfzFile): most values have none to look for.
        if (!value.Contains('$')) {
            return value;
        }

        foreach (var name in defines.Keys.OrderByDescending(k => k.Length)) {
            int at = name.Length > 0 ? value.IndexOf(name, StringComparison.Ordinal) : -1;
            if (at < 0) {
                continue;
            }

            string with = defines[name];
            var grown = new StringBuilder();
            int from = 0;
            while (at >= 0 && grown.Length <= MaxExpanded) {
                grown.Append(value, from, at - from).Append(with);
                from = at + name.Length;
                at = value.IndexOf(name, from, StringComparison.Ordinal);
            }
            if (grown.Length <= MaxExpanded) {
                grown.Append(value, from, value.Length - from);
            }
            value = grown.ToString(0, Math.Min(grown.Length, MaxExpanded));
        }

        return value;
    }


    /// <summary>A full forward-slash path back to the Windows form.</summary>
    public static string ToWindows(string path) => path.Replace('/', '\\');


    [GeneratedRegex(@"^[A-Za-z]:$")]
    private static partial Regex DrivePattern();


    [GeneratedRegex(@"^[A-Za-z]:")]
    private static partial Regex DriveStart();
}
