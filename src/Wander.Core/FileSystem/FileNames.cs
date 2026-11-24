namespace Wander.Core.FileSystem;

/// <summary>
/// The rule of a name the user gives a file or a folder on Windows - typed
/// in a rename, made by the rename window. Here, not in <c>Rename</c>:
/// <see cref="FileOperationService"/> checks every new name with it, and
/// <c>Rename</c> already depends on this folder (audit 2026-11-18, the
/// cycle step 3 made). A name from an archive and one from a device have
/// rules of their own (<c>ZipCatalog.IsPlainName</c>, <see cref="DevicePath"/>).
/// </summary>
public static class FileNames {
    /// <summary>Windows' cap on a single path component.</summary>
    private const int MaxNameLength = 255;

    private static readonly HashSet<char> _invalidChars = new(Path.GetInvalidFileNameChars());

    private static readonly HashSet<string> _reservedNames = new(StringComparer.OrdinalIgnoreCase) {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };


    /// <summary>Whether a name may be given to a file or folder on Windows.</summary>
    public static bool IsValidName(string name) {
        if (name.Length == 0 || name.Length > MaxNameLength || name == "." || name == "..") {
            return false;
        }
        if (name[^1] == '.' || name[^1] == ' ') {
            return false;
        }
        foreach (char c in name) {
            if (_invalidChars.Contains(c)) {
                return false;
            }
        }

        // "CON.txt" is still CON to the kernel.
        int dot = name.IndexOf('.');
        string stem = dot < 0 ? name : name[..dot];

        return !_reservedNames.Contains(stem);
    }

    /// <summary>
    /// The name without the dots and spaces at its end - what Win32 makes
    /// of <c>b.txt.</c> on a rename anyway, said before it does.
    /// </summary>
    public static string TrimTail(string name) {
        return name.TrimEnd('.', ' ');
    }
}
