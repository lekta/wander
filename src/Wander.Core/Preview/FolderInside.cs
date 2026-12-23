using Wander.Core.FileSystem;

namespace Wander.Core.Preview;

/// <summary>What a selected folder's first level is, for the preview to show it.</summary>
public enum FolderInsideKind {
    /// <summary>Nothing to show of it: the census, as before.</summary>
    None,

    /// <summary>One file: the pane shows that file.</summary>
    Single,

    /// <summary>Sounds: their shapes one under another, as when they are selected.</summary>
    Sounds,

    /// <summary>Pictures, clips or models: their thumbnails as tiles.</summary>
    Tiles,

    /// <summary>Two fonts or more, and texts at most (a licence, a readme): one text in each font (<see cref="FontStack"/>).</summary>
    Fonts,
}


/// <summary>
/// A selected folder shown by what it holds (decision 2026-11-27, PLAN
/// "Просмотр папки - вложенное"): one file - that file; sounds - their
/// shapes; pictures, clips or models - tiles of them; anything mixed, or
/// nothing the pane can draw - the census. By what the folder
/// mostly holds (decision 2026-12-23, <see cref="MainGroup"/>): a few other files beside it - a
/// cover, a cue sheet, a readme - neither break the kind nor show
/// (<see cref="IsFew"/>); subfolders are neither shown nor counted. The pane says on top that it is the folder's
/// inside, not the files themselves. Hidden and system files (desktop.ini,
/// Thumbs.db) are left out; companions (<c>.meta</c>, <c>.xmp</c>) are
/// folded into their files by the caller.
/// </summary>
public sealed record FolderInside(FolderInsideKind Kind, IReadOnlyList<FileSystemEntry> Files) {
    public static readonly FolderInside None = new(FolderInsideKind.None, Array.Empty<FileSystemEntry>());

    /// <summary>Tiles when not all of them fit: the best rated less one, and "..." in the last place.</summary>
    public const int BestSlots = 12;

    /// <summary>Ratings are read for so many files at most; past them the best are of these.</summary>
    public const int MaxRated = 1000;

    /// <summary>A folder of more sounds than this gets the census, not a stack.</summary>
    public const int MaxSounds = 100;

    /// <summary>Other files beside the main ones are few at so many or fewer, whatever the folder's size (<see cref="IsFew"/>).</summary>
    public const int FewOthers = 5;

    /// <summary>In a bigger folder the others are few up to this percent of all its files (<see cref="IsFew"/>).</summary>
    public const int FewPercent = 40;

    /// <summary>What a font family ships beside its faces - licences, readmes; they do not count against its fonts at all.</summary>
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
        int folders = 0;
        foreach (var child in children) {
            if (child.IsHidden || child.IsSystem) {
                continue;
            }
            if (child.Kind != EntryKind.File) {
                // A subfolder neither shows nor counts: a library's node
                // with its sounds is still its sounds (PLAN, run of
                // 2026-12-23); beside it a lone file goes by its kind.
                folders++;
                continue;
            }
            files.Add(child);
        }
        if (files.Count == 0) {
            return None;
        }

        files.Sort((a, b) => StringComparer.OrdinalIgnoreCase.Compare(a.Name, b.Name));
        if (files.Count == 1 && folders == 0) {
            return PreviewRouter.Route(files[0].FullPath) is PreviewRoute.Unsupported or PreviewRoute.Archive or PreviewRoute.Shortcut
                ? None
                : new FolderInside(FolderInsideKind.Single, files);
        }

        if (MainGroup(files) is not { } group) {
            return None;
        }

        var main = files.Where(f => GroupOf(f) == group).ToList();
        int others = files.Count(f => GroupOf(f) != group && !(group == Group.Font && _fontCompanions.Contains(Path.GetExtension(f.Name))));
        if (!IsFew(others, main.Count)) {
            return None;
        }

        if (main.Count == 1) {
            return new FolderInside(FolderInsideKind.Single, main);
        }

        return group switch {
            // A library of samples is no handful to compare: walked over
            // by arrows, each folder would read every header.
            Group.Sound => main.Count <= MaxSounds ? new FolderInside(FolderInsideKind.Sounds, main) : None,
            // Past the ceiling - the census, as a library of sounds
            // (decision 6 of the fonts' spec).
            Group.Font => main.Count > FontStack.MaxFonts ? None : new FolderInside(FolderInsideKind.Fonts, main),
            _ => new FolderInside(FolderInsideKind.Tiles, main),
        };
    }

    /// <summary>
    /// Whether <paramref name="others"/> files beside <paramref name="main"/>
    /// of one kind leave the folder of that kind (decision 2026-12-23, "from
    /// 5 to 40%"): <see cref="FewOthers"/> at most in any folder, past that
    /// while they are <see cref="FewPercent"/>% of all or fewer.
    /// </summary>
    public static bool IsFew(int others, int main) {
        return others <= FewOthers || others * 100 <= FewPercent * (others + main);
    }

    /// <summary>
    /// The kind a folder is of: sounds when there are any - the pictures
    /// beside them are covers and scans; else fonts - beside them,
    /// specimens; else the tiles' kind with the most files, a tie - none.
    /// </summary>
    private static Group? MainGroup(List<FileSystemEntry> files) {
        var counts = files.Select(GroupOf).OfType<Group>().GroupBy(g => g).ToDictionary(g => g.Key, g => g.Count());
        if (counts.ContainsKey(Group.Sound)) {
            return Group.Sound;
        }
        if (counts.ContainsKey(Group.Font)) {
            return Group.Font;
        }

        var tiles = counts.OrderByDescending(c => c.Value).ToList();

        return tiles.Count == 0 || (tiles.Count > 1 && tiles[1].Value == tiles[0].Value) ? null : tiles[0].Key;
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


    /// <summary>What a folder can be made of; pictures, clips and models are tiles each, and do not mix.</summary>
    private enum Group { Sound, Font, Picture, Clip, Model }

    /// <summary>Which kind a file counts to; null for none - a text, a cue sheet, data.</summary>
    private static Group? GroupOf(FileSystemEntry file) {
        if (AudioTags.IsAudio(file.FullPath)) {
            return Group.Sound;
        }
        if (FontStack.IsFont(file)) {
            return Group.Font;
        }

        return PreviewRouter.Route(file.FullPath) switch {
            PreviewRoute.Image or PreviewRoute.Animation => Group.Picture,
            PreviewRoute.Video => Group.Clip,
            PreviewRoute.Model => Group.Model,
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
