using Wander.Core.Actions;
using Wander.Core.FileSystem;
using Wander.Core.Folders;
using Wander.Core.Rename;

namespace Wander.Core.Menu;

/// <summary>Which menu is being built - the shape differs, the rules do not.</summary>
public enum MenuPlace {
    /// <summary>A right-click: what applies is shown, the rest is absent.</summary>
    Context,

    /// <summary>The header's "Actions": a fixed order and a caption; only a missing tool is greyed and explained.</summary>
    Header,
}


/// <summary>
/// Everything the menu is allowed to know about the right-click that
/// produced it. Passing a snapshot (rather than the ViewModel) is what
/// makes <see cref="ContextMenuBuilder"/> a pure function and therefore
/// testable without a UI.
/// </summary>
public sealed record ContextMenuTarget {
    public MenuPlace Place { get; init; } = MenuPlace.Context;

    /// <summary>Items under the cursor. Empty for a background click.</summary>
    public IReadOnlyList<FileSystemEntry> Selection { get; init; } = Array.Empty<FileSystemEntry>();

    /// <summary>The actions catalog, presets included; the builder keeps the enabled ones.</summary>
    public IReadOnlyList<CustomAction> Actions { get; init; } = Array.Empty<CustomAction>();

    /// <summary>
    /// Tools (<see cref="CustomAction.RequiredTool"/>) the machine does not
    /// have. Detection is the app's business and happens once; the menu
    /// only reads the answer.
    /// </summary>
    public IReadOnlySet<string> MissingTools { get; init; } = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

    /// <summary>Folder currently listed. Null only before the first navigation.</summary>
    public string? FolderPath { get; init; }

    /// <summary>True when the user right-clicked empty space rather than a row.</summary>
    public bool IsBackground { get; init; }

    /// <summary>
    /// The menu is about a row of a folder panel, not of the list. No
    /// "Create shortcut" there (decision B8): a shortcut to that folder would
    /// land in whichever folder is open, which the row says nothing about.
    /// </summary>
    public bool IsPanelRow { get; init; }

    /// <summary>
    /// The rows are search results - found anywhere under the open folder,
    /// so one of them earns "go to its folder" (2026-10-09).
    /// </summary>
    public bool IsSearchResult { get; init; }

    /// <summary>
    /// The rows are pins from anywhere (PLAN, "Pins", step 7): as a search
    /// result, one of them earns "go to its folder".
    /// </summary>
    public bool IsPinsPlace { get; init; }

    /// <summary>
    /// True inside a shell namespace (the Recycle Bin today). Entries there
    /// are backed by <c>$Recycle.Bin</c> files, so every filesystem verb is
    /// suppressed — same reason the commands themselves refuse to run.
    /// </summary>
    public bool IsReadOnlyLocation { get; init; }

    /// <summary>A panel row that is an archive itself: read-only as a place, but "Удалить" applies to the file.</summary>
    public bool IsArchiveFile { get; init; }

    public bool CanPaste { get; init; }

    /// <summary>
    /// The debug menu is on (<c>AppSettings.ShowDebugMenu</c>), so the
    /// catalog's <see cref="CustomAction.DebugOnly"/> rows are offered too.
    /// </summary>
    public bool ShowDebug { get; init; }

    /// <summary>The view of the folder on screen - its row under "Вид" is checked.</summary>
    public ViewMode View { get; init; }

    /// <summary>Why the folder on screen has that view: the caption of "Вид", the check on "Автоматически".</summary>
    public ViewReason ViewReason { get; init; } = ViewReason.Default;

    /// <summary>The order of the folder on screen - its rows under "Сортировка" are checked.</summary>
    public SortOptions Sort { get; init; } = SortOptions.Default;

    /// <summary>The order is the folder's own (<see cref="FolderRecord.Sort"/>) rather than the default one.</summary>
    public bool SortPinned { get; init; }

    /// <summary>A row on screen carries a pin: the empty space offers to select them (PLAN, "Pins", step 5).</summary>
    public bool HasPins { get; init; }


    /// <summary>Exactly one item under the cursor — the precondition for Rename / Properties.</summary>
    public bool IsSingle => Selection.Count == 1;

    /// <summary>At least one selected item is a folder — blocks "Open with".</summary>
    public bool AnyFolder => Selection.Any(e => e.IsFolderLike);

    /// <summary>
    /// Every selected item is a real directory. Shortcuts pointing at one
    /// don't count: "open in terminal" would have to resolve the link
    /// first, and nothing here does that.
    /// </summary>
    public bool AllFolders => Selection.Count > 0 && Selection.All(e => e.Kind == EntryKind.Directory);

    /// <summary>Shorthand for "real filesystem verbs are allowed here".</summary>
    public bool IsWritable => !IsReadOnlyLocation;

    /// <summary>Whether the selection may go to the batch-rename window, and why not.</summary>
    public BatchRenameKind RenameKind => BatchRenameGate.Classify(Selection);

    public bool ToolAvailable(string tool) => tool.Length == 0 || !MissingTools.Contains(tool);

    /// <summary>
    /// The listing is the Recycle Bin. Read-only like any shell namespace,
    /// but with one thing you *can* do to its contents — put them back.
    /// </summary>
    public bool IsRecycleBin { get; init; }

    /// <summary>
    /// The listing is inside an archive. Read-only like the bin, and with
    /// its own short menu: what you can do to a thing in a container you
    /// cannot write to is open it, copy it, or take it out.
    /// </summary>
    public bool IsArchive { get; init; }

    /// <summary>
    /// The listing is on a phone or a camera (PLAN Y4). Read only, and with
    /// the archive's kind of short menu: open a file, copy it, or copy it
    /// somewhere picked.
    /// </summary>
    public bool IsDevice { get; init; }

    /// <summary>
    /// Every selected item is an archive Wander can open — in an ordinary
    /// folder, which is what earns the row its "Извлечь…". Computed by the
    /// caller: which extensions count is a property of the machine, and
    /// this record stays a plain snapshot.
    /// </summary>
    public bool SelectionIsArchive { get; init; }
}
