using Wander.Core.FileSystem;

namespace Wander.Core.Preview;

/// <summary>A file the hex view shows: its path, its length when it was opened, and its first page, read before it is shown.</summary>
public sealed record HexFile(string Path, long Length, byte[] Head);

/// <summary>
/// Reads the hex view's bytes off disk: a page, or a range for the
/// clipboard. The file is opened for each read and let go after it - a
/// view left on a file must not hold it against a move or a delete.
/// </summary>
public static class HexSource {
    /// <summary>The most a selection copies (decision 2026-12-15); past it the copy is refused.</summary>
    public const int MaxCopy = 1024 * 1024;

    /// <summary>Page <paramref name="page"/> of the file (<see cref="HexWindow.PageSize"/>), shorter at its end.</summary>
    public static byte[] ReadPage(string path, long page) {
        return ReadRange(path, page * HexWindow.PageSize, HexWindow.PageSize);
    }

    /// <summary>Up to <paramref name="count"/> bytes from <paramref name="offset"/>; fewer where the file ends.</summary>
    public static byte[] ReadRange(string path, long offset, int count) {
        using var file = SharedRead.Open(path);
        long left = Math.Max(0, file.Length - offset);
        var bytes = new byte[(int)Math.Min(count, left)];
        if (bytes.Length == 0) {
            return bytes;
        }

        file.Position = offset;
        file.ReadExactly(bytes);

        return bytes;
    }
}
