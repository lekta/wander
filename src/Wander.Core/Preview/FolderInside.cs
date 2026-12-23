using Wander.Core.FileSystem;

namespace Wander.Core.Preview;

/// <summary>What a selected folder's first level is, for the preview to show it.</summary>
public enum FolderInsideKind {
    /// <summary>Nothing to show of it: the census, as before.</summary>
    None,

    /// <summary>One file: the pane shows that file.</summary>
    Single,

    /// <summary>Sounds only: their shapes one under another, as when they are selected.</summary>
    Sounds,

    /// <summary>Pictures, clips or models only: their thumbnails as tiles.</summary>
    Tiles,

    /// <summary>Two fonts or more, and texts at most (a licence, a readme): one text in each font (<see cref="FontStack"/>).</summary>
    Fonts,
}


/// <summary>
/// A selected folder shown by what it holds (decision 2026-11-27, PLAN
/// "Просмотр папки - вложенное"): one file - that file; sounds - their
/// shapes; pictures, clips or models - tiles of them; anything mixed, a
/// subfolder, or nothing the pane can draw - the census. The pane says on
/// top that it is the folder's inside, not the files themselves. Hidden and
/// system files (desktop.ini, Thumbs.db) are left out; companions
/// (<c>.meta</c>, <c>.xmp</c>) are folded into their files by the caller.
/// </summary>
public sealed record FolderInside(FolderInsideKind Kind, IReadOnlyList<FileSystemEntry> Files) {
    public static readonly FolderInside None = new(FolderInsideKind.None, Array.Empty<FileSystemEntry>());

    /// <summary>Tiles when not all of them fit: the best rated less one, and "..." in the last place.</summary>
    public const int BestSlots = 12;

    /// <summary>Ratings are read for so many files at most; past them the best are of these.</summary>
    public const int MaxRated = 1000;

    /// <summary>A folder of more sounds than this gets the census, not a stack.</summary>
    public const int MaxSounds = 100;

    /// <summary>What a font family ships beside its faces - licences, readmes; they do not keep the folder from being one of fonts.</summary>
    private static readonly HashSet<string> _fontCompanions = new(StringComparer.OrdinalIgnoreCase) { ".txt", ".md", ".pdf", ".html", ".htm" };


    /// <summary>
    /// Whether the pane shows a folder by what it holds: a selected folder
    /// always; the open folder with nothing selected too (decision
    /// 2026-12-10), unless the list is a gallery - the list itself shows
    /// its pictures there, and the census keeps the helpers' switches.
    /// </summary>
    public static bool Applies(bool folderSelected, bool nothingSelected, bool listIsGallery) {
        return folderSelected || (nothingSelected && !listIsGallery);
    }


    /// <summary>The inside of a folder from its first level, companions already folded.</summary>
    public static FolderInside Of(IReadOnlyList<FileSystemEntry> children) {
        var files = new List<FileSystemEntry>();
        foreach (var child in children) {
            if (child.IsHidden || child.IsSystem) {
                continue;
            }
            if (child.Kind != EntryKind.File) {
                return None;
            }
            files.Add(child);
        }
        if (files.Count == 0) {
            return None;
        }

        files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        if (files.Count == 1) {
            return PreviewRouter.Route(files[0].FullPath) is PreviewRoute.Unsupported or PreviewRoute.Archive or PreviewRoute.Shortcut
                ? None
                : new FolderInside(FolderInsideKind.Single, files);
        }

        if (files.All(f => AudioTags.IsAudio(f.FullPath))) {
            // A library of samples is no handful to compare: walked over
            // by arrows, each folder would read every header.
            return files.Count <= MaxSounds ? new FolderInside(FolderInsideKind.Sounds, files) : None;
        }

        if (Fonts(files) is { } fonts) {
            return fonts;
        }

        var group = TileGroup(files[0]);

        return group is not null && files.All(f => TileGroup(f) == group)
            ? new FolderInside(FolderInsideKind.Tiles, files)
            : None;
    }

    /// <summary>
    /// The best of <paramref name="files"/> for the tiles that do not all
    /// fit: highest rated first, unrated as zero, then in name order; one
    /// place fewer than <see cref="BestSlots"/>, the last is "...".
    /// </summary>
    /// <param name="files">The folder's files, in name order.</param>
    /// <param name="ranks">Each file's stars, by position; shorter than the files - the rest unrated.</param>
    public static IReadOnlyList<FileSystemEntry> Best(IReadOnlyList<FileSystemEntry> files, IReadOnlyList<int?> ranks) {
        return files
            .Select((f, i) => (File: f, Rank: i < ranks.Count ? ranks[i] ?? 0 : 0, At: i))
            .OrderByDescending(x => x.Rank)
            .ThenBy(x => x.At)
            .Take(BestSlots - 1)
            .Select(x => x.File)
            .ToArray();
    }


    /// <summary>
    /// Fonts and texts at most (decision 6 of the fonts' spec): two fonts or
    /// more - the fonts, texts left out; one - that font; more than
    /// <see cref="FontStack.MaxFonts"/> - the census, as a library of sounds.
    /// Null when the folder is not of fonts.
    /// </summary>
    private static FolderInside? Fonts(List<FileSystemEntry> files) {
        var fonts = files.Where(FontStack.IsFont).ToList();
        if (fonts.Count == 0 || fonts.Count + files.Count(f => _fontCompanions.Contains(Path.GetExtension(f.Name))) != files.Count) {
            return null;
        }

        return fonts.Count switch {
            1 => new FolderInside(FolderInsideKind.Single, fonts),
            > FontStack.MaxFonts => None,
            _ => new FolderInside(FolderInsideKind.Fonts, fonts),
        };
    }

    /// <summary>Which kind of tile a file makes: pictures, clips and models do not mix; null for none.</summary>
    private static PreviewRoute? TileGroup(FileSystemEntry file) {
        return PreviewRouter.Route(file.FullPath) switch {
            PreviewRoute.Image or PreviewRoute.Animation => PreviewRoute.Image,
            PreviewRoute.Video => PreviewRoute.Video,
            PreviewRoute.Model => PreviewRoute.Model,
            _ => null,
        };
    }
}


/// <summary>How a folder's tiles sit in the room the pane has (<see cref="FolderInside"/>).</summary>
public static class InsideTiles {
    /// <summary>The smallest tile worth showing; smaller, the folder's best go there instead.</summary>
    public const double MinTile = 64;

    /// <summary>Between two tiles.</summary>
    public const double Gap = 4;


    /// <summary>
    /// The tiles of <paramref name="count"/> files at the biggest size that
    /// lets all of them fit <paramref name="width"/> by <paramref name="height"/>;
    /// when that is under <see cref="MinTile"/>, the
    /// <see cref="FolderInside.BestSlots"/> places at their biggest size -
    /// or at the smallest, should even those not fit - and
    /// <c>All</c> false.
    /// </summary>
    public static (bool All, int Columns, double Size) Lay(int count, double width, double height) {
        var all = Biggest(count, width, height);
        if (all.Size >= MinTile) {
            return (true, all.Columns, all.Size);
        }

        int slots = Math.Min(count, FolderInside.BestSlots);
        var best = Biggest(slots, width, height);
        if (best.Size >= MinTile) {
            return (false, best.Columns, best.Size);
        }

        int columns = Math.Max(1, (int)((width + Gap) / (MinTile + Gap)));

        return (false, columns, MinTile);
    }

    private static (int Columns, double Size) Biggest(int count, double width, double height) {
        double size = 0;
        int columns = 1;
        for (int c = 1; c <= count; c++) {
            int rows = (count + c - 1) / c;
            double t = Math.Floor(Math.Min((width - (c - 1) * Gap) / c, (height - (rows - 1) * Gap) / rows));
            if (t > size) {
                size = t;
                columns = c;
            }
        }

        return (columns, size);
    }
}
