using System.Text;

namespace Wander.Core.Navigation;

/// <summary>
/// What a path typed into the address bar names. <c>%NAME%</c> is replaced
/// by the variable's value, the way the shell does it: <c>%TEMP%\foo</c>,
/// <c>%APPDATA%\..</c>. A name nobody has set stays as typed - the path is
/// then one that does not exist, and is answered as such.
/// </summary>
public static class AddressInput {
    /// <summary>
    /// The path to open for <paramref name="text"/>; <paramref name="variable"/>
    /// answers a variable's value, or null when it is not set. A full path
    /// that came out of a variable is normalised, so <c>..</c> after it
    /// names the folder above and not a crumb of its own.
    /// </summary>
    public static string Resolve(string text, Func<string, string?> variable) {
        string typed = text.Trim();
        string expanded = Expand(typed, variable);

        return expanded != typed && Path.IsPathFullyQualified(expanded)
            ? Path.GetFullPath(expanded)
            : expanded;
    }


    private static string Expand(string text, Func<string, string?> variable) {
        var result = new StringBuilder(text.Length);
        int at = 0;
        while (at < text.Length) {
            int open = text.IndexOf('%', at);
            int close = open < 0 ? -1 : text.IndexOf('%', open + 1);
            if (close < 0) {
                break;
            }

            // A percent that opens no known name is text; the one after it
            // may still open a name.
            if (close > open + 1 && variable(text[(open + 1)..close]) is { Length: > 0 } value) {
                result.Append(text, at, open - at).Append(value);
                at = close + 1;
            } else {
                result.Append(text, at, close - at);
                at = close;
            }
        }

        return result.Append(text, at, text.Length - at).ToString();
    }
}
