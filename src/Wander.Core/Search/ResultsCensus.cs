using Wander.Core.FileSystem;

namespace Wander.Core.Search;

/// <summary>
/// The census of a search's results, for the preview with nothing selected:
/// what was found, not what the folder holds. Counted from the rows alone -
/// a folder found is one folder, its contents were not what matched.
/// </summary>
public static class ResultsCensus {
    /// <summary>
    /// Totals and types of the <paramref name="rows"/>; the folders are the
    /// ones right under <paramref name="root"/> the found files lie in. A
    /// file right in the root, or from outside it, belongs to none.
    /// </summary>
    public static FolderStats Of(IReadOnlyList<FileSystemEntry> rows, string? root, int maxTypes = 8, int maxSubfolders = 16) {
        int files = 0;
        int folders = 0;
        long total = 0;
        var byExtension = new Dictionary<string, (int Count, long Size)>(StringComparer.OrdinalIgnoreCase);
        var tops = new Dictionary<string, (int Files, long Size)>(StringComparer.OrdinalIgnoreCase);

        foreach (var row in rows) {
            if (row.Kind == EntryKind.Directory) {
                folders++;
                continue;
            }

            files++;
            long size = row.Size ?? 0;
            total += size;
            string ext = FolderStatistics.ExtensionOf(row.Name);
            var bucket = byExtension.TryGetValue(ext, out var found) ? found : default;
            byExtension[ext] = (bucket.Count + 1, bucket.Size + size);

            if (TopOf(root, row.FullPath) is { } top) {
                var gathered = tops.TryGetValue(top, out var had) ? had : default;
                tops[top] = (gathered.Files + 1, gathered.Size + size);
            }
        }

        var subfolders = FolderStatistics.TopSubfolders(tops.Select(t => new FolderSubfolder(t.Key, t.Value.Files, t.Value.Size)), maxSubfolders);

        return new FolderStats(
            files, folders, total, FolderStatistics.TopTypes(byExtension, maxTypes), subfolders, tops.Count - subfolders.Count, false);
    }

    /// <summary>The name of the folder right under <paramref name="root"/> that holds <paramref name="path"/>; null for none.</summary>
    private static string? TopOf(string? root, string path) {
        string folder = ResultPath.Folder(root, path);
        if (folder.Length == 0 || Path.IsPathRooted(folder)) {
            return null;
        }

        int cut = folder.IndexOf(Path.DirectorySeparatorChar);

        return cut < 0 ? folder : folder[..cut];
    }
}
