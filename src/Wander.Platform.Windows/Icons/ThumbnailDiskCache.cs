using System.Security.Cryptography;
using System.Text;
using Wander.Core.Icons;
using Wander.Core.Logging;
using Wander.Core.Shell;

namespace Wander.Platform.Windows.Icons;

/// <summary>
/// Keeps generated thumbnails on disk so a folder of RAW photos is slow to
/// browse once rather than on every launch. Lives in
/// <c>%LocalAppData%\Wander\thumbs</c> — same place as the logs and
/// <c>state.json</c>, and safe to delete by hand at any time.
///
/// <para>
/// One PNG per cached thumbnail, named after a hash of
/// <c>generation | path | last-write-time | size</c>. The two file stamps
/// are in the key on purpose: an edited file produces a different name, so
/// a stale thumbnail is never served — it is simply orphaned and eventually
/// trimmed. That is cheaper and far more robust than trying to invalidate
/// entries. <see cref="Generation"/> is the same trick for a change on our
/// side rather than the file's.
/// </para>
///
/// <para>
/// Every disk error is swallowed. A cache that cannot be read or written is
/// a performance loss, never a reason to fail showing an icon.
/// </para>
/// </summary>
public sealed class ThumbnailDiskCache {
    /// <summary>Writes between size checks. Statting the folder on every write would defeat the point.</summary>
    private const int WritesBetweenTrims = 64;

    /// <summary>How far below the budget a trim goes, so trims stay rare.</summary>
    private const double TrimTargetFraction = 0.8;

    /// <summary>
    /// Bumped when Wander starts drawing a thumbnail differently for the
    /// same bytes on disk. The key already covers "the file changed"; this
    /// covers "we changed", which nothing else could express — a cache
    /// keyed only on the source would go on serving the old picture for
    /// files that never moved. Old entries are not deleted, they simply
    /// stop being found and the budget trims them.
    ///
    /// <para>
    /// v2 (2026-09-02): the jumbo slot is trimmed to the icon in it, so
    /// applications without a 256-px icon resource no longer come back as a
    /// small picture in the corner of an empty square.
    /// </para>
    ///
    /// <para>
    /// v3 (2026-09-29): video joined by <c>.ogv</c>, <c>.mpg</c>,
    /// <c>.mpeg</c>, <c>.asf</c>, <c>.3gp</c>, <c>.3g2</c> - their jumbo
    /// slot was cached as the type's icon and would have stayed one.
    /// </para>
    ///
    /// <para>
    /// v4 (2026-09-29): a lone picture is a track's cover only in a folder
    /// of music (<c>AudioTags.CoverBeside</c>) - tracks in a mixed folder
    /// were cached wearing its screenshot.
    /// </para>
    ///
    /// <para>
    /// v5 (2026-10-09): models are drawn (<c>ModelThumbnail</c>), and
    /// OpenDocument, Office, 3MF, Krita, OpenRaster and CBZ files show the
    /// picture they carry (<c>EmbeddedThumbnail</c>) - their slots were
    /// cached as the type's icon.
    /// </para>
    ///
    /// <para>
    /// v6 (2026-10-09): fonts by the shell, PSD by Wander, models at their
    /// turned view - development builds had cached v5 slots as icons.
    /// </para>
    ///
    /// <para>
    /// v7 (2026-10-09): fonts by Wander (<c>FontThumbnail</c>) - v6 slots
    /// hold the shell's letters.
    /// </para>
    ///
    /// <para>
    /// v8 (2026-10-13): a file whose Store extension is missing is not kept
    /// (<c>StoreCodecs</c>) - v7 slots of HEIC, AVIF, JPEG XL, WebP, OGV
    /// hold the type's icon even after the extension is installed.
    /// </para>
    ///
    /// <para>
    /// v9 (2026-10-19): a PDF page rendered blank but not one flat colour
    /// passed for a cover - v8 slots of scanned books hold an empty sheet.
    /// </para>
    ///
    /// <para>
    /// v10 (2026-10-19): RAW thumbnails of EXIF orientation 5 and 7 were
    /// turned the wrong way (<c>ExifOrientation</c>).
    /// </para>
    ///
    /// <para>
    /// v11 (2026-10-22): badges other than the shortcut arrow (TortoiseGit)
    /// drawn at 3/16 of the side, not 5/8 - v10 slots hold the giant ones.
    /// </para>
    ///
    /// <para>
    /// v12 (2026-10-27): tracks wear their shape - a band over the cover,
    /// a page of its own without one (<c>WaveformThumbnail</c>).
    /// </para>
    ///
    /// <para>
    /// v13 (2026-10-27): the page gets its band - play mark, length, rate;
    /// the band over a cover, the play mark.
    /// </para>
    ///
    /// <para>
    /// v14 (2026-10-27): a bigger band and play mark, the length in whole
    /// seconds.
    /// </para>
    ///
    /// <para>
    /// v15 (2026-10-30): <c>.blend</c> tiles draw their model.
    /// </para>
    ///
    /// <para>
    /// v16 (2026-10-30): model tiles wear their textures.
    /// </para>
    ///
    /// <para>
    /// v17 (2026-10-30): Blender backups draw their model, darker.
    /// </para>
    ///
    /// <para>
    /// v18 (2026-11-02): plain text files draw a sheet of their words as
    /// bars (<c>TextThumbnail</c>).
    /// </para>
    ///
    /// <para>
    /// v19 (2026-11-02): no badge but the shortcut arrow in the picture -
    /// the list draws TortoiseGit's over the cell; v18 slots hold it baked in.
    /// </para>
    ///
    /// <para>
    /// v20 (2026-11-06): folders are drawn by Wander from their files'
    /// pictures (<c>FolderPictures</c>) and kept here under a key of their
    /// own (<see cref="TryReadKeyed"/>).
    /// </para>
    ///
    /// <para>
    /// v21 (2026-11-06): a program's icon and a model go into a folder bare,
    /// with a shadow - v20 folders hold them on a card of the theme.
    /// </para>
    ///
    /// <para>
    /// v22 (2026-11-09): a track's shape on its tile is read from windows
    /// along it (<c>WaveformSketch</c>), not from all of it.
    /// </para>
    ///
    /// <para>
    /// v23 (2026-11-09): a folder of only code, settings and the like shows
    /// its files' types instead of being drawn empty.
    /// </para>
    ///
    /// <para>
    /// v24 (2026-12-15): a track's cover that is not square is cut to its
    /// middle square - v23 laid it smaller and the play button missed it.
    /// </para>
    /// </summary>
    private const int Generation = 24;

    private readonly string _directory;
    private readonly ILogger _log;
    private readonly Lock _lock = new();

    private long _budgetBytes;
    private bool _enabled;
    private int _side = ThumbnailCacheOptions.BaseSide;
    private int _writesSinceTrim;


    public ThumbnailDiskCache(string directory, ILogger log) {
        _directory = directory;
        _log = log;
        _budgetBytes = 0;
        _enabled = false;
    }


    /// <summary>Where the cache lives, for showing in the settings dialog.</summary>
    public string Directory => _directory;


    /// <param name="side">Pixels of the thumbnails written from now on - part of the key, see <see cref="TryBuildFileName"/>.</param>
    public void Configure(bool enabled, long budgetBytes, int side = ThumbnailCacheOptions.BaseSide) {
        lock (_lock) {
            _enabled = enabled;
            _budgetBytes = Math.Max(0, budgetBytes);
            _side = side;
        }

        if (!enabled) {
            return;
        }

        // A budget lowered in the settings dialog has to bite now, not after
        // another 64 thumbnails — but off the caller's thread. Both callers
        // (startup and the settings dialog) are on the UI thread, and a trim
        // stats and deletes thousands of files.
        _ = Task.Run(Trim);
    }


    /// <summary>Total bytes currently on disk, or 0 if the folder is unreadable.</summary>
    public long CurrentSizeBytes() {
        try {
            var dir = new DirectoryInfo(_directory);
            if (!dir.Exists) {
                return 0;
            }

            return dir.EnumerateFiles("*.png").Sum(f => f.Length);
        } catch {
            return 0;
        }
    }


    public byte[]? TryRead(string sourcePath) {
        return IsEnabled() ? ReadFile(TryBuildFileName(sourcePath)) : null;
    }


    /// <summary>
    /// A picture kept under a key the caller made - a folder's, whose path
    /// and time cannot say what it shows (<c>FolderPicture.Signature</c>).
    /// The generation and the side are added here, as for a file.
    /// </summary>
    public byte[]? TryReadKeyed(string key) {
        return IsEnabled() ? ReadFile(FileNameFor(key)) : null;
    }


    public void Write(string sourcePath, byte[] png) {
        if (IsEnabled() && png.Length > 0) {
            WriteFile(TryBuildFileName(sourcePath), png);
        }
    }


    /// <summary>Keeps a picture under a key the caller made - see <see cref="TryReadKeyed"/>.</summary>
    public void WriteKeyed(string key, byte[] png) {
        if (IsEnabled() && png.Length > 0) {
            WriteFile(FileNameFor(key), png);
        }
    }


    /// <summary>
    /// Drops the least recently used files until the folder is comfortably
    /// under budget. Cheap enough to run inline on the caller's background
    /// thread; it only ever stats and deletes.
    /// </summary>
    public void Trim() {
        long budget;
        lock (_lock) {
            budget = _budgetBytes;
        }

        try {
            var dir = new DirectoryInfo(_directory);
            if (!dir.Exists) {
                return;
            }

            var files = dir.GetFiles("*.png");
            long total = files.Sum(f => f.Length);
            if (total <= budget) {
                return;
            }

            long target = (long)(budget * TrimTargetFraction);
            foreach (var file in files.OrderBy(f => f.LastWriteTimeUtc)) {
                if (total <= target) {
                    break;
                }
                long size = file.Length;
                try {
                    file.Delete();
                    total -= size;
                } catch {
                    // Locked by another reader — try the next one.
                }
            }

            _log.Info($"Thumbnail cache trimmed to {total / (1024 * 1024)} MB");
        } catch (Exception ex) {
            _log.Warn($"Thumbnail cache trim failed: {ex.Message}");
        }
    }


    /// <summary>
    /// Drops the entry for one file, if the key it would be under right now
    /// exists.
    ///
    /// <para>
    /// Normally there is nothing to do: the key carries the file's stamp,
    /// so an edited file asks under a new name and the old entry is already
    /// unreachable. This covers the one case the stamp cannot - a file
    /// rewritten with its size and its last-write time unchanged, which is
    /// what a tool that preserves timestamps does. Then the key is the same
    /// key, and the picture behind it is the wrong one.
    /// </para>
    /// </summary>
    public void Forget(string sourcePath) {
        if (TryBuildFileName(sourcePath) is not { } file) {
            return;
        }

        try {
            File.Delete(file);
        } catch {
            // Being read right now, or already gone. Either way there is
            // nothing to do about it: the memory tier has been dropped, so
            // the next load re-reads the file itself.
        }
    }


    /// <summary>Removes every cached thumbnail. Wired to the settings dialog's button.</summary>
    public void Clear() {
        try {
            var dir = new DirectoryInfo(_directory);
            if (!dir.Exists) {
                return;
            }

            // Includes any *.tmp left by a write that died mid-flight.
            foreach (var file in dir.GetFiles()) {
                try {
                    file.Delete();
                } catch {
                    // In use right now — it will be trimmed later.
                }
            }
            _log.Info("Thumbnail cache cleared");
        } catch (Exception ex) {
            _log.Warn($"Thumbnail cache clear failed: {ex.Message}");
        }
    }


    private bool IsEnabled() {
        lock (_lock) {
            return _enabled && _budgetBytes > 0;
        }
    }


    private static byte[]? ReadFile(string? file) {
        if (file is null) {
            return null;
        }

        try {
            if (!File.Exists(file)) {
                return null;
            }

            byte[] bytes = File.ReadAllBytes(file);
            // Touch it so trimming evicts what nobody looks at rather than
            // what happens to be oldest on disk.
            File.SetLastWriteTimeUtc(file, DateTime.UtcNow);

            return bytes.Length > 0 ? bytes : null;
        } catch {
            return null;
        }
    }


    private void WriteFile(string? file, byte[] png) {
        if (file is null) {
            return;
        }

        // Write beside and move into place: two Wander windows browsing the
        // same folder must not leave a half-written PNG behind.
        string temp = file + "." + Environment.ProcessId + ".tmp";
        try {
            System.IO.Directory.CreateDirectory(_directory);
            File.WriteAllBytes(temp, png);
            File.Move(temp, file, overwrite: true);
        } catch {
            // Clean up after ourselves — a leftover temp file counts against
            // no budget and would never be trimmed.
            try {
                File.Delete(temp);
            } catch {
                // Nothing more to try; Clear() sweeps these up too.
            }
            return;
        }

        bool trim;
        lock (_lock) {
            trim = ++_writesSinceTrim >= WritesBetweenTrims;
            if (trim) {
                _writesSinceTrim = 0;
            }
        }

        if (trim) {
            Trim();
        }
    }


    /// <summary>
    /// Cache file for a source path, or null when the file cannot be
    /// stamped (gone, or a shell-namespace pseudo-path that has no
    /// on-disk identity to key on). The side is in the key when it is not
    /// the base one (bigger thumbnails at 150 % and up), so the
    /// cache made at 256 px stays valid.
    /// </summary>
    private string? TryBuildFileName(string sourcePath) {
        try {
            var info = new FileInfo(sourcePath);
            // A picture inside an archive: the archive's own
            // stamp, beside the path of the entry - a rebuilt archive
            // orphans every thumbnail of it.
            if (!info.Exists && Archives.Of(sourcePath) is { IsRoot: false } archive) {
                info = new FileInfo(archive.Archive);
            }
            if (!info.Exists) {
                return null;
            }

            return FileNameFor($"{sourcePath.ToLowerInvariant()}|{info.LastWriteTimeUtc.Ticks}|{info.Length}");
        } catch {
            return null;
        }
    }

    /// <summary>The cache file for a key, under this generation and side.</summary>
    private string FileNameFor(string key) {
        int side;
        lock (_lock) {
            side = _side;
        }
        string version = side == ThumbnailCacheOptions.BaseSide ? $"v{Generation}" : $"v{Generation}s{side}";
        byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{version}|{key}"));

        return Path.Combine(_directory, Convert.ToHexString(hash, 0, 16) + ".png");
    }
}
