namespace Wander.Core.Pins;

/// <summary>
/// One line of the "Pins" panel (PLAN, "Pins", step 6): a folder holding
/// pins, or an ancestor that only groups two or more branches with pins -
/// grey, not a link (<see cref="IsGroup"/>).
/// </summary>
/// <param name="Path">The folder's full path - the tooltip, and where a click goes.</param>
/// <param name="Name">What the line says: the last part of the path.</param>
/// <param name="Depth">Indent level, 0 at the left edge.</param>
/// <param name="Count">Pins in the folder itself; 0 on a group.</param>
public sealed record PinTreeNode(string Path, string Name, int Depth, int Count) {
    public bool IsGroup => Count == 0;
}

/// <summary>
/// The folders with pins as a tree, the way the panel draws it: a node is
/// drawn when it holds pins, or when two or more branches with pins part
/// under it; a folder in between with neither is skipped, so a lone
/// folder is one line with its name and nothing above it.
/// </summary>
public static class PinTree {
    public static IReadOnlyList<PinTreeNode> Build(IEnumerable<(string Folder, int Count)> folders) {
        var root = new Trie(string.Empty, string.Empty);
        foreach (var (folder, count) in folders.OrderBy(f => f.Folder, StringComparer.OrdinalIgnoreCase)) {
            if (count <= 0) {
                continue;
            }
            var node = root;
            foreach (var (segment, prefix) in Segments(folder)) {
                node = node.Child(segment, prefix);
            }
            node.Path = folder;
            node.Count += count;
        }

        var lines = new List<PinTreeNode>();
        Walk(root, 0, lines);

        return lines;
    }


    private static void Walk(Trie node, int depth, List<PinTreeNode> lines) {
        foreach (var kid in node.Kids) {
            if (kid.Count > 0 || kid.Kids.Count > 1) {
                lines.Add(new PinTreeNode(kid.Path, kid.Name, depth, kid.Count));
                Walk(kid, depth + 1, lines);
            } else {
                Walk(kid, depth, lines);
            }
        }
    }

    /// <summary>Each part of the path with the path up to it: "C:" comes with "C:\".</summary>
    private static IEnumerable<(string Segment, string Prefix)> Segments(string path) {
        int start = 0;
        while (start < path.Length) {
            int end = path.IndexOf('\\', start);
            if (end < 0) {
                end = path.Length;
            }
            if (end > start) {
                string segment = path[start..end];
                string prefix = path[..end];
                if (segment.EndsWith(':')) {
                    segment += "\\";
                    prefix += "\\";
                }
                yield return (segment, prefix);
            }
            start = end + 1;
        }
    }


    private sealed class Trie(string name, string path) {
        private readonly Dictionary<string, Trie> _byName = new(StringComparer.OrdinalIgnoreCase);

        public string Name { get; } = name;
        public string Path { get; set; } = path;
        public int Count { get; set; }
        public List<Trie> Kids { get; } = new();

        public Trie Child(string segment, string prefix) {
            if (!_byName.TryGetValue(segment, out var kid)) {
                kid = new Trie(segment, prefix);
                _byName[segment] = kid;
                Kids.Add(kid);
            }

            return kid;
        }
    }
}
