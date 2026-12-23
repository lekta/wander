using Wander.Core.FileSystem;

namespace Wander.Core.Preview;

/// <summary>
/// Several fonts selected (PLAN "Просмотр - доработки", fonts): the pane
/// sets one text in each of them, a row a face, instead of one font's card.
/// Two fonts or more among the selection; the other files are only
/// counted ("and N other files"). Two fonts stack rather than split
/// (<see cref="PreviewPair"/>): a line each compares better than two cards.
/// </summary>
/// <param name="Fonts">The font files, in listing order.</param>
/// <param name="Others">How many selected files are not fonts.</param>
public sealed record FontStack(IReadOnlyList<FileSystemEntry> Fonts, int Others) {
    /// <summary>
    /// So many faces at most: each font WPF has read stays in memory for the
    /// life of the process (stand 2026-12-15: 100 faces, +26 MB).
    /// </summary>
    public const int MaxFonts = 100;

    /// <summary>The text size a row starts with.</summary>
    public const double DefaultSize = 28;

    public const double MinSize = 10;

    public const double MaxSize = 96;


    /// <summary>The stack of <paramref name="selection"/>, or null when it holds fewer than two fonts.</summary>
    /// <param name="selection">What is selected, in whatever order the list reports it.</param>
    /// <param name="listing">The rows on screen; decides the order.</param>
    public static FontStack? Of(IReadOnlyList<FileSystemEntry> selection, IReadOnlyList<FileSystemEntry> listing) {
        if (!Applies(selection)) {
            return null;
        }

        var order = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        for (int i = 0; i < listing.Count; i++) {
            order.TryAdd(listing[i].FullPath, i);
        }

        var fonts = selection
            .Where(IsFont)
            .OrderBy(e => order.TryGetValue(e.FullPath, out int i) ? i : int.MaxValue)
            .ToList();

        return new FontStack(fonts, selection.Count - fonts.Count);
    }

    /// <summary>Whether <paramref name="selection"/> holds two font files or more.</summary>
    public static bool Applies(IReadOnlyList<FileSystemEntry> selection) {
        int fonts = 0;
        foreach (var entry in selection) {
            if (IsFont(entry) && ++fonts == 2) {
                return true;
            }
        }

        return false;
    }

    public static bool IsFont(FileSystemEntry entry) {
        return entry.Kind == EntryKind.File && PreviewRouter.Route(entry.FullPath) == PreviewRoute.Font;
    }

    /// <summary>
    /// The faces the rows show: each file's faces in turn (a collection has
    /// several) until <see cref="MaxFonts"/>; a file whose faces do not all
    /// fit is left out whole, and the rest with it; a collection of more
    /// faces than the ceiling is skipped. <c>Left</c> - the files left out.
    /// </summary>
    /// <param name="faces">How many faces each file has, by position; read lazily, so files past the ceiling are never asked.</param>
    public static (IReadOnlyList<(int File, int Face)> Rows, int Left) Faces(int files, Func<int, int> faces) {
        var rows = new List<(int, int)>();
        int skipped = 0;
        for (int i = 0; i < files; i++) {
            int count = Math.Max(1, faces(i));
            if (count > MaxFonts) {
                skipped++;

                continue;
            }
            if (rows.Count + count > MaxFonts) {
                return (rows, files - i + skipped);
            }
            for (int face = 0; face < count; face++) {
                rows.Add((i, face));
            }
        }

        return (rows, skipped);
    }
}
