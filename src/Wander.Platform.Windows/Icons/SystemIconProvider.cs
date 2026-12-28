using System.Collections.Concurrent;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;
using Wander.Core;
using Wander.Core.Diagnostics;
using Wander.Core.FileSystem;
using Wander.Core.Icons;
using Wander.Core.Logging;
using Wander.Core.Operations;
using Wander.Core.Preview;
using Wander.Core.Shell;
using Wander.Platform.Windows.Shell;

namespace Wander.Platform.Windows.Icons;

/// <summary>
/// Provides system icons / thumbnails via the Win32 shell.
///
/// Strategy by size:
///  - <b>Small / Normal</b>: <c>SHGetFileInfo</c>. The shell bakes the
///    link-overlay arrow in at these sizes for free
///    (<c>SHGFI_LINKOVERLAY</c>).
///
///  - <b>Medium (96 px)</b>: a real thumbnail for anything the shell can
///    preview (pictures, RAW, video, PDF, and a folder's peek-inside), the
///    plain registered icon for everything else — the split is
///    <c>IsThumbnailable</c>, the same one the large tier uses. This is what
///    the tile view draws, so a folder of source code keeps costing one
///    cheap <c>SHGetFileInfo</c> per <i>extension</i>, not per file.
///
///  - <b>Large (256 px)</b>: a two-step compose, the same way Explorer does
///    its "Large icons" view —
///      1. base image via <c>IShellItemImageFactory.GetImage</c>; this
///         returns the real thumbnail when the file has a thumbnail
///         provider (images, videos, PDFs…) and falls back to the regular
///         icon otherwise.
///      2. a shortcut's arrow via <c>SHGetFileInfo(SHGFI_OVERLAYINDEX)</c> +
///         <c>IImageList(SHIL_EXTRALARGE).GetOverlayImage / GetIcon</c>,
///         up-scaled and drawn into the bottom-left corner of the 256 px
///         canvas. Any other overlay - a TortoiseGit state - stays out of
///         the picture: the list draws it over the cell (<see cref="OverlayOf"/>).
///
///    The two-step is required because <c>IShellItemImageFactory.GetImage</c>
///    is documented (in samples / community guidance) to NOT compose
///    overlays — that's the caller's job. The jumbo system image list
///    (<c>SHIL_JUMBO</c>) also doesn't reliably contain overlay icons at
///    256 px; the smaller image lists do.
///
/// Caching is keyed by extension where the image is shared by a whole file
/// type (small / normal, and medium for files with no preview) and per-path
/// where it is that one file's own picture. Only the per-path entries count
/// against the memory budget; only the 256-px ones also go to disk.
/// </summary>
public sealed class SystemIconProvider : IIconProvider {
    /// <summary>
    /// How many per-path thumbnails to keep. Small / Normal icons are keyed
    /// by extension and so bounded by how many file types exist; Large ones
    /// are a unique bitmap per file, and a folder of ten thousand photos
    /// browsed in tile view would otherwise hold every one of them for the
    /// rest of the session. At roughly 100 KB apiece this caps that at tens
    /// of megabytes.
    /// </summary>
    private const int MaxCachedThumbnails = 512;

    /// <summary>
    /// A single shell extraction slower than this earns a log line with the
    /// file's path — see the note at the call site in <see cref="GetIcon"/>.
    /// </summary>
    private const int SlowShellLoadMs = 1000;

    /// <summary>
    /// How far, per channel of 255, a pixel of a rendered page may stray
    /// from the paper and still be paper - see <see cref="IsBlankPage"/>.
    /// </summary>
    private const int BlankTolerance = 16;

    /// <summary>
    /// One pixel in this many may stand out from the paper and the page
    /// still reads as blank: a few stray pixels do not make a cover.
    /// </summary>
    private const int BlankShare = 1000;

    /// <summary>
    /// The sizes a path can be cached at, held rather than asked for:
    /// <see cref="ForgetCached"/> runs once per file in a watcher burst,
    /// and <c>Enum.GetValues</c> allocates a fresh array on every call.
    /// </summary>
    private static readonly IconSize[] _sizes = Enum.GetValues<IconSize>();

    /// <summary>
    /// Types whose icon is in the file itself - a program's embedded icon,
    /// an .ico being its own picture, an internet shortcut's favicon - so
    /// the shell answers each file differently and no per-extension slot can
    /// hold them. Keyed by path like a .lnk. Until 2026-09-21 they shared the
    /// extension slot, and every .exe of the session wore the icon of the
    /// first one drawn in the three small sizes.
    /// </summary>
    private static readonly HashSet<string> _ownIconExtensions = new(StringComparer.OrdinalIgnoreCase) {
        ".exe", ".ico", ".cur", ".ani", ".scr", ".cpl", ".url", ".website", ".appref-ms",
    };

    /// <summary>The looks a folder's picture can be cached under besides the plain one (<see cref="FolderLook.KeySuffix"/>).</summary>
    private static readonly string[] _folderLooks = {
        new FolderLook(Grid: true).KeySuffix,
    };

    /// <summary>
    /// PDFs whose first page came out blank in this process (see
    /// <see cref="RenderCoverPlate"/>). Their tile falls back to the
    /// shell's, and that stays off the disk: the next process draws the
    /// page right, and a cached icon would outlive it as the blank did.
    /// </summary>
    private static readonly ConcurrentDictionary<string, byte> _blankPages = new(StringComparer.OrdinalIgnoreCase);

    private readonly Dictionary<string, byte[]> _cache = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Keys the shell had nothing for. Without this the answer "no picture"
    /// costs a shell call every single time it is asked — and it is asked
    /// again on every container the list realises, so scrolling a folder of
    /// files the shell cannot preview turned into hundreds of shell calls a
    /// second that never stopped and never cached anything. Cleared with the
    /// rest of the cache, so a thumbnail that appears later is found again.
    /// </summary>
    private readonly HashSet<string> _missing = new(StringComparer.OrdinalIgnoreCase);
    /// <summary>
    /// Insertion order of the per-path entries, for evicting the oldest.
    /// The path travels with the key so an eviction can drop the stamp
    /// beside it — the key has the path baked into a different place in
    /// every one of its shapes, and parsing it back out would be a rule to
    /// keep in step with <see cref="BuildCacheKey"/> forever.
    /// </summary>
    private readonly Queue<(string Key, string Path)> _thumbnailOrder = new();

    /// <summary>
    /// What the file looked like when its per-path picture was taken. The
    /// cache keys cannot carry it — <see cref="TryGetCachedIcon"/> answers
    /// on the UI thread and must not stat anything — so it is kept beside
    /// them and checked once per row when a listing is published (see
    /// <see cref="ForgetIfChanged"/>), against the reading the listing
    /// already did.
    /// </summary>
    private readonly Dictionary<string, FileStamp> _stamps = new(StringComparer.OrdinalIgnoreCase);
    private readonly Lock _lock = new();

    /// <summary>The overlay badges by index (<see cref="OverlayImage"/>); null where the shell had no picture.</summary>
    private readonly ConcurrentDictionary<int, byte[]?> _overlays = new();

    /// <summary>
    /// Second tier behind the in-memory one: survives a restart, so the
    /// first walk through a folder of RAW files is slow once instead of
    /// once per launch. Only large (per-file) thumbnails go through it —
    /// the smaller sizes are keyed by extension and cost nothing to rebuild.
    /// </summary>
    private readonly ThumbnailDiskCache? _disk;

    /// <summary>Folders drawn from their files' pictures at the two thumbnail steps - see <see cref="FolderPictures"/>.</summary>
    private readonly FolderPictures _folders;

    private int _memoryBudget = MaxCachedThumbnails;

    // Pixels of a Large thumbnail - ThumbnailCacheOptions.ThumbnailSide.
    private volatile int _thumbSide = ThumbnailCacheOptions.Default.ThumbnailSide;


    public SystemIconProvider(ThumbnailDiskCache? disk = null) {
        _disk = disk;
        _folders = new FolderPictures(
            (file, size, cancel) => GetIcon(file, size, default, cancel), file => GetIcon(file, IconSize.Normal), KeepsPicture, disk);
    }


    public byte[]? GetIcon(string path, IconSize size, FolderLook look = default, CancellationToken cancel = default) {
        if (string.IsNullOrEmpty(path)) {
            return null;
        }

        // Asked once and carried through: for a path inside an archive the
        // answer costs a shell call, and both the cache key and the icon
        // itself depend on it.
        bool isFolder = DevicePath.Is(path) ? IsDeviceFolder(path) : System.IO.Directory.Exists(path) || IsArchiveFolder(path);
        var (key, perPath) = BuildCacheKey(path, size, isFolder, look);

        lock (_lock) {
            if (_cache.TryGetValue(key, out byte[]? cached)) {
                return cached;
            }
            if (_missing.Contains(key)) {
                return null;
            }
        }

        // A file's picture asked for on a network or removable drive: its
        // folder counts as opened from now on, and drops the shell's
        // picture it had, to be drawn from its files next time it is shown.
        // A folder being drawn asks this for its own files - opened already.
        if (size is IconSize.Medium or IconSize.Large && !isFolder && _folders.NoteShown(path) is { } opened) {
            ForgetCached(opened);
        }

        if (isFolder && size is IconSize.Medium or IconSize.Large) {
            byte[]? own;
            try {
                using (PerfLog.Measure("bg.folder")) {
                    own = _folders.Render(path, size, look, size == IconSize.Large ? _thumbSide : MediumSize, cancel);
                }
            } catch (OperationCanceledException) {
                // Nobody looks at it any more: neither the shell's picture
                // nor a "no picture" to remember.
                return null;
            } catch {
                // Drawn by the shell then, as before Wander drew folders.
                own = null;
            }
            if (own is not null) {
                Remember(key, own, perPath, path);

                return own;
            }
        }

        // Disk tier, for the 256-px thumbnails only. Both tiers are timed:
        // when tiles are slow to fill in, the question is always whether the
        // cache is answering slowly or the shell is being asked at all.
        //
        // Medium deliberately stays memory-only. Its entries are a quarter
        // of the size and quick to rebuild (the shell's own thumbcache
        // answers most of them), while on disk they would compete with the
        // large ones for the same budget — and the disk key has no size in
        // it, so the two would collide outright.
        bool cacheable = size == IconSize.Large && _disk is not null;
        byte[]? fromDisk;
        using (PerfLog.Measure("bg.thumb-disk")) {
            fromDisk = cacheable ? _disk!.TryRead(path) : null;
        }
        if (fromDisk is not null) {
            Remember(key, fromDisk, perPath, path);

            return fromDisk;
        }

        try {
            byte[]? bytes;
            var asked = System.Diagnostics.Stopwatch.StartNew();
            using (PerfLog.Measure("bg.thumb-shell")) {
                bytes = LoadIcon(path, size, isFolder, _thumbSide, cancel);
            }
            // The PERF line says a shell call was slow; only this one says
            // which file. A single extraction can take seconds (a dead
            // shortcut target, a broken codec, an antivirus holding the
            // file) and it occupies one of AsyncIcon's four slots the whole
            // time — the path is the only way to tell what to blame.
            if (asked.ElapsedMilliseconds >= SlowShellLoadMs) {
                IconLog($"slow shell load: {asked.ElapsedMilliseconds} ms ({size}) — {path}");
            }
            if (bytes is null) {
                // Only the thumbnail tiers remember a "no": there "this
                // file has no preview" is a stable answer that would
                // otherwise be re-asked on every container realisation.
                // Small / Normal are different — every file and folder has
                // *some* icon, so a null there is a transient failure
                // (SHGetFileInfo flaking under the startup burst, observed
                // on folders with custom icons), and remembering it kept
                // the row blank for the whole session.
                if (size is IconSize.Large or IconSize.Medium) {
                    lock (_lock) {
                        _missing.Add(key);
                    }
                }
            } else {
                Remember(key, bytes, perPath, path);
                if (cacheable && KeepsPicture(path)) {
                    using (PerfLog.Measure("bg.thumb-disk-write")) {
                        _disk!.Write(path, bytes);
                    }
                }
            }
            return bytes;
        } catch {
            return null;
        }
    }


    public byte[]? GetSilhouette(string path, IconSize size, FolderLook look = default, CancellationToken cancel = default) {
        if (string.IsNullOrEmpty(path) || size is not (IconSize.Medium or IconSize.Large) || !System.IO.Directory.Exists(path)) {
            return null;
        }

        try {
            using (PerfLog.Measure("bg.folder-silhouette")) {
                return _folders.Silhouette(path, size, look, size == IconSize.Large ? _thumbSide : MediumSize, cancel);
            }
        } catch {
            // Cosmetic and short-lived: the real picture is on its way anyway.
            return null;
        }
    }


    public void ConfigureCache(ThumbnailCacheOptions options) {
        lock (_lock) {
            _memoryBudget = Math.Max(1, options.MemoryEntries);
            if (_thumbSide != options.ThumbnailSide) {
                // Thumbnails drawn at the old size: the disk tier has the
                // size in its key, the memory one is dropped.
                _thumbSide = options.ThumbnailSide;
                _cache.Clear();
                _thumbnailOrder.Clear();
                _missing.Clear();
                _stamps.Clear();
            }
            TrimMemory();
        }
        _disk?.Configure(options.DiskEnabled, options.DiskBudgetBytes, options.ThumbnailSide);
    }


    public void ClearCache() {
        AudioCover.Forget();
        lock (_lock) {
            _cache.Clear();
            _thumbnailOrder.Clear();
            _missing.Clear();
            _stamps.Clear();
        }
        _disk?.Clear();
    }


    public bool ForgetIfChanged(string path, FileStamp stamp) {
        if (string.IsNullOrEmpty(path) || !stamp.IsKnown) {
            return false;
        }

        lock (_lock) {
            // Nothing cached, or cached from a reading that matches: leave
            // it. Not knowing the stamp counts as a match — the entry came
            // from a path that has no file behind it (a shell sentinel, a
            // folder inside an archive), and there is nothing to compare.
            if (!_stamps.TryGetValue(path, out var known) || known == stamp) {
                return false;
            }
        }

        // Memory only. The stamps disagree, so the disk tier is keyed on
        // the old one and the next load will not find it anyway — and this
        // runs once per row of a landing listing, on the UI thread, where a
        // file deletion has no business being.
        ForgetCached(path);

        return true;
    }


    public void Forget(string path) {
        if (string.IsNullOrEmpty(path)) {
            return;
        }

        ForgetCached(path);

        // The disk goes on a worker: this is called once per file in a
        // watcher burst — unpacking an archive into the folder on screen is
        // hundreds of them — from the UI thread. The next load of this
        // picture is itself queued behind AsyncIcon's gate, so the deletion
        // is there long before anything looks.
        if (_disk is { } disk) {
            _ = Task.Run(() => disk.Forget(path));
        }
    }


    public (string? Directory, long SizeBytes) DescribeCache() {
        return _disk is null ? (null, 0) : (_disk.Directory, _disk.CurrentSizeBytes());
    }


    /// <summary>
    /// The already-decoded bytes for this path, or null. Called from the UI
    /// thread once per row as a folder draws, so it must not touch the disk:
    /// <see cref="BuildCacheKey"/> asks <c>Directory.Exists</c> to tell a
    /// folder from a file, and a few hundred of those land on the dispatcher
    /// exactly when the folder is trying to appear.
    ///
    /// <para>
    /// Instead the caller says which it is, when its row knows
    /// (<paramref name="isFolder"/>), and the matching shape of key is
    /// looked up. "Look under both, at most one was ever stored" was the
    /// rule until 2026-09-21 and it answered wrong: a file key shared by a
    /// whole type (<c>file|noext</c>, <c>ext|.txt</c>) is stored long before
    /// a given folder is first drawn, so a new folder named <c>fast</c> came
    /// up in the tree with the icon of a file with no extension - for the
    /// session, since nothing re-asks a row that already has a picture. A
    /// caller that does not know is answered from per-path keys only.
    /// </para>
    /// </summary>
    public byte[]? TryGetCachedIcon(string path, IconSize size, bool? isFolder = null, FolderLook look = default) {
        if (string.IsNullOrEmpty(path)) {
            return null;
        }

        lock (_lock) {
            if (IsShellNamespacePath(path)) {
                return _cache.GetValueOrDefault(BuildCacheKey(path, size, isFolder: false, look).Key);
            }

            if (isFolder != false && _cache.TryGetValue(FolderKey(path, size, look), out byte[]? asFolder)) {
                return asFolder;
            }
            if (isFolder == true) {
                return null;
            }

            var (key, perPath) = BuildFileCacheKey(path, size);

            return isFolder == false || perPath ? _cache.GetValueOrDefault(key) : null;
        }
    }

    /// <summary>
    /// The shell's overlay index for the file, the one Explorer would draw.
    /// Nothing for a shortcut - its arrow is in the picture
    /// (<see cref="LoadJumboImage"/>) - nor for a path no overlay handler
    /// can know: inside an archive, on a device.
    /// </summary>
    public int OverlayOf(string path) {
        if (string.IsNullOrEmpty(path) || path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            || DevicePath.Is(path) || Archives.Inside(path) || IsShellNamespacePath(path)) {
            return 0;
        }

        return GetOverlayIndex(path);
    }

    /// <summary>The badge, from the sharpest list that has it; kept for the session by index - there are a handful.</summary>
    public byte[]? OverlayImage(int index) {
        return index <= 0
            ? null
            : _overlays.GetOrAdd(index, i => {
                using Bitmap? badge = LoadOverlayBitmap(i);
                if (badge is null) {
                    return null;
                }

                using var png = new MemoryStream();
                badge.Save(png, ImageFormat.Png);

                return png.ToArray();
            });
    }


    /// <summary>
    /// Puts an icon in the cache along with the reading of the file it was
    /// made from. The stamp is read outside the lock: it is a stat call,
    /// and this only ever runs on a background thread after work that cost
    /// far more than one.
    /// </summary>
    private void Remember(string key, byte[] bytes, bool perPath, string path) {
        var stamp = perPath ? ReadStamp(path) : default;

        lock (_lock) {
            Store(key, bytes, perPath, path);
            if (stamp.IsKnown) {
                _stamps[path] = stamp;
            }
        }
    }


    /// <summary>
    /// The file as it is on disk right now, or the unknown stamp when there
    /// is nothing on disk behind the path — a shell sentinel, an entry inside
    /// an archive, something deleted between the load and this call.
    ///
    /// <para>
    /// A folder is stamped too, by its last-write time and no length - the
    /// reading its listing row carries. Its picture shows what it holds
    /// (<see cref="FolderPictures"/>), and a file added, removed or renamed in it moves that
    /// time; without a stamp a folder drawn empty stayed empty for the
    /// session once files were copied into it (2026-11-06).
    /// </para>
    /// </summary>
    private static FileStamp ReadStamp(string path) {
        try {
            var info = new FileInfo(path);
            if (info.Exists) {
                return FileStamp.Of(info.LastWriteTimeUtc, info.Length);
            }

            var folder = new DirectoryInfo(path);

            return folder.Exists ? FileStamp.Of(folder.LastWriteTimeUtc, null) : default;
        } catch {
            return default;
        }
    }


    /// <summary>
    /// Caller holds the lock. Evicts oldest-first once the thumbnail budget
    /// is spent. Only per-path entries count against it: the ones keyed by
    /// extension are bounded by how many file types exist on the machine and
    /// cost a few kilobytes each.
    /// </summary>
    private void Store(string key, byte[] bytes, bool perPath, string path = "") {
        bool isNew = !_cache.ContainsKey(key);
        _cache[key] = bytes;
        if (!perPath || !isNew) {
            return;
        }

        _thumbnailOrder.Enqueue((key, path));
        TrimMemory();
    }


    /// <summary>Caller holds the lock.</summary>
    private void TrimMemory() {
        while (_thumbnailOrder.Count > _memoryBudget) {
            var (key, path) = _thumbnailOrder.Dequeue();
            _cache.Remove(key);
            // The stamp goes with the entry rather than being reference
            // counted across the two sizes one file can occupy: an evicted
            // picture is re-read anyway, and the disk tier keys on the
            // stamp itself, so the worst case is one staleness check that
            // no longer has anything to compare.
            if (path.Length > 0) {
                _stamps.Remove(path);
            }
        }
    }


    /// <summary>
    /// Where this request lands in the cache, and whether that slot belongs
    /// to this one file (a thumbnail) or is shared by every file of its type
    /// (an icon). The second half is what the memory budget is counted on.
    /// </summary>
    private static (string Key, bool PerPath) BuildCacheKey(string path, IconSize size, bool isFolder, FolderLook look) {
        // Shell-namespace sentinels (shell:RecycleBinFolder, …) have no real
        // filesystem behind them; key by the full URI lowered so different
        // sentinels stay distinct but caching still works.
        if (IsShellNamespacePath(path)) {
            return ($"shell|{path.ToLowerInvariant()}|{size}", true);
        }

        // The same shape a real folder uses, so TryGetCachedIcon's
        // "look under both keys" probe finds a folder inside an archive
        // without being told anything new.
        if (isFolder) {
            return (FolderKey(path, size, look), true);
        }

        return BuildFileCacheKey(path, size);
    }

    /// <summary>
    /// A folder's key: its path and size, and at the two thumbnail steps the
    /// look - the gallery's face and the cascade are two pictures of one
    /// folder.
    /// </summary>
    private static string FolderKey(string path, IconSize size, FolderLook look) {
        return size is IconSize.Medium or IconSize.Large ? $"dir|{path}|{size}{look.KeySuffix}" : $"dir|{path}|{size}";
    }

    /// <summary>
    /// Whether this picture of a file is the one it keeps, worth the disk:
    /// not the type's icon drawn for want of a Store extension - installed,
    /// it would go on being found there. A RAW is drawn from its own JPEG,
    /// extension or not; a shortcut from its target, so the target's codec
    /// decides (review 2026-10-15). Nor the stand-in for a PDF page that
    /// came out blank: the next process draws the page.
    /// </summary>
    private static bool KeepsPicture(string path) {
        string drawn = ExistingLinkTarget(path) ?? path;

        return (ImageFormats.IsRaw(drawn) || !LacksCodec(drawn)) && !_blankPages.ContainsKey(drawn);
    }

    /// <summary>
    /// Is this path a folder <em>inside an archive</em>? Nothing on disk can
    /// answer, so the shell is asked — which is why this is background-only
    /// work and why the question is put once per icon, in
    /// <see cref="GetIcon"/>. Everywhere else the path is not in an archive
    /// and the call is a string test that returns false immediately.
    /// </summary>
    private static bool IsArchiveFolder(string path) {
        return Archives.Inside(path)
            && ServiceLocator.TryGet<IShellNamespace>() is { } shell
            && shell.CanNavigate(path);
    }

    /// <summary>
    /// Is this path a folder on a phone or a camera - the device and its
    /// storages included? Answered from the listing the row came from;
    /// a path never listed is looked up on the device, which is why this
    /// too is background work.
    /// </summary>
    private static bool IsDeviceFolder(string path) {
        return DevicePath.Parse(path) is { } device
            && (device.InStorage.Count == 0
                || ServiceLocator.TryGet<IDeviceContent>()?.GetEntry(path) is { Kind: EntryKind.Directory });
    }


    /// <summary>
    /// The key a <em>file</em> at this path uses. Split out of
    /// <see cref="BuildCacheKey"/> so the cache can be asked without the
    /// <c>Directory.Exists</c> probe — see <see cref="TryGetCachedIcon"/>.
    /// </summary>
    private static (string Key, bool PerPath) BuildFileCacheKey(string path, IconSize size) {
        string ext = Path.GetExtension(path);

        // Shortcuts (.lnk) get a unique composite per file → cache per path.
        if (ext.Equals(".lnk", StringComparison.OrdinalIgnoreCase)) {
            return ($"lnk|{path}|{size}", true);
        }
        if (_ownIconExtensions.Contains(ext)) {
            return ($"own|{path}|{size}", true);
        }

        // A book drawn from its own cover is that one book's picture, so it
        // cannot share the per-extension slot the other .fb2 files use. The
        // two small sizes are left out: a cover shrunk to 16 px is a smudge,
        // and the registered icon says "book" more clearly there.
        if (size is IconSize.Medium or IconSize.Large && HasOwnCover(path)) {
            return ($"book|{path}|{size}", true);
        }

        // Large = jumbo path with thumbnails → unique per file.
        if (size == IconSize.Large) {
            return ($"thumb|{path}", true);
        }

        // Medium is a thumbnail only for the files that have one; the rest
        // fall back to the shared per-extension icon, exactly as Normal does.
        // A picture inside an archive has one of its own.
        if (size == IconSize.Medium && (IsThumbnailable(path) || ArchiveThumbnail.Supports(path) || DeviceThumbnail.Supports(path))) {
            return ($"thumb96|{path}", true);
        }

        if (string.IsNullOrEmpty(ext)) {
            return ($"file|noext|{size}", false);
        }

        return ($"ext|{ext.ToLowerInvariant()}|{size}", false);
    }

    /// <summary>
    /// Drops what is held in memory about one path: every shape of key it
    /// could have been stored under, at every size, plus the stamp. The
    /// caller knows a file changed, not which size of it was ever asked
    /// for — and a probe of the disk to tell a folder from a file is
    /// exactly what must not happen here. Dropping a key that was never
    /// there costs a dictionary miss.
    /// </summary>
    private void ForgetCached(string path) {
        lock (_lock) {
            foreach (var size in _sizes) {
                foreach (string key in KeysFor(path, size)) {
                    _cache.Remove(key);
                    _missing.Remove(key);
                }
            }
            _stamps.Remove(path);
        }
    }


    /// <summary>
    /// Every per-path key one path can occupy at one size. Listed rather
    /// than computed, and deliberately without the conditions
    /// <see cref="BuildFileCacheKey"/> applies: those ask the disk (does
    /// this book have a cover?), and the answer for a file that just
    /// changed is not the answer that was true when it was cached. Keys
    /// shared by a whole file type ("ext|…") are left alone - the file
    /// changing says nothing about its type's icon.
    /// </summary>
    private static IEnumerable<string> KeysFor(string path, IconSize size) {
        yield return $"shell|{path.ToLowerInvariant()}|{size}";
        yield return $"dir|{path}|{size}";
        if (size is IconSize.Medium or IconSize.Large) {
            foreach (string look in _folderLooks) {
                yield return $"dir|{path}|{size}{look}";
            }
        }
        yield return $"lnk|{path}|{size}";
        yield return $"own|{path}|{size}";
        yield return $"book|{path}|{size}";
        if (size == IconSize.Large) {
            yield return $"thumb|{path}";
        }
        if (size == IconSize.Medium) {
            yield return $"thumb96|{path}";
        }
    }

    private static byte[]? LoadIcon(string path, IconSize size, bool isFolder, int thumbSide, CancellationToken cancel) {
        // shell:RecycleBinFolder and similar sentinels can't go through
        // SHGetFileInfo by path — those calls just fail because there's
        // no file. Route them through PIDL-based icon lookup instead.
        if (IsShellNamespacePath(path)) {
            return LoadShellNamespaceIcon(path, size);
        }

        // A phone or a camera: not on disk either - see LoadDeviceIcon.
        if (DevicePath.Parse(path) is { } device) {
            return LoadDeviceIcon(path, device, size, isFolder, thumbSide);
        }

        // A folder inside an archive is not on disk, so SHGetFileInfo has
        // to be *told* it is a folder: left to the default it draws the
        // blank "unknown file" page for every one of them. Thumbnails do
        // not apply in there either (see IsThumbnailable), so both large
        // tiers take the icon branch.
        if (isFolder && Archives.Inside(path)) {
            return size == IconSize.Large
                ? JumboToPng(LoadIconBitmapJumbo(path, FILE_ATTRIBUTE_DIRECTORY))
                    ?? LoadShellIcon(path, IconSize.Normal, FILE_ATTRIBUTE_DIRECTORY)
                : LoadShellIcon(path, size, FILE_ATTRIBUTE_DIRECTORY);
        }

        if (LinksToForeignHost(path)) {
            return LoadForeignLinkIcon(path, size);
        }

        return size switch {
            IconSize.Large => LoadJumboImage(path, thumbSide, cancel),
            IconSize.Medium => LoadMediumImage(path, cancel),
            _ => LoadShellIcon(path, size),
        };
    }

    /// <summary>
    /// A shortcut whose target is on another host of the network (audit
    /// 2026-11-18, V3): a list does not go out to what a file refers to,
    /// and the shell asked about the file itself - its icon, its picture -
    /// would look at the target, or at an icon kept there.
    /// </summary>
    private static bool LinksToForeignHost(string path) {
        return path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)
            && ResolveShortcut(path) is { } target
            && NetworkPath.IsForeign(target, path, ServiceLocator.Get<IVolumeInfoProvider>().KindOf);
    }

    /// <summary>The shortcut type's own icon with the arrow, by the name alone (<c>SHGFI_USEFILEATTRIBUTES</c>), no image factory.</summary>
    private static byte[]? LoadForeignLinkIcon(string path, IconSize size) {
        if (size != IconSize.Large) {
            return LoadShellIcon(path, size == IconSize.Small ? IconSize.Small : IconSize.Normal, byType: true);
        }

        var plate = LoadIconBitmapJumbo(path, byType: true);
        if (plate is null) {
            return LoadShellIcon(path, IconSize.Normal, byType: true);
        }
        using (Bitmap? arrow = LoadOverlayBitmap(1)) {
            if (arrow is not null) {
                CompositeOverlay(plate, arrow);
            }
        }

        return JumboToPng(plate);
    }

    /// <summary>
    /// A place on a phone or a camera (PLAN Y4b). The device and its storages
    /// are the shell's own pictures - a phone, a camera, a card - asked by
    /// the shell's name for them; a folder is told it is one, as inside an
    /// archive; a file is its type's icon, or its picture off the device
    /// (<see cref="DeviceThumbnail"/>) in the two thumbnail tiers.
    /// </summary>
    private static byte[]? LoadDeviceIcon(string path, DevicePath device, IconSize size, bool isFolder, int thumbSide) {
        if (device.InStorage.Count == 0) {
            string? shellPath = ServiceLocator.TryGet<IDeviceContent>() is DeviceFolders devices ? devices.ShellPathOf(path) : null;
            // A tile as big as a drive's: the jumbo picture, like theirs.
            if (size == IconSize.Large) {
                return (shellPath is null ? null : JumboToPng(LoadViaParse(shellPath, SHIL_JUMBO)))
                    ?? JumboToPng(LoadIconBitmapJumbo(path, FILE_ATTRIBUTE_DIRECTORY))
                    ?? LoadShellIcon(path, IconSize.Normal, FILE_ATTRIBUTE_DIRECTORY);
            }

            var small = size == IconSize.Small ? IconSize.Small : IconSize.Normal;

            return (shellPath is null ? null
                    : TryLoadIconViaParseDisplayName(shellPath, small)
                        ?? JumboToPng(LoadViaParse(shellPath, small == IconSize.Small ? SHIL_SMALL : SHIL_LARGE)))
                ?? LoadShellIcon(path, small, FILE_ATTRIBUTE_DIRECTORY);
        }

        if (isFolder) {
            return size == IconSize.Large
                ? JumboToPng(LoadIconBitmapJumbo(path, FILE_ATTRIBUTE_DIRECTORY))
                    ?? LoadShellIcon(path, IconSize.Normal, FILE_ATTRIBUTE_DIRECTORY)
                : LoadShellIcon(path, size, FILE_ATTRIBUTE_DIRECTORY);
        }

        return size switch {
            IconSize.Large => DeviceThumbnail.Render(path, thumbSide)
                ?? JumboToPng(LoadIconBitmapJumbo(path))
                ?? LoadShellIcon(path, IconSize.Normal),
            IconSize.Medium => DeviceThumbnail.Render(path, MediumSize) ?? LoadShellIcon(path, IconSize.Normal),
            _ => LoadShellIcon(path, size),
        };
    }

    /// <summary>PNG bytes of a bitmap - a jumbo one, mostly - disposing it. Null in, null out.</summary>
    private static byte[]? JumboToPng(Bitmap? bitmap) {
        if (bitmap is null) {
            return null;
        }

        try {
            using var ms = new MemoryStream();
            bitmap.Save(ms, ImageFormat.Png);

            return ms.ToArray();
        } finally {
            bitmap.Dispose();
        }
    }


    /// <summary>
    /// The tile-sized thumbnail: real content for anything the shell can
    /// preview, the plain registered icon for everything else.
    ///
    /// <para>
    /// The same split as <see cref="LoadJumboImage"/>, and for the same
    /// reason — asking <c>IShellItemImageFactory</c> about a file with no
    /// thumbnail provider writes an icon into the system's shared
    /// <c>thumbcache</c>, which Explorer then reads back. Files outside
    /// <see cref="IsThumbnailable"/> keep the cheap
    /// <c>SHGetFileInfo</c> path, which is also what makes a folder of
    /// source code scroll at the speed it did before thumbnails existed.
    /// </para>
    ///
    /// <para>
    /// Overlays (the shortcut arrow) are not composed here: at this size the
    /// only files that reach the thumbnail branch are pictures and folders,
    /// and <c>.lnk</c> goes down the icon branch, where the shell bakes the
    /// arrow in itself.
    /// </para>
    /// </summary>
    private static byte[]? LoadMediumImage(string path, CancellationToken cancel) {
        // A picture inside an archive: unpacked and drawn; the
        // icon below when it cannot be.
        if (ArchiveThumbnail.Supports(path)) {
            return Own(path, () => ArchiveThumbnail.Render(path, MediumSize)) ?? LoadShellIcon(path, IconSize.Normal);
        }
        if (Own(path, () => TryRenderBookCover(path, MediumSize, cancel)) is { } cover) {
            return cover;
        }

        // A shortcut shows its target's picture, the way Explorer does —
        // a folder of shortcuts to photographs is otherwise a folder of
        // identical arrows. A shortcut to a book gets the book's cover:
        // the cover branch above looked at the .lnk itself and found none
        // there, so the target has to be asked in its place.
        string? linkTarget = ExistingLinkTarget(path);
        if (linkTarget is not null && Own(path, () => TryRenderLinkedCover(linkTarget, path, MediumSize, cancel)) is { } linkedCover) {
            return linkedCover;
        }

        string? thumbTarget = linkTarget is not null && IsThumbnailable(linkTarget) ? linkTarget : null;
        string source = thumbTarget ?? path;
        if (!IsThumbnailable(source)) {
            return LoadShellIcon(path, IconSize.Normal);
        }

        // Same RAW shortcut as the jumbo tier, for the same reason — the
        // tile view of a folder of photographs is the other place where
        // the shell's per-file cost is felt.
        if (thumbTarget is null && Own(path, () => RawThumbnail.Render(path, MediumSize)) is { } rawThumb) {
            return rawThumb;
        }
        if (thumbTarget is null && Own(path, () => TgaThumbnail.Render(path, MediumSize)) is { } tgaThumb) {
            return tgaThumb;
        }
        if (thumbTarget is null && Own(path, () => PsdThumbnail.Render(path, MediumSize)) is { } psdThumb) {
            return psdThumb;
        }

        using Bitmap? bmp = NoShellPicture(source) ? null : LoadShellBitmap(source, MediumSize);
        if (bmp is null) {
            return LoadShellIcon(path, IconSize.Normal);
        }

        // The shell bakes the arrow into the icons it hands out, but not
        // into a thumbnail it was asked for by a different path — so when
        // the picture came from the target, the badge is ours to draw.
        if (thumbTarget is not null) {
            DrawLinkOverlay(bmp, path);
        }

        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);

        return ms.ToArray();
    }


    /// <summary>
    /// Where a shortcut points, when <paramref name="path"/> is a
    /// <c>.lnk</c> and the target is a file that still exists. Null in
    /// every other case, which means "draw this file the ordinary way".
    /// Whether the target's picture is worth borrowing - a thumbnail of
    /// its own, or a cover - is the caller's question.
    /// </summary>
    private static string? ExistingLinkTarget(string path) {
        if (!path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) {
            return null;
        }

        string? target = ResolveShortcut(path);

        // Not even looked for on another host of the network (audit 2026-11-18, V3).
        return target is not null
            && !NetworkPath.IsForeign(target, path, ServiceLocator.Get<IVolumeInfoProvider>().KindOf)
            && File.Exists(target)
            ? target
            : null;
    }

    /// <summary>
    /// The cover of the book (PDF, track) a shortcut points at, with the
    /// shortcut arrow on it, or null when the target draws no cover of
    /// its own. The arrow is drawn here for the same reason it is drawn
    /// on a borrowed thumbnail: the plate came from the target, and
    /// nothing in it says "shortcut".
    /// </summary>
    private static byte[]? TryRenderLinkedCover(string target, string linkPath, int side, CancellationToken cancel) {
        using Bitmap? plate = RenderCoverPlate(target, side, cancel);
        if (plate is null) {
            return null;
        }

        DrawLinkOverlay(plate, linkPath);
        using var png = new MemoryStream();
        plate.Save(png, ImageFormat.Png);

        return png.ToArray();
    }

    private static string? ResolveShortcut(string path) {
        try {
            string? target = ServiceLocator.Get<IShortcutService>().Resolve(path);

            return string.IsNullOrEmpty(target) ? null : target;
        } catch {
            // A .lnk pointing at a shell namespace, or a malformed one.
            return null;
        }
    }

    /// <summary>Composites the shortcut badge for <paramref name="linkPath"/> onto a bitmap.</summary>
    private static void DrawLinkOverlay(Bitmap canvas, string linkPath) {
        int overlayIndex = GetOverlayIndex(linkPath);
        if (overlayIndex == 0) {
            // Same safety net as the jumbo path: some builds skip overlay
            // computation, and a shortcut with no arrow is a lie.
            overlayIndex = 1;
        }

        using Bitmap? overlay = LoadOverlayBitmap(overlayIndex);
        if (overlay is not null) {
            CompositeOverlay(canvas, overlay);
        }
    }


    // ------------------------------------------------------------------
    // Book covers.
    // ------------------------------------------------------------------

    /// <summary>
    /// Whether this file's tile is drawn from its own cover rather than
    /// from the shell. Books carry one inside them; a PDF's first page
    /// stands in for one; documents and packages keep a picture of
    /// themselves (<see cref="EmbeddedThumbnail"/>); a model is drawn, a
    /// font sets a page of its letters (<see cref="FontThumbnail"/>), a
    /// text file a page of its words as bars (<see cref="TextThumbnail"/>).
    /// </summary>
    private static bool HasOwnCover(string path) {
        return BookCover.Supports(path) || PdfPageImage.Supports(path) || AudioCover.Supports(path)
            || EmbeddedThumbnail.Supports(path) || ModelThumbnail.Supports(path) || FontThumbnail.Supports(path)
            || TextThumbnail.Supports(path);
    }

    /// <summary>
    /// The file's own cover, drawn as a plate on the tile, or null when it
    /// has none — the caller then falls back to whatever the shell offers.
    ///
    /// <para>
    /// Three sources, one plate: a book carries a cover, a PDF's first page
    /// stands in for one, and a track has the album art in its tag or in a
    /// picture beside it. The shell answers for none of these the way we
    /// want — it does not read FLAC art at all, and it never looks beside
    /// the file.
    /// </para>
    /// </summary>
    private static byte[]? TryRenderBookCover(string path, int side, CancellationToken cancel) {
        // A model is not a book: drawn on transparency, no plate.
        if (ModelThumbnail.Supports(path)) {
            using (PerfLog.Measure("bg.model")) {
                return ModelThumbnail.Render(path, side);
            }
        }

        using Bitmap? plate = RenderCoverPlate(path, side, cancel);
        if (plate is null) {
            return null;
        }

        using var png = new MemoryStream();
        plate.Save(png, ImageFormat.Png);

        return png.ToArray();
    }

    /// <summary>
    /// The framed cover as a bitmap the caller owns - encoded as it is
    /// for the file's own tile, or with a shortcut arrow drawn on first.
    /// </summary>
    private static Bitmap? RenderCoverPlate(string path, int side, CancellationToken cancel) {
        if (!HasOwnCover(path)) {
            return null;
        }

        // A text file's sheet is drawn at the size the frame lays it at,
        // as a track's page is: no picture to decode, nothing to shrink.
        if (TextThumbnail.Supports(path)) {
            Bitmap? sheet;
            using (PerfLog.Measure("bg.text-sheet")) {
                sheet = TextThumbnail.Render(path, side - CoverMargin(side) * 2);
            }
            using (sheet) {
                return sheet is null ? null : RenderFramedCover(sheet, side, out _);
            }
        }

        byte[]? bytes;
        using (PerfLog.Measure("bg.book-cover")) {
            bytes = PdfPageImage.Supports(path) ? PdfPageImage.RenderFirstPage(path, side)
                : FontThumbnail.Supports(path) ? FontThumbnail.Render(path, side)
                : AudioCover.Supports(path) ? AudioCover.Read(path)
                : EmbeddedThumbnail.Supports(path) ? EmbeddedThumbnail.TryRead(path)
                : BookCover.TryRead(path);
        }

        // A track wears its shape too (decision 2026-10-27): a band over
        // the cover, or a page of its own when it has none.
        Waveform? shape = null;
        if (AudioCover.Supports(path)) {
            using (PerfLog.Measure("bg.track-shape")) {
                shape = WaveformThumbnail.Shape(path, cancel);
            }
        }
        if (bytes is null) {
            return shape is null ? null : RenderShapePage(shape, path, side);
        }

        try {
            using var buffer = new MemoryStream(bytes);
            using var cover = new Bitmap(buffer);

            // A page that reads as blank paper is a render that failed
            // without saying so. Late in a long session Windows.Data.Pdf drew
            // scanned books (JPEG 2000 under a JBIG2 mask) as blank paper,
            // while a fresh process drew the same files right (2026-10-08).
            // Taken as the cover, the blank went to the disk cache and
            // outlived the session. On 2026-10-19 the blank was not one
            // flat colour and passed a test for one: the test is now what
            // the plate shows - the page laid on white.
            if (PdfPageImage.Supports(path) && IsBlankPage(cover)) {
                IconLog($"PDF page rendered blank - {path}");
                _blankPages.TryAdd(path, 0);

                return null;
            }

            if (shape is null) {
                return RenderFramedCover(cover, side, out _);
            }

            // A track's band and the list's play button over it are placed
            // on a square page (SoundTile); a cover of another shape was laid
            // smaller and the button missed its mark - so its middle square.
            using var square = cover.Width == cover.Height ? null : MiddleSquare(cover);
            var plate = RenderFramedCover(square ?? cover, side, out var placed);
            WaveformThumbnail.DrawBand(plate, placed, shape);

            return plate;
        } catch (Exception ex) when (ex is ArgumentException or OutOfMemoryException) {
            // GDI+ throws both of these for "these bytes are not an image
            // I know" - a cover in a format without a codec, or a truncated
            // one.
            return shape is null ? null : RenderShapePage(shape, path, side);
        }
    }

    /// <summary>A track without cover art: its shape on a page, framed as a cover - drawn at the size the frame lays it at.</summary>
    private static Bitmap RenderShapePage(Waveform shape, string path, int side) {
        int? rate = AudioTags.Read(path)?.SampleRate;
        using var page = WaveformThumbnail.RenderPage(shape, rate, side - CoverMargin(side) * 2);

        return RenderFramedCover(page, side, out _);
    }

    /// <summary>The middle square of a picture that is not one.</summary>
    private static Bitmap MiddleSquare(Image picture) {
        int side = Math.Min(picture.Width, picture.Height);
        var square = new Bitmap(side, side, PixelFormat.Format32bppArgb);
        using var g = Graphics.FromImage(square);
        g.DrawImage(picture, new Rectangle(0, 0, side, side),
            new Rectangle((picture.Width - side) / 2, (picture.Height - side) / 2, side, side), GraphicsUnit.Pixel);

        return square;
    }

    /// <summary>The empty edge around a cover on its tile - <see cref="SoundTile.EdgeShare"/>, which places the list's play button, says the same.</summary>
    private static int CoverMargin(int side) {
        return Math.Max(2, side / 12);
    }

    /// <summary>
    /// Fits <paramref name="cover"/> into a square canvas as a book plate:
    /// centred, white-backed, thin border, a soft shadow down and to the
    /// right. The frame is what makes a tile read as a book rather than as
    /// a picture that happens to be portrait — and the white backing keeps
    /// a cover with transparency from dissolving into the tile.
    /// </summary>
    private static Bitmap RenderFramedCover(Image cover, int side, out Rectangle placed) {
        var canvas = new Bitmap(side, side, PixelFormat.Format32bppArgb);

        using var g = Graphics.FromImage(canvas);
        g.Clear(Color.Transparent);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.PixelOffsetMode = PixelOffsetMode.HighQuality;

        int margin = CoverMargin(side);
        double scale = Math.Min(
            (double)(side - margin * 2) / cover.Width,
            (double)(side - margin * 2) / cover.Height);
        int w = Math.Max(1, (int)Math.Round(cover.Width * scale));
        int h = Math.Max(1, (int)Math.Round(cover.Height * scale));
        int x = (side - w) / 2;
        int y = (side - h) / 2;

        // Shadow: a few offset rectangles rather than a blur, because at
        // 96 px the difference is invisible and a blur is a filter pass per
        // file in the listing.
        int depth = Math.Max(1, side / 32);
        using (var shadow = new SolidBrush(Color.FromArgb(20, 0, 0, 0))) {
            for (int i = depth; i >= 1; i--) {
                g.FillRectangle(shadow, x + i, y + i, w, h);
            }
        }

        g.FillRectangle(Brushes.White, x, y, w, h);
        g.DrawImage(cover, new Rectangle(x, y, w, h));

        using var border = new Pen(Color.FromArgb(140, 0, 0, 0));
        g.DrawRectangle(border, x, y, w - 1, h - 1);
        placed = new Rectangle(x, y, w, h);

        return canvas;
    }

    /// <summary>
    /// Whether a rendered page reads as an empty sheet: laid on white, as
    /// the plate lays it, hardly a pixel stands out from the paper - the
    /// colour of its corner. Transparent and white are the same paper there,
    /// and so is one flat colour. False when it cannot be locked.
    /// </summary>
    private static bool IsBlankPage(Bitmap bmp) {
        BitmapData data;
        try {
            data = bmp.LockBits(
                new Rectangle(0, 0, bmp.Width, bmp.Height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
        } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) {
            return false;
        }

        try {
            // A row at a time, as in DrawnExtent.
            var row = new int[data.Width];
            long allowed = (long)data.Width * data.Height / BlankShare;
            long standing = 0;
            int paper = 0;
            for (int y = 0; y < data.Height; y++) {
                Marshal.Copy(data.Scan0 + (y * data.Stride), row, 0, row.Length);
                if (y == 0) {
                    paper = OnWhite(row[0]);
                }
                foreach (int pixel in row) {
                    if (StandsOut(OnWhite(pixel), paper) && ++standing > allowed) {
                        return false;
                    }
                }
            }

            return true;
        } finally {
            bmp.UnlockBits(data);
        }
    }

    /// <summary>A 32bppArgb pixel laid on white, as 0xRRGGBB.</summary>
    private static int OnWhite(int argb) {
        int alpha = (argb >> 24) & 0xFF;
        int rgb = 0;
        for (int shift = 0; shift <= 16; shift += 8) {
            int channel = (argb >> shift) & 0xFF;
            rgb |= ((channel * alpha + 255 * (255 - alpha)) / 255) << shift;
        }

        return rgb;
    }

    /// <summary>Whether two 0xRRGGBB colours are further apart than <see cref="BlankTolerance"/> in any channel.</summary>
    private static bool StandsOut(int rgb, int paper) {
        for (int shift = 0; shift <= 16; shift += 8) {
            if (Math.Abs(((rgb >> shift) & 0xFF) - ((paper >> shift) & 0xFF)) > BlankTolerance) {
                return true;
            }
        }

        return false;
    }

    private static bool IsShellNamespacePath(string path) {
        return path.StartsWith("shell:", StringComparison.OrdinalIgnoreCase);
    }


    // ------------------------------------------------------------------
    // Shell-namespace icons (Recycle Bin etc.) — PIDL-driven SHGetFileInfo.
    // ------------------------------------------------------------------
    //
    // shell:RecycleBinFolder is not a filesystem path, so SHGetFileInfo
    // with the URI as pszPath returns nothing. The Windows-documented
    // pattern for "icon of a known folder" is:
    //   1. Resolve the shell URI / FOLDERID → ITEMIDLIST (PIDL).
    //   2. Pass the PIDL to SHGetFileInfo with SHGFI_PIDL.
    //   3. Free the PIDL with ILFree.
    //
    // We try two PIDL-acquisition paths in order:
    //   • SHParseDisplayName — parses the "shell:" URI string directly;
    //     it's what Explorer uses when the user types into the address
    //     bar. Most likely to work for arbitrary shell URIs (Libraries,
    //     OneDrive, Quick access, …) if we add them later.
    //   • SHGetKnownFolderIDList — looks up the GUID. Equivalent result
    //     on healthy systems but a different code path inside shell32.
    //
    // Both fail-paths are logged through IconLog so a user reporting
    // "no icon" can capture the actual HRESULT in the session log.
    //
    // For Large size we fall back to the regular icon; jumbo-size
    // composition for the Recycle Bin would need a different IShellItem
    // path and isn't worth the bytes for v1 (the bookmark tree only
    // asks for Small).

    private static byte[]? LoadShellNamespaceIcon(string path, IconSize size) {
        if (!IsRecycleBinPath(path)) {
            return null;
        }

        byte[]? bytes = TryLoadIconViaParseDisplayName(path, size);
        if (bytes is not null) {
            return bytes;
        }
        return TryLoadIconViaKnownFolder(size);
    }

    private static byte[]? TryLoadIconViaParseDisplayName(string shellPath, IconSize size) {
        IntPtr pidl = IntPtr.Zero;
        try {
            int hr;
            try {
                hr = SHParseDisplayName(shellPath, IntPtr.Zero, out pidl, 0, out _);
            } catch (Exception ex) {
                IconLog($"recycle-icon: SHParseDisplayName threw: {ex.Message}");
                return null;
            }
            if (hr != 0 || pidl == IntPtr.Zero) {
                IconLog($"recycle-icon: SHParseDisplayName hr=0x{hr:X8} pidl={pidl}");
                return null;
            }
            return IconFromPidl(pidl, size, "parse");
        } finally {
            if (pidl != IntPtr.Zero) {
                ILFree(pidl);
            }
        }
    }

    private static byte[]? TryLoadIconViaKnownFolder(IconSize size) {
        IntPtr pidl = IntPtr.Zero;
        try {
            int hr;
            try {
                hr = SHGetKnownFolderIDList(_folderIdRecycleBin, 0, IntPtr.Zero, out pidl);
            } catch (Exception ex) {
                IconLog($"recycle-icon: SHGetKnownFolderIDList threw: {ex.Message}");
                return null;
            }
            if (hr != 0 || pidl == IntPtr.Zero) {
                IconLog($"recycle-icon: SHGetKnownFolderIDList hr=0x{hr:X8} pidl={pidl}");
                return null;
            }
            return IconFromPidl(pidl, size, "kfid");
        } finally {
            if (pidl != IntPtr.Zero) {
                ILFree(pidl);
            }
        }
    }

    private static byte[]? IconFromPidl(IntPtr pidl, IconSize size, string trace) {
        uint flags = SHGFI_PIDL | SHGFI_ICON |
            (size == IconSize.Small ? SHGFI_SMALLICON : SHGFI_LARGEICON);

        var info = new SHFILEINFO();
        IntPtr result;
        try {
            result = SHGetFileInfoPidl(
                pidl, 0, ref info,
                (uint)Marshal.SizeOf<SHFILEINFO>(),
                flags);
        } catch (Exception ex) {
            IconLog($"recycle-icon: SHGetFileInfoPidl ({trace}) threw: {ex.Message}");
            return null;
        }

        if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) {
            IconLog($"recycle-icon: SHGetFileInfoPidl ({trace}) result={result} hIcon={info.hIcon}");
            return null;
        }

        try {
            byte[]? bytes = HIconToPng(info.hIcon);
            IconLog($"recycle-icon: ({trace}) OK, bytes={bytes?.Length ?? 0}");
            return bytes;
        } finally {
            DestroyIcon(info.hIcon);
        }
    }

    private static bool IsRecycleBinPath(string path) {
        return string.Equals(path, "shell:RecycleBinFolder", StringComparison.OrdinalIgnoreCase);
    }

    // FOLDERID_RecycleBinFolder — {B7534046-3ECB-4C18-BE4E-64FD61466250}
    private static readonly Guid _folderIdRecycleBin = new("B7534046-3ECB-4C18-BE4E-64FD61466250");


    // ------------------------------------------------------------------
    // Small / Normal — straight SHGetFileInfo.
    // ------------------------------------------------------------------

    /// <summary>
    /// Serialises <see cref="SHGetFileInfo"/>. The workers ask for several
    /// icons at once, and under that concurrency the call intermittently
    /// returns nothing for folders whose icon comes from a handler
    /// (desktop.ini custom icons, known folders) — which row failed varied
    /// run to run. One call at a time is cheap at these sizes and made the
    /// failures stop; the thumbnail tiers go through COM interfaces of
    /// their own and are not funneled through this.
    /// </summary>
    private static readonly Lock _shellIconLock = new();


    /// <param name="byType">The type's icon by the name alone, whatever is on disk - the file is not opened.</param>
    private static byte[]? LoadShellIcon(string path, IconSize size, uint attributes = FILE_ATTRIBUTE_NORMAL, bool byType = false) {
        uint flags = SHGFI_ICON | (size == IconSize.Small ? SHGFI_SMALLICON : SHGFI_LARGEICON);

        if (byType || !(File.Exists(path) || System.IO.Directory.Exists(path))) {
            flags |= SHGFI_USEFILEATTRIBUTES;
        }

        if (path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase)) {
            flags |= SHGFI_LINKOVERLAY;
        }

        var info = new SHFILEINFO();
        IntPtr result;
        lock (_shellIconLock) {
            result = SHGetFileInfo(
                path,
                attributes,
                ref info,
                (uint)Marshal.SizeOf<SHFILEINFO>(),
                flags);
        }

        if (result == IntPtr.Zero || info.hIcon == IntPtr.Zero) {
            return null;
        }

        try {
            return HIconToPng(info.hIcon);
        } finally {
            DestroyIcon(info.hIcon);
        }
    }


    // ------------------------------------------------------------------
    // Large — IShellItemImageFactory + manual overlay composition.
    // ------------------------------------------------------------------

    /// <param name="side">Pixels of a thumbnail - of a picture, a cover, a page; the icon of a file without one stays 256 (the shell's jumbo list).</param>
    private static byte[]? LoadJumboImage(string path, int side, CancellationToken cancel) {
        // Routing: files with a real thumbnail provider (images, videos, PDFs,
        // folders with content peek) go through IShellItemImageFactory so we
        // get true thumbnails. Everything else — text, code, .exe, .lnk — uses
        // the older SHGetFileInfo + SHIL_JUMBO icon-list path, which extracts
        // the registered icon directly from the file's resource without
        // touching the system thumbnail cache (thumbcache_256.db).
        //
        // Why this matters: IShellItemImageFactory.GetImage *does* write to
        // thumbcache_256.db even when shell falls back to an icon for files
        // without a thumbnail provider. That cache entry persists, and Win11
        // Explorer reads from the same cache for its own large-icons view —
        // so a sub-optimal write from us could later make Explorer's display
        // of the same file look blurrier than before Wander ran. Splitting
        // the paths keeps icon-only writes out of the shared cache.
        //
        // A picture inside an archive is unpacked and drawn; when
        // it cannot be, the icon path below takes it as any other entry.
        if (ArchiveThumbnail.Supports(path) && Own(path, () => ArchiveThumbnail.Render(path, side)) is { } entry) {
            return entry;
        }
        if (Own(path, () => TryRenderBookCover(path, side, cancel)) is { } cover) {
            return cover;
        }

        // A shortcut is drawn from its target's thumbnail when the target
        // has one; the arrow is composited below either way. A shortcut to
        // a book gets the book's cover, arrow included - the cover branch
        // above only knows the .lnk itself.
        string? linkTarget = ExistingLinkTarget(path);
        if (linkTarget is not null && Own(path, () => TryRenderLinkedCover(linkTarget, path, side, cancel)) is { } linkedCover) {
            return linkedCover;
        }

        string? thumbTarget = linkTarget is not null && IsThumbnailable(linkTarget) ? linkTarget : null;
        string source = thumbTarget ?? path;

        // RAW containers carry a display JPEG, and pulling it out beats
        // asking the shell by more than an order of magnitude — see
        // RawThumbnail. Only for the file itself: a .lnk pointing at a RAW
        // still needs its arrow composited, and that happens below on a
        // Bitmap this path never produces. Overlays on the RAW itself are
        // not a case that occurs — the arrow is the only overlay Wander has
        // ever seen — so returning here loses nothing.
        if (thumbTarget is null && Own(path, () => RawThumbnail.Render(path, side)) is { } rawThumb) {
            return rawThumb;
        }
        // No codec and no provider for TGA on Windows: decoded here.
        if (thumbTarget is null && Own(path, () => TgaThumbnail.Render(path, side)) is { } tgaThumb) {
            return tgaThumb;
        }
        // Nor for Photoshop: the preview the file keeps, or its flattened picture.
        if (thumbTarget is null && Own(path, () => PsdThumbnail.Render(path, side)) is { } psdThumb) {
            return psdThumb;
        }

        Bitmap? baseBmp = IsThumbnailable(source) && !NoShellPicture(source)
            ? LoadShellBitmap(source, side)
            : LoadIconBitmapJumbo(path);

        if (baseBmp is null) {
            // Couldn't get a 256-px image at all — fall back to the
            // shell's 32-px icon so the user sees *something* instead
            // of a blank tile.
            return LoadShellIcon(path, IconSize.Normal);
        }

        try {
            // Only a shortcut's arrow goes into the picture: it is what the
            // file is for good. Every other badge says a state - TortoiseGit's
            // - that changes while the cached picture stays; the list draws
            // it over the cell at its own size (OverlayOf, 2026-11-02).
            bool isLnk = path.EndsWith(".lnk", StringComparison.OrdinalIgnoreCase);
            int overlayIndex = isLnk ? GetOverlayIndex(path) : 0;

            // Defensive fallback: if the shell didn't report an overlay
            // for a .lnk, force index 1 (the well-known "link arrow"
            // slot). Some Windows builds skip overlay computation when
            // SHGFI_ICON isn't part of the call; this is a safety net.
            if (overlayIndex == 0 && isLnk) {
                overlayIndex = 1;
                IconLog($"forced overlay=1 for .lnk (shell reported none): {path}");
            }

            if (overlayIndex > 0) {
                using Bitmap? overlayBmp = LoadOverlayBitmap(overlayIndex);
                // Only the failure is worth a line. Three lines per
                // shortcut on the way that worked buried the rest of the
                // session under a folder of .lnk files — and the log is
                // read before every release now (see RELEASING.md).
                if (overlayBmp is null) {
                    IconLog($"overlay bitmap missing for idx={overlayIndex}: {path}");
                } else {
                    CompositeOverlay(baseBmp, overlayBmp);
                }
            }

            using var ms = new MemoryStream();
            baseBmp.Save(ms, ImageFormat.Png);
            return ms.ToArray();
        } finally {
            baseBmp.Dispose();
        }
    }


    /// <summary>
    /// One of Wander's own pictures of a file - a cover, a model, a decoded
    /// RAW. A reader that threw on a bad file used to leave the tile empty
    /// with nothing in the log, and the file read again at every showing
    /// (review 2026-12-28, P2-1): now it is a WARN that names the file, and
    /// null - the shell's picture or icon, as for a file Wander does not draw.
    /// What may pass by itself - a file held by another program, no access,
    /// no memory - is not taken here: the shell's icon would be remembered
    /// in its place; it leaves as before, and the file is asked again.
    /// </summary>
    private static byte[]? Own(string path, Func<byte[]?> render) {
        try {
            return render();
        } catch (Exception ex) when (
            ex is not (OperationCanceledException or OutOfMemoryException or UnauthorizedAccessException)
            && (ex is not IOException || ex is InvalidDataException)) {
            Log.Warn($"[icon] own picture failed, the shell's instead ({ex.GetType().Name}: {ex.Message}) - {path}");

            return null;
        }
    }


    // Diagnostic logging - the session log, so the user can read what
    // happened via Debug -> Logs. Asked for on each line (Log), not held:
    // this type is built by the bootstrapper itself.
    private static void IconLog(string msg) {
        Log.Info("[icon] " + msg);
    }


    /// <summary>
    /// Extensions we believe have a real thumbnail provider — i.e. the
    /// shell can produce a content-based preview. For these, going through
    /// <c>IShellItemImageFactory</c> is the right thing. Folders also
    /// qualify (Win11 content peek). Pictures are every one Wander knows
    /// (<see cref="ImageFormats.All"/>), TGA and RAW drawn by Wander itself.
    ///
    /// Everything outside this list is icon-only and goes through the
    /// older <c>SHIL_JUMBO</c> path so we don't pollute the system
    /// thumbnail cache (see <see cref="LoadJumboImage"/> comment).
    /// </summary>
    private static readonly HashSet<string> _thumbnailableExtensions = new(ImageFormats.All.Concat(new[] {
        ".svg",
        // Video
        ".mp4", ".m4v", ".mov", ".wmv", ".avi", ".mkv", ".webm", ".mts", ".m2ts",
        ".ogv", ".mpg", ".mpeg", ".asf", ".3gp", ".3g2",
        // Documents with shell thumbnail providers
        ".pdf", ".docx", ".xlsx", ".pptx", ".doc", ".xls", ".ppt",
        // Fonts: Wander sets its own page (FontThumbnail); the shell's few
        // letters of the face are what a font GDI cannot select falls to.
        ".ttf", ".otf", ".ttc",
    }), StringComparer.OrdinalIgnoreCase);

    /// <summary>
    /// Whether the shell can be asked for a picture of this file's
    /// contents. Never for anything inside an archive: the archive handlers
    /// have no thumbnail for an entry and answer with its type's icon
    /// (stand 2026-09-25). A picture in there is drawn by
    /// <see cref="ArchiveThumbnail"/> instead; every other entry
    /// gets the icon its extension registers - which
    /// <c>SHGFI_USEFILEATTRIBUTES</c> hands out for a path that is not on
    /// disk.
    /// </summary>
    private static bool IsThumbnailable(string path) {
        if (Archives.Inside(path) || DevicePath.Is(path)) {
            return false;
        }
        if (Directory.Exists(path)) {
            return true;
        }

        return _thumbnailableExtensions.Contains(Path.GetExtension(path));
    }


    /// <summary>
    /// Windows lacks the Store extension this file is read with
    /// (<see cref="StoreCodecs"/>): the shell would answer with the type's
    /// icon and write it into <c>thumbcache_*.db</c>, as for a file with no
    /// thumbnail provider - the icon is taken the icon's way instead.
    /// </summary>
    private static bool LacksCodec(string path) {
        var needed = StoreCodecs.ForFile(path);

        return needed.Count > 0 && ServiceLocator.TryGet<ICodecProbe>() is { } probe
            && StoreCodecs.FirstMissing(needed, probe) != MissingCodec.None;
    }

    /// <summary>
    /// The shell has no picture to give, only the type's icon it would also
    /// write into <c>thumbcache_*.db</c>: a missing Store codec, or a TGA -
    /// Windows has no provider for it, and one <c>TgaThumbnail</c> could not
    /// decode goes to the icon straight away.
    /// </summary>
    private static bool NoShellPicture(string path) {
        return LacksCodec(path) || Path.GetExtension(path).Equals(".tga", StringComparison.OrdinalIgnoreCase);
    }


    /// <summary>
    /// The picture of a place the shell names but no path reaches - a
    /// phone, a camera, a card in one - by its parsing name: the shell's
    /// icon index through the PIDL, the bitmap of <paramref name="imageList"/>
    /// for it, the jumbo one trimmed. The small sizes come this way too when
    /// <c>SHGFI_ICON</c> hands out none: a Canon R8 has the index and no
    /// icon (2026-10-19).
    /// </summary>
    private static Bitmap? LoadViaParse(string shellPath, int imageList) {
        if (SHParseDisplayName(shellPath, IntPtr.Zero, out IntPtr pidl, 0, out _) != 0 || pidl == IntPtr.Zero) {
            return null;
        }

        try {
            var info = new SHFILEINFO();
            if (SHGetFileInfoPidl(pidl, 0, ref info, (uint)Marshal.SizeOf<SHFILEINFO>(), SHGFI_PIDL | SHGFI_SYSICONINDEX) == IntPtr.Zero) {
                return null;
            }

            var iidImageList = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
            if (SHGetImageList(imageList, ref iidImageList, out IImageList list) != 0 || list is null) {
                return null;
            }

            IntPtr hIcon = IntPtr.Zero;
            try {
                if (list.GetIcon(info.iIcon, ILD_TRANSPARENT, ref hIcon) != 0 || hIcon == IntPtr.Zero) {
                    return null;
                }

                Bitmap? slot = HIconToBitmap(hIcon);
                if (slot is null || imageList != SHIL_JUMBO) {
                    return slot;
                }

                Bitmap trimmed = TrimJumboSlot(slot);
                if (!ReferenceEquals(trimmed, slot)) {
                    slot.Dispose();
                }

                return trimmed;
            } finally {
                if (hIcon != IntPtr.Zero) {
                    DestroyIcon(hIcon);
                }
                Marshal.ReleaseComObject(list);
            }
        } catch (COMException) {
            return null;
        } finally {
            ILFree(pidl);
        }
    }

    /// <summary>
    /// Icon-only path: <c>SHGetFileInfo(SHGFI_SYSICONINDEX)</c> +
    /// <c>SHGetImageList(SHIL_JUMBO)</c> + <c>GetIcon</c>. Returns the
    /// file's registered 256-px icon without going through the modern
    /// thumbnail pipeline, which means no write to <c>thumbcache_*.db</c>.
    /// Used for files we know have no thumbnail provider — .txt, .lnk,
    /// .exe, source code, etc.
    /// </summary>
    /// <param name="byType">The type's icon by the name alone, whatever is on disk - the file is not opened.</param>
    private static Bitmap? LoadIconBitmapJumbo(string path, uint attributes = FILE_ATTRIBUTE_NORMAL, bool byType = false) {
        var iidImageList = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
        int hr = SHGetImageList(SHIL_JUMBO, ref iidImageList, out IImageList list);
        if (hr != 0 || list is null) {
            return null;
        }

        try {
            uint flags = SHGFI_SYSICONINDEX;
            if (byType || !(File.Exists(path) || Directory.Exists(path))) {
                flags |= SHGFI_USEFILEATTRIBUTES;
            }

            var info = new SHFILEINFO();
            IntPtr result = SHGetFileInfo(
                path,
                attributes,
                ref info,
                (uint)Marshal.SizeOf<SHFILEINFO>(),
                flags);
            if (result == IntPtr.Zero) {
                return null;
            }

            IntPtr hIcon = IntPtr.Zero;
            try {
                if (list.GetIcon(info.iIcon, ILD_TRANSPARENT, ref hIcon) != 0 || hIcon == IntPtr.Zero) {
                    return null;
                }

                Bitmap? slot = HIconToBitmap(hIcon);
                if (slot is null) {
                    return null;
                }

                Bitmap trimmed = TrimJumboSlot(slot);
                if (!ReferenceEquals(trimmed, slot)) {
                    slot.Dispose();
                }

                return trimmed;
            } finally {
                if (hIcon != IntPtr.Zero) {
                    DestroyIcon(hIcon);
                }
            }
        } finally {
            Marshal.ReleaseComObject(list);
        }
    }


    /// <summary>
    /// Cuts the jumbo slot down to the icon actually in it.
    ///
    /// <para>
    /// <c>SHIL_JUMBO</c> always hands back a 256 px square, but it does not
    /// scale: an application whose largest icon resource is 48 px is drawn
    /// at 48 px in the top-left corner of that square, and the rest is
    /// transparent. The view then fits the whole square into the tile, so
    /// the application ends up as a small picture in the corner of an empty
    /// cell - next to a photograph, which is scaled up to fill its tile.
    /// Trimming here is what makes the two behave the same way.
    /// </para>
    ///
    /// <para>
    /// The crop is to a square anchored at the origin, sized to the next
    /// standard icon step above the drawn content, rather than tight to the
    /// content box: an icon's own transparent padding is part of how it was
    /// drawn, and cropping that away makes some icons bigger than their
    /// neighbours. A slot that is full, or one whose content cannot be read,
    /// is returned as it came - the caller tells the two apart by reference.
    /// </para>
    /// </summary>
    private static Bitmap TrimJumboSlot(Bitmap slot) {
        if (slot.Width != JumboSize || slot.Height != JumboSize) {
            return slot;
        }

        int used = DrawnExtent(slot);
        if (used <= 0) {
            return slot;
        }

        int side = JumboSize;
        foreach (int step in _iconSteps) {
            if (step >= used) {
                side = step;
                break;
            }
        }

        if (side >= JumboSize) {
            return slot;
        }

        return slot.Clone(new Rectangle(0, 0, side, side), PixelFormat.Format32bppArgb);
    }

    /// <summary>The icon sizes Windows keeps resources at, smallest first.</summary>
    private static readonly int[] _iconSteps = { 16, 20, 24, 32, 40, 48, 64, 96, 128, 256 };

    /// <summary>
    /// How far from the origin the bitmap has any non-transparent pixel, as
    /// one number: the larger of the right and bottom edges of what is
    /// drawn. 0 when the bitmap is empty or could not be locked.
    /// </summary>
    private static int DrawnExtent(Bitmap bmp) {
        BitmapData data;
        try {
            data = bmp.LockBits(
                new Rectangle(0, 0, bmp.Width, bmp.Height),
                ImageLockMode.ReadOnly,
                PixelFormat.Format32bppArgb);
        } catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) {
            return 0;
        }

        try {
            // A row at a time into managed memory: the alternative is a
            // Marshal.ReadInt32 per pixel, and this runs over 65 000 of them
            // for every icon whose slot turns out to be full.
            var row = new int[data.Width];
            int right = -1;
            int bottom = -1;
            for (int y = 0; y < data.Height; y++) {
                Marshal.Copy(data.Scan0 + (y * data.Stride), row, 0, row.Length);
                for (int x = data.Width - 1; x >= 0; x--) {
                    // Alpha is the high byte of the little-endian BGRA word.
                    if ((row[x] & unchecked((int)0xFF000000)) == 0) {
                        continue;
                    }
                    bottom = y;
                    if (x > right) {
                        right = x;
                    }

                    break;
                }
            }

            return Math.Max(right + 1, bottom + 1);
        } finally {
            bmp.UnlockBits(data);
        }
    }


    /// <summary>
    /// Gets a base image of the requested side (thumbnail-if-available,
    /// otherwise icon), without overlays. Returns a managed
    /// <see cref="Bitmap"/> in top-down 32-bpp ARGB so the caller can paint
    /// over it safely.
    /// </summary>
    private static Bitmap? LoadShellBitmap(string path, int side) {
        // The shell's thumbnail handler cannot be stopped half-way, but a
        // delete that runs into it waits knowing it is ours, and says so.
        // Per call, like the other static
        // helpers here: one dictionary lookup beside a shell round-trip.
        using var claim = ServiceLocator.Get<PathClaims>().Claim(new[] { path }, ClaimKind.Background, ClaimOwners.Thumbnail);
        IShellItem? item = null;
        try {
            int hr;
            try {
                hr = SHCreateItemFromParsingName(path, IntPtr.Zero, _iidShellItem, out item);
            } catch {
                return null;
            }
            if (hr != 0 || item is null) {
                return null;
            }

            if (item is not IShellItemImageFactory factory) {
                return null;
            }

            var size = new SIZE { cx = side, cy = side };
            int hrImg = factory.GetImage(size, SIIGBF_RESIZETOFIT, out IntPtr hBitmap);
            if (hrImg != 0 || hBitmap == IntPtr.Zero) {
                return null;
            }

            try {
                return HBitmapToBitmap(hBitmap);
            } finally {
                DeleteObject(hBitmap);
            }
        } finally {
            if (item is not null) {
                Marshal.ReleaseComObject(item);
            }
        }
    }


    /// <summary>
    /// Asks the shell which overlay (link arrow, shared hand, …) applies
    /// to <paramref name="path"/>. Returns 0 when none, 1..15 otherwise.
    ///
    /// Includes <c>SHGFI_ICON</c> in the call even though we don't use
    /// the returned icon — empirically, on Windows 11 some builds skip
    /// overlay-index computation when only <c>SHGFI_SYSICONINDEX</c>
    /// is set. The MSDN wording ("Modifies SHGFI_ICON. Modifies
    /// SHGFI_SYSICONINDEX…") is ambiguous about whether both forms are
    /// supported; the doc-blessed sample uses SHGFI_ICON, so we do too
    /// and destroy the throwaway HICON.
    /// </summary>
    private static int GetOverlayIndex(string path) {
        uint flags = SHGFI_OVERLAYINDEX | SHGFI_ICON;
        bool exists = File.Exists(path) || System.IO.Directory.Exists(path);
        if (!exists) {
            flags |= SHGFI_USEFILEATTRIBUTES;
        }

        var info = new SHFILEINFO();
        IntPtr res = SHGetFileInfo(
            path,
            FILE_ATTRIBUTE_NORMAL,
            ref info,
            (uint)Marshal.SizeOf<SHFILEINFO>(),
            flags);
        if (info.hIcon != IntPtr.Zero) {
            DestroyIcon(info.hIcon);
        }
        if (res == IntPtr.Zero) {
            return 0;
        }

        // Overlay index lives in the upper byte of iIcon. Use UNSIGNED
        // right-shift so we don't sign-extend a negative iIcon into a
        // bogus 0xFF overlay value.
        return (int)(((uint)info.iIcon) >> 24) & 0xFF;
    }


    /// <summary>
    /// Fetches the overlay-only icon (e.g. just the link arrow on a
    /// transparent canvas) from a shell system image list.
    ///
    /// Tries 48 → 32 → 16 px image lists in turn. The jumbo (256 px)
    /// list doesn't reliably contain overlay slots, and on some builds
    /// even the 48-px list comes back empty for certain overlays, so
    /// we descend to whichever list actually answers.
    ///
    /// Pixel extraction goes through <c>GetIconInfo</c> → color HBITMAP
    /// → <c>GetDIBits</c> rather than <c>Icon.FromHandle().ToBitmap()</c>.
    /// ToBitmap has a long-standing alpha-handling problem with HICONs
    /// returned by <c>ImageList_GetIcon</c>: the result often comes back
    /// either fully transparent (badge invisible) or with the
    /// transparency-mask collapsed to opaque black (badge surrounded
    /// by a square block). GetIconInfo+GetDIBits gives us the raw
    /// 32-bpp ARGB pixels directly, which paint correctly.
    /// </summary>
    private static Bitmap? LoadOverlayBitmap(int overlayIndex) {
        // Order matters: prefer larger lists for sharper badges, but
        // accept whatever's actually populated.
        int[] sizes = { SHIL_EXTRALARGE, SHIL_LARGE, SHIL_SMALL };
        foreach (int shilSize in sizes) {
            var bmp = TryLoadOverlayFromList(overlayIndex, shilSize);
            if (bmp is not null) {
                return bmp;
            }
        }
        return null;
    }

    private static Bitmap? TryLoadOverlayFromList(int overlayIndex, int shilSize) {
        var iidImageList = new Guid("46EB5926-582E-4017-9FDF-E8998DAA0950");
        int hr = SHGetImageList(shilSize, ref iidImageList, out IImageList list);
        if (hr != 0 || list is null) {
            IconLog($"SHGetImageList(SHIL={shilSize}) failed hr=0x{hr:X}");
            return null;
        }

        IntPtr hIcon = IntPtr.Zero;
        try {
            int rcMap = list.GetOverlayImage(overlayIndex, out int overlayImg);
            if (rcMap != 0 || overlayImg <= 0) {
                IconLog($"GetOverlayImage(SHIL={shilSize}, ov={overlayIndex}) -> rc=0x{rcMap:X} idx={overlayImg}");
                return null;
            }

            int rcIcon = list.GetIcon(overlayImg, ILD_TRANSPARENT, ref hIcon);
            if (rcIcon != 0 || hIcon == IntPtr.Zero) {
                IconLog($"GetIcon(SHIL={shilSize}, slot={overlayImg}) -> rc=0x{rcIcon:X}");
                return null;
            }

            var bmp = HIconToBitmap(hIcon);
            if (bmp is null) {
                IconLog($"HIconToBitmap failed for overlay (SHIL={shilSize})");
            }
            return bmp;
        } finally {
            if (hIcon != IntPtr.Zero) {
                DestroyIcon(hIcon);
            }
            Marshal.ReleaseComObject(list);
        }
    }

    /// <summary>
    /// Extracts the colour DIB out of an <c>HICON</c> and returns it as
    /// a managed 32-bpp ARGB top-down <see cref="Bitmap"/>. Generic helper
    /// used for both base icons (icon-only file path) and overlay icons.
    /// We don't use <c>Icon.ToBitmap()</c> because it strips the alpha
    /// channel for HICONs returned by <c>ImageList_GetIcon</c>.
    /// </summary>
    private static Bitmap? HIconToBitmap(IntPtr hIcon) {
        var iconInfo = new ICONINFO();
        if (!GetIconInfo(hIcon, ref iconInfo)) {
            return null;
        }

        try {
            if (iconInfo.hbmColor == IntPtr.Zero) {
                // 1-bit-per-pixel monochrome icon — modern shell icons are
                // always 32-bpp ARGB, so this shouldn't fire in practice.
                // Bail out rather than synthesising colours from the mask.
                return null;
            }
            return HBitmapToBitmap(iconInfo.hbmColor);
        } finally {
            if (iconInfo.hbmColor != IntPtr.Zero) {
                DeleteObject(iconInfo.hbmColor);
            }
            if (iconInfo.hbmMask != IntPtr.Zero) {
                DeleteObject(iconInfo.hbmMask);
            }
        }
    }


    /// <summary>
    /// Draws the shortcut arrow <paramref name="overlay"/> in the
    /// bottom-left of <paramref name="canvas"/>, baked into the picture and
    /// growing with the cell. Any other badge is not drawn here: the list
    /// puts it over the cell at its own size (<see cref="OverlayOf"/>).
    /// </summary>
    private static void CompositeOverlay(Bitmap canvas, Bitmap overlay) {
        // ~62% of the canvas - larger than Explorer's default to make it
        // unmissable on tiles that scale down to ~72 px in the LargeIcons
        // view. At those sizes a 31 % badge becomes ~22 px, which is easy
        // to overlook. 62 % gives a clearly visible arrow.
        int overlayPx = canvas.Width * 5 / 8; // 160 for 256

        using var g = Graphics.FromImage(canvas);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        g.SmoothingMode = SmoothingMode.HighQuality;
        g.CompositingMode = CompositingMode.SourceOver;
        g.CompositingQuality = CompositingQuality.HighQuality;
        var dest = new Rectangle(
            0,
            canvas.Height - overlayPx,
            overlayPx,
            overlayPx);
        g.DrawImage(overlay, dest);
    }


    // ------------------------------------------------------------------
    // HBITMAP / HICON → managed Bitmap conversion.
    // ------------------------------------------------------------------

    /// <summary>
    /// Converts an arbitrary <c>HBITMAP</c> from the shell into a managed
    /// 32-bpp ARGB <see cref="Bitmap"/>, normalised to top-down.
    ///
    /// We can't use the simpler <c>new Bitmap(w, h, stride, fmt, scan0)</c>
    /// wrap because that interpretation depends on the source DIB's
    /// orientation, which the <c>BITMAP</c> struct doesn't expose: shell
    /// thumbnail providers usually return top-down 32-bpp PARGB, but the
    /// icon-fallback path (for files without a thumbnail) often returns
    /// bottom-up. The wrap rendered the bottom-up case upside-down.
    ///
    /// <c>GetDIBits</c> with <c>biHeight = -height</c> tells GDI to give
    /// us pixels in top-down order regardless of how they're stored in
    /// the source, which fixes both shapes with one path.
    /// </summary>
    private static Bitmap? HBitmapToBitmap(IntPtr hBitmap) {
        var info = new BITMAP();
        if (GetObject(hBitmap, Marshal.SizeOf<BITMAP>(), ref info) == 0) {
            return null;
        }

        int width = info.bmWidth;
        int height = info.bmHeight;
        if (width <= 0 || height <= 0) {
            return null;
        }

        var bmp = new Bitmap(width, height, PixelFormat.Format32bppArgb);
        bool ok = false;
        var rect = new Rectangle(0, 0, width, height);
        var data = bmp.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format32bppArgb);
        try {
            var bi = new BITMAPINFOHEADER {
                biSize = (uint)Marshal.SizeOf<BITMAPINFOHEADER>(),
                biWidth = width,
                biHeight = -height,        // negative → top-down output
                biPlanes = 1,
                biBitCount = 32,
                biCompression = BI_RGB,
            };

            IntPtr hdc = GetDC(IntPtr.Zero);
            try {
                int rc = GetDIBits(
                    hdc, hBitmap,
                    0, (uint)height,
                    data.Scan0,
                    ref bi,
                    DIB_RGB_COLORS);
                ok = rc != 0;
            } finally {
                _ = ReleaseDC(IntPtr.Zero, hdc);
            }
        } finally {
            bmp.UnlockBits(data);
        }

        if (!ok) {
            bmp.Dispose();
            return null;
        }
        return bmp;
    }


    private static byte[] HIconToPng(IntPtr hIcon) {
        using var icon = Icon.FromHandle(hIcon);
        using var bmp = icon.ToBitmap();
        using var ms = new MemoryStream();
        bmp.Save(ms, ImageFormat.Png);
        return ms.ToArray();
    }


    // ------------------------------------------------------------------
    // P/Invoke — shell + GDI.
    // ------------------------------------------------------------------

    // Names as the Windows docs spell them, to the end of the file.
    // ReSharper disable InconsistentNaming

    private const uint SHGFI_ICON = 0x000000100;
    private const uint SHGFI_LARGEICON = 0x000000000;
    private const uint SHGFI_SMALLICON = 0x000000001;
    private const uint SHGFI_OVERLAYINDEX = 0x000000040;
    private const uint SHGFI_SYSICONINDEX = 0x000004000;
    private const uint SHGFI_LINKOVERLAY = 0x000008000;
    private const uint SHGFI_USEFILEATTRIBUTES = 0x000000010;
    private const uint SHGFI_PIDL = 0x00000008;
    private const uint FILE_ATTRIBUTE_NORMAL = 0x00000080;

    /// <summary>
    /// What <c>SHGFI_USEFILEATTRIBUTES</c> is told for a path that is not
    /// on disk but is a folder all the same — an entry inside an archive.
    /// </summary>
    private const uint FILE_ATTRIBUTE_DIRECTORY = 0x00000010;

    private const int JumboSize = 256;

    /// <summary>
    /// Side of a <see cref="IconSize.Medium"/> thumbnail. Big enough that a
    /// tile drawn at 32–64 px stays crisp (and survives a display scaled to
    /// 150 %), small enough that a folder of photographs costs a quarter of
    /// what the jumbo tier costs to decode and hold.
    /// </summary>
    private const int MediumSize = 96;
    private const int SIIGBF_RESIZETOFIT = 0x00000000;

    private const int SHIL_SMALL = 0x1;        // 16 × 16
    private const int SHIL_LARGE = 0x0;        // 32 × 32
    private const int SHIL_EXTRALARGE = 0x2;   // 48 × 48
    private const int SHIL_JUMBO = 0x4;        // 256 × 256
    private const int ILD_TRANSPARENT = 0x1;

    private const int BI_RGB = 0;
    private const uint DIB_RGB_COLORS = 0;

    private static readonly Guid _iidShellItem = new("43826D1E-E718-42EE-BC55-A1E261C37BFE");


    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct SHFILEINFO {
        public IntPtr hIcon;
        public int iIcon;
        public uint dwAttributes;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 260)]
        public string szDisplayName;
        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 80)]
        public string szTypeName;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct SIZE {
        public int cx;
        public int cy;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAP {
        public int bmType;
        public int bmWidth;
        public int bmHeight;
        public int bmWidthBytes;
        public ushort bmPlanes;
        public ushort bmBitsPixel;
        public IntPtr bmBits;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ICONINFO {
        [MarshalAs(UnmanagedType.Bool)] public bool fIcon;
        public int xHotspot;
        public int yHotspot;
        public IntPtr hbmMask;
        public IntPtr hbmColor;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct BITMAPINFOHEADER {
        public uint biSize;
        public int biWidth;
        public int biHeight;
        public ushort biPlanes;
        public ushort biBitCount;
        public uint biCompression;
        public uint biSizeImage;
        public int biXPelsPerMeter;
        public int biYPelsPerMeter;
        public uint biClrUsed;
        public uint biClrImportant;
        // followed by bmiColors[] when biBitCount <= 8 — not needed for 32-bpp,
        // but we still pass-by-ref so a few bytes of "color table" after the
        // header are written into nothingness; with biClrUsed = 0 GDI doesn't
        // read past biClrImportant for 32-bpp.
    }


    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfo(
        string pszPath,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbSizeFileInfo,
        uint uFlags);

    // Same SHGetFileInfo but the first arg is a PIDL (ITEMIDLIST*) instead
    // of a string. Required for shell-namespace items that have no path —
    // see LoadShellNamespaceIcon.
    [DllImport("shell32.dll", EntryPoint = "SHGetFileInfoW", CharSet = CharSet.Unicode)]
    private static extern IntPtr SHGetFileInfoPidl(
        IntPtr pidl,
        uint dwFileAttributes,
        ref SHFILEINFO psfi,
        uint cbSizeFileInfo,
        uint uFlags);

    // REFKNOWNFOLDERID in COM is a const-GUID pointer; the standard P/Invoke
    // is `[MarshalAs(UnmanagedType.LPStruct)] Guid`, matching the pattern
    // used by SHCreateItemFromParsingName above.
    [DllImport("shell32.dll")]
    private static extern int SHGetKnownFolderIDList(
        [MarshalAs(UnmanagedType.LPStruct)] Guid rfid,
        uint dwFlags,
        IntPtr hToken,
        out IntPtr ppidl);

    // Parses a display name (including shell URIs like "shell:RecycleBinFolder",
    // CLSID parse names like "::{645FF040-…}", and regular paths) into a PIDL.
    // The Unicode-only entry point is the one used by Explorer; the ANSI
    // variant exists for back-compat with very old code.
    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHParseDisplayName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszName,
        IntPtr pbc,
        out IntPtr ppidl,
        uint sfgaoIn,
        out uint psfgaoOut);

    [DllImport("shell32.dll")]
    private static extern void ILFree(IntPtr pidl);

    [DllImport("shell32.dll", CharSet = CharSet.Unicode)]
    private static extern int SHCreateItemFromParsingName(
        [MarshalAs(UnmanagedType.LPWStr)] string pszPath,
        IntPtr pbc,
        [MarshalAs(UnmanagedType.LPStruct)] Guid riid,
        [MarshalAs(UnmanagedType.Interface)] out IShellItem ppv);

    [DllImport("shell32.dll", EntryPoint = "#727")]
    private static extern int SHGetImageList(int iImageList, ref Guid riid, out IImageList ppv);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DestroyIcon(IntPtr hIcon);

    [DllImport("user32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool GetIconInfo(IntPtr hIcon, ref ICONINFO piconinfo);

    [DllImport("user32.dll")]
    private static extern IntPtr GetDC(IntPtr hWnd);

    [DllImport("user32.dll")]
    private static extern int ReleaseDC(IntPtr hWnd, IntPtr hDC);

    [DllImport("gdi32.dll", SetLastError = true)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool DeleteObject(IntPtr ho);

    [DllImport("gdi32.dll", EntryPoint = "GetObject")]
    private static extern int GetObject(IntPtr hgdiobj, int cb, ref BITMAP lpvObject);

    [DllImport("gdi32.dll")]
    private static extern int GetDIBits(
        IntPtr hdc,
        IntPtr hbm,
        uint start,
        uint cLines,
        IntPtr lpvBits,
        ref BITMAPINFOHEADER lpbmi,
        uint usage);


    [ComImport]
    [Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItem {
        // Empty: we only need the RCW so we can QI to IShellItemImageFactory.
    }

    [ComImport]
    [Guid("BCC18B79-BA16-442F-80C4-8A59C30C463B")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IShellItemImageFactory {
        [PreserveSig] int GetImage(SIZE size, int flags, out IntPtr phbm);
    }

    // IImageList — we only invoke GetIcon (slot 8) and GetOverlayImage
    // (slot 29). Methods 1..7 and 9..28 are declared as IntPtr stubs to
    // preserve vtable ordering; the runtime fills the implicit IUnknown
    // slots (1..3) ahead of these via [InterfaceType].
    [ComImport]
    [Guid("46EB5926-582E-4017-9FDF-E8998DAA0950")]
    [InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IImageList {
        [PreserveSig] int Add(IntPtr hbmImage, IntPtr hbmMask, ref int pi);
        [PreserveSig] int ReplaceIcon(int i, IntPtr hicon, ref int pi);
        [PreserveSig] int SetOverlayImage(int iImage, int iOverlay);
        [PreserveSig] int Replace(int i, IntPtr hbmImage, IntPtr hbmMask);
        [PreserveSig] int AddMasked(IntPtr hbmImage, int crMask, ref int pi);
        [PreserveSig] int Draw(IntPtr pimldp);
        [PreserveSig] int Remove(int i);
        [PreserveSig] int GetIcon(int i, int flags, ref IntPtr picon);
        [PreserveSig] int GetImageInfo(int i, IntPtr pImageInfo);
        [PreserveSig] int Copy(int iDst, IntPtr punkSrc, int iSrc, int uFlags);
        [PreserveSig] int Merge(int i1, IntPtr punk2, int i2, int dx, int dy, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int Clone(ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetImageRect(int i, IntPtr prc);
        [PreserveSig] int GetIconSize(out int cx, out int cy);
        [PreserveSig] int SetIconSize(int cx, int cy);
        [PreserveSig] int GetImageCount(out int pi);
        [PreserveSig] int SetImageCount(int uNewCount);
        [PreserveSig] int SetBkColor(int clrBk, out int pclr);
        [PreserveSig] int GetBkColor(out int pclr);
        [PreserveSig] int BeginDrag(int iTrack, int dxHotspot, int dyHotspot);
        [PreserveSig] int EndDrag();
        [PreserveSig] int DragEnter(IntPtr hwndLock, int x, int y);
        [PreserveSig] int DragLeave(IntPtr hwndLock);
        [PreserveSig] int DragMove(int x, int y);
        [PreserveSig] int SetDragCursorImage(IntPtr punk, int iDrag, int dxHotspot, int dyHotspot);
        [PreserveSig] int DragShowNolock(int fShow);
        [PreserveSig] int GetDragImage(IntPtr ppt, IntPtr pptHotspot, ref Guid riid, out IntPtr ppv);
        [PreserveSig] int GetItemFlags(int i, out int dwFlags);
        [PreserveSig] int GetOverlayImage(int iOverlay, out int piIndex);
    }
}
