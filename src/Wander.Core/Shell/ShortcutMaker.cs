using Wander.Core.FileSystem;
using Wander.Core.Localization;
using Wander.Core.Logging;
using Wander.Core.Operations;
using Wander.Core.Undo;

namespace Wander.Core.Shell;

/// <summary>
/// "Create shortcut" - a drop with <c>Alt</c>, the menu item - as a file
/// operation like the others (audit 2026-11-18, T1): the Windows tree takes
/// none (<see cref="SystemPathGuard.MayWriteInto"/>), a taken name gets the
/// next number (<see cref="UniqueNames"/>) and nothing is overwritten, every
/// shortcut is a line of the log, all of them are one undo step, and the
/// work runs off the caller's thread in the tracker. Not a part of
/// <see cref="FileOperationService"/>: <c>FileSystem</c> does not look up at
/// <c>Shell</c> (ARCHITECTURE, the folder graph).
/// </summary>
public sealed class ShortcutMaker {
    private readonly IShortcutService _shortcuts;
    private readonly IFileSystem _fs;
    private readonly IRecycleBin _bin;
    private readonly UndoService _undo;
    private readonly OperationTracker _tracker;
    private readonly ILogger _log;


    public ShortcutMaker(IShortcutService shortcuts, IFileSystem fs, IRecycleBin bin, UndoService undo, OperationTracker tracker, ILogger log) {
        _shortcuts = shortcuts;
        _fs = fs;
        _bin = bin;
        _undo = undo;
        _tracker = tracker;
        _log = log;
    }


    /// <summary>A shortcut to each of <paramref name="sources"/> in <paramref name="folder"/>.</summary>
    /// <returns>One result per source, in the order given: the shortcut made, or why not.</returns>
    /// <exception cref="IOException">The folder is in the Windows tree; nothing was made.</exception>
    public async Task<IReadOnlyList<BatchItemResult>> CreateAsync(IReadOnlyList<string> sources, string folder, CancellationToken ct) {
        if (!SystemPathGuard.MayWriteInto(folder, out string reason)) {
            _log.Warn($"Create shortcut refused: {folder} ({reason})");

            throw new IOException(reason);
        }

        using var operation = _tracker.Begin(OperationVerbs.Create, sources.Count, token: ct);
        var results = await Task.Run(() => CreateAll(sources, folder, operation, ct), CancellationToken.None).ConfigureAwait(false);
        operation.Finish(results.Select(r => new OperationItem(r.Source, r.FinalDestination, r.Status, r.Error)).ToList(), folder);

        return results;
    }


    private List<BatchItemResult> CreateAll(IReadOnlyList<string> sources, string folder, IOperationHandle operation, CancellationToken ct) {
        using var _ = _undo.BeginOperation();
        var made = new List<IUndoableAction>(sources.Count);
        var results = new List<BatchItemResult>(sources.Count);
        foreach (string source in sources) {
            if (ct.IsCancellationRequested) {
                results.Add(new BatchItemResult(source, "", BatchItemStatus.Cancelled, null));
                continue;
            }

            operation.SetCurrentPath(source);
            string dest = "";
            try {
                dest = UniqueNames.Resolve(
                    Path.Combine(folder, NameFor(source)),
                    p => _fs.FileExists(p) || _fs.DirectoryExists(p),
                    dir => _fs.Enumerate(dir).Select(e => e.Name));
                // The platform writes under a scratch name and moves it in
                // without overwriting: a file that took the name meanwhile
                // stays, and this one fails.
                _shortcuts.Create(source, dest);
                made.Add(new CreateAction(_bin, dest));
                _log.Info($"Create shortcut: {source} -> {dest}");
                results.Add(new BatchItemResult(source, dest, BatchItemStatus.Ok, null));
            } catch (Exception ex) {
                _log.Error($"Create shortcut failed: {source} -> {dest}", ex);
                results.Add(new BatchItemResult(source, dest, BatchItemStatus.Failed, ex));
            }
            operation.Advance(source);
        }

        // One Ctrl+Z takes them all away, as after a paste or a drop.
        if (made.Count > 0) {
            _undo.Push(made.Count == 1
                ? made[0]
                : new CompositeAction($"Create {made.Count} shortcuts", made, OperationVerbs.Create));
        }

        return results;
    }

    /// <summary>"photo - Shortcut.lnk": the source's name without its extension, in the words of the interface's language.</summary>
    private static string NameFor(string source) {
        string stem = Path.GetFileNameWithoutExtension(source.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar));

        return Text.Format("ShortcutName", stem) + ".lnk";
    }
}
