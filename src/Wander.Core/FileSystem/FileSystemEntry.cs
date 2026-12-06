namespace Wander.Core.FileSystem;

public sealed record FileSystemEntry(
    string Name,
    string FullPath,
    EntryKind Kind,
    long? Size,
    DateTime ModifiedUtc,
    bool IsHidden,
    bool IsReadOnly,
    bool IsSystem,
    bool LinksToDirectory,
    // Original on-disk location for shell-namespace items (currently only
    // Recycle Bin contents — set from the "Original location" shell column).
    // null for ordinary filesystem entries; PreviewController shows it in
    // the footer when present so the user can see where a recycled file
    // came from before deciding to restore it.
    string? OriginalLocation = null,
    // Companion ("integrated") files folded into this row: Sprite.png.meta
    // for Sprite.png, IMG.CR2.pp3 for IMG.CR2. Empty for an ordinary entry
    // and always empty when the integration setting is off — the folder
    // listing is what fills this in, via CompanionResolver.Collapse.
    IReadOnlyList<string>? Companions = null,
    // How the photo is marked up, read out of one of those companions
    // (.pp3 / .xmp) by a pass that runs after the listing has landed — see
    // Listing/RatedListing.WithRatings. null means "not looked at yet"
    // as well as "nothing to say"; the two are the same to everyone above.
    SidecarRating? Rating = null,
    // The line this file matched a content search on, already trimmed for
    // display — see Search/ContentMatcher. null in every ordinary listing,
    // and null for a search hit that matched by name only. Carried on the
    // entry rather than in a side table for the same reason
    // OriginalLocation is: the row on screen is the only place it is ever
    // read, and a parallel dictionary keyed by path would have to be kept
    // in step with a collection that already knows how to carry it.
    string? MatchSnippet = null,
    // How sharp the photo is at its focus point, 0..100 (Imaging/Sharpness.
    // Score) - the number on a gallery cell. Filled by a pass that runs only
    // in the gallery with the sharpness helper on (Listing/SharpListing);
    // null for everything else, and until the pass has been round.
    double? Sharpness = null,
    // The volume a drive's row stands for in the computer's listing
    // (ShellPaths.Computer): what its bar and "free of" line are drawn
    // from. null on every other row, a drive's root opened as a folder
    // included.
    VolumeInfo? Volume = null,
    // What a folder holds, at any depth - only for ordering by size: the
    // table's cell asks Listing/FolderSizes itself, and a row replaced for a
    // number in it would be a row rebuilt (Listing/SizedListing). null on
    // everything else, and until the folder has been weighed.
    long? ContentSize = null,
    // A pin is on it (Pins/PinBook): put on the row from the book as the
    // rows land, and changed in place when the book changes - the row is
    // replaced, never the listing rebuilt.
    bool IsPinned = false) {

    /// <summary>The name as the rows and tips show it - direction marks made visible (<see cref="NameShown"/>); everything else uses <see cref="Name"/>.</summary>
    public string ShownName => NameShown.Of(Name);

    /// <summary>True when this row stands for a file plus its sidecar(s).</summary>
    public bool HasCompanions => Companions is { Count: > 0 };

    /// <summary>A drive in the computer's listing - the rows that get a capacity bar.</summary>
    public bool IsVolume => Volume is not null;

    /// <summary>
    /// Folder this entry lives in. Only interesting in a search result
    /// list, where rows come from many folders at once and the name alone
    /// no longer says which file is which.
    /// </summary>
    public string? ParentFolder => Path.GetDirectoryName(FullPath);

    // Convenience: a .lnk that points at a directory is "directory-like" for
    // sort/open purposes even though its on-disk Kind is still File. Other
    // call sites (sorting in the FS layer, OpenEntry in MainViewModel) read
    // this when they want to treat folder-shortcuts the same as folders.
    public bool IsFolderLike => Kind == EntryKind.Directory || LinksToDirectory;

    /// <summary>
    /// This row with what <paramref name="fresh"/> - the file read again -
    /// says now about it on disk: its size, its date, its attributes. The
    /// rest is the listing's and its passes' - companions, rating, search
    /// snippet, sharpness, folder size, volume, former place, pin - and stays
    /// (audit 2026-11-18, P3: a file another program writes kept the size
    /// and the date it had when the folder was listed).
    /// </summary>
    public FileSystemEntry Restated(FileSystemEntry fresh) {
        return this with {
            Size = fresh.Size,
            ModifiedUtc = fresh.ModifiedUtc,
            IsHidden = fresh.IsHidden,
            IsReadOnly = fresh.IsReadOnly,
            IsSystem = fresh.IsSystem,
        };
    }


    /// <summary>
    /// Whether two readings of the same file say the same thing.
    ///
    /// <para>
    /// Record equality is not usable for this: <see cref="Companions"/> is a
    /// list, and two enumerations of the same folder produce two instances
    /// of it, so every row with a sidecar would count as changed on every
    /// single refresh — losing its container, and with it the selection.
    /// <see cref="Rating"/> on the other hand is a plain record of two ints
    /// and compares by value, which is what makes a rating arriving count as
    /// a change and reach the screen.
    /// </para>
    /// </summary>
    public bool SaysTheSameAs(FileSystemEntry other) {
        return Name == other.Name
            && Kind == other.Kind
            && Size == other.Size
            && ModifiedUtc == other.ModifiedUtc
            && IsHidden == other.IsHidden
            && IsReadOnly == other.IsReadOnly
            && IsSystem == other.IsSystem
            && LinksToDirectory == other.LinksToDirectory
            && OriginalLocation == other.OriginalLocation
            && Rating == other.Rating
            && Sharpness == other.Sharpness
            && Volume == other.Volume
            && ContentSize == other.ContentSize
            && IsPinned == other.IsPinned
            && SameCompanions(Companions, other.Companions);
    }


    private static bool SameCompanions(IReadOnlyList<string>? a, IReadOnlyList<string>? b) {
        if (a is null || a.Count == 0) {
            return b is null || b.Count == 0;
        }
        if (b is null || a.Count != b.Count) {
            return false;
        }

        for (int i = 0; i < a.Count; i++) {
            if (!string.Equals(a[i], b[i], StringComparison.OrdinalIgnoreCase)) {
                return false;
            }
        }

        return true;
    }
}
