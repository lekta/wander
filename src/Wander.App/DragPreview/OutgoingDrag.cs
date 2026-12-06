using System.IO;
using System.Windows;
using System.Windows.Input;
using Wander.App.Converters;
using Wander.App.Resources;
using Wander.Core;
using Wander.Core.Actions;
using Wander.Core.FileSystem;
using Wander.Core.Icons;
using Wander.Core.Shell;

namespace Wander.App.DragPreview;

/// <summary>
/// A drag that started in Wander, for as long as it lasts: the plaque that
/// follows the cursor, the cursor itself, and what both of them say about
/// where the drop would land.
///
/// <para>
/// The gesture that <em>starts</em> a drag belongs to whatever the user
/// grabbed — the file list or a tree row — and stays there. Running the
/// drag does not: the preview window, the effect calculation and the
/// wording are one pipeline shared by every source, and a window is not
/// where it belongs.
/// </para>
///
/// <para>
/// Where a drop would land is <see cref="DropTargetController"/>'s answer,
/// not ours: this type only reads it. The one thing it cannot see for
/// itself is the bookmarks strip lighting up, which the window owns and
/// reports through <c>refreshOnFinish</c>.
/// </para>
/// </summary>
public sealed class OutgoingDrag {
    /// <summary>What a drag off a device carries instead of files: a format only Wander knows.</summary>
    private const string DeviceDragFormat = "Wander.DeviceDrag";

    private readonly DropTargetController _drops;
    private readonly Action _clearBookmarkTarget;

    private DragPreviewWindow? _preview;
    private int _pathCount;
    private string? _firstName;
    private string? _counted;
    private bool _rightButton;


    /// <param name="drops">Where a drop would land, and what it would do.</param>
    /// <param name="clearBookmarkTarget">
    /// Puts the bookmarks strip back to idle when the drag ends. Owned by
    /// the window, because the strip is part of its chrome.
    /// </param>
    public OutgoingDrag(DropTargetController drops, Action clearBookmarkTarget) {
        _drops = drops;
        _clearBookmarkTarget = clearBookmarkTarget;
    }


    /// <summary>
    /// Runs one drag from <paramref name="src"/> and returns when the user
    /// has let go. Blocking is not ours to choose — WPF's
    /// <c>DoDragDrop</c> pumps its own message loop until the drop.
    /// </summary>
    /// <param name="rightButton">
    /// The drag is held by the right mouse button: the drop opens a menu
    /// instead of acting, so the plaque names no verb.
    /// </param>
    /// <param name="counted">
    /// Several items, named as narrowly as they allow - "3 CR3"
    /// (<see cref="CountCaption"/>); without it they are only counted.
    /// </param>
    public void Run(DependencyObject src, string[] paths, string[] payload, bool rightButton = false, string? counted = null) {
        // A phone or a camera itself is nothing to carry - only what is on it
        // (PLAN Y4b).
        if (payload.Any(p => DevicePath.Is(p) && !DevicePath.IsInside(p))) {
            return;
        }

        _pathCount = paths.Length;
        _firstName = NameShown.Of(Path.GetFileName(paths[0].TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)));
        _counted = counted ?? CountCaption.Items(paths.Length);
        _rightButton = rightButton;
        _drops.Clear();

        var preview = new DragPreviewWindow();
        preview.SetIcon(IconConverter.Load(paths[0], IconSize.Normal));
        preview.SetCount(paths.Length);
        // What is in hand, and nothing about what would happen to it: the
        // cursor has not been anywhere yet. The first GiveFeedback re-words
        // this within a frame, but the plaque is on screen before then —
        // long enough to be read on the first drag of a session, when the
        // window and the icon are still being made.
        preview.SetAction(DragAction.Forbidden, DescribeDragged(paths.Length), null);
        preview.Show();
        preview.MoveToCursor();
        _preview = preview;

        var feedback = new GiveFeedbackEventHandler(OnGiveFeedback);
        System.Windows.DragDrop.AddGiveFeedbackHandler(src, feedback);

        try {
            // Out of an archive the payload is not a file list anybody can
            // open, and the shell's own object goes instead (see
            // ShellPayload). Copy is then the only effect offered: a Move
            // would be asking the source to delete the entry afterwards,
            // and nothing writes into an archive.
            //
            // With sidecars in the payload the shell's object goes too, its
            // file list narrowed to what the user picked up: Explorer reads
            // the id list and takes the sidecars along, an image editor
            // reads the file list and is not handed an icon.png.meta it can
            // only refuse. Our own drop side finds the sidecars on disk
            // again (GroupPathsWithCompanions) and needs nothing more.
            //
            // Off a phone or a camera nothing goes out at all: the shell's
            // object over a big folder there takes minutes to build, on this
            // thread (FILEOPS, decision 2026-12-06). The drag carries a
            // format nobody else reads, and lands only in Wander, by
            // InFlightPaths.
            bool fromDevice = payload.Any(DevicePath.Is);
            bool fromArchive = !fromDevice && payload.Any(Containers.Inside);
            var shell = fromDevice ? new DataObject(DeviceDragFormat, string.Empty)
                : fromArchive ? ShellPayload(payload)
                : payload.Length > paths.Length ? ShellPayload(payload, fileList: paths)
                : null;
            bool withoutFileList = fromDevice || (fromArchive && shell is not null);
            var data = shell ?? new DataObject(DataFormats.FileDrop, payload);
            var effects = withoutFileList
                ? DragDropEffects.Copy
                : DragDropEffects.Copy | DragDropEffects.Move | DragDropEffects.Link;
            InFlightPaths = withoutFileList ? payload : null;
            InFlightRightButton = rightButton;
            System.Windows.DragDrop.DoDragDrop(src, data, effects);
        } catch {
            // drop target may throw on rejection — ignore.
        } finally {
            InFlightPaths = null;
            InFlightRightButton = false;
            System.Windows.DragDrop.RemoveGiveFeedbackHandler(src, feedback);
            _drops.Clear();
            _clearBookmarkTarget();
            preview.Close();
            _preview = null;
        }
    }


    /// <summary>
    /// The paths of the drag in progress, for the one kind of drag whose
    /// data object cannot say: a drag out of an archive carries the shell's
    /// object and no file list, because the receiver is meant to ask the
    /// shell for the bytes. Our own drop targets are that receiver too, and
    /// they want paths, not bytes - and nothing can be added to a wrapped
    /// OLE object after the fact. Set for the duration of
    /// <c>DoDragDrop</c>, which pumps on this thread, so a drop target
    /// reading it is by definition inside the same drag; null for an
    /// ordinary drag, whose payload names its files itself.
    /// </summary>
    public static IReadOnlyList<string>? InFlightPaths { get; private set; }

    /// <summary>
    /// The drag in progress is held by the right mouse button. Read by the
    /// drop side, which then opens a menu instead of acting: the data
    /// object cannot say, and the key state a drop reports has the button
    /// released already. Set for the duration of <c>DoDragDrop</c>, like
    /// <see cref="InFlightPaths"/>.
    /// </summary>
    public static bool InFlightRightButton { get; private set; }


    /// <summary>
    /// The shell's data object for <paramref name="payload"/>, wrapped so
    /// WPF can carry it, or null when the shell would not build one. Out of
    /// an archive what is in it - item ids, and for a zip a file-group
    /// descriptor - is what the receiver asks the shell to unpack; a
    /// <c>CF_HDROP</c> naming the same entries would have it report a file
    /// that is not there. For files with sidecars <paramref name="fileList"/>
    /// is what the <c>CF_HDROP</c> inside names instead of the whole
    /// payload (<c>IShellNamespace.CreateDataObject</c>).
    /// </summary>
    private static DataObject? ShellPayload(string[] payload, string[]? fileList = null) {
        var shellObject = ServiceLocator.TryGet<IShellNamespace>()?.CreateDataObject(payload, fileList);

        return shellObject is null ? null : new DataObject(shellObject);
    }


    /// <summary>
    /// Re-reads the target and re-words the plaque. Called on every mouse
    /// move during the drag, and by the window whenever the bookmarks strip
    /// takes or gives up the drag — that is a change of target the mouse
    /// does not report.
    /// </summary>
    public void UpdateForCurrentTarget() {
        if (_preview is null) {
            return;
        }

        DragAction action;
        string desc;
        string? targetText = null;
        int count = _pathCount;

        // Dropping into the bookmarks region is not a file operation at all,
        // so none of the copy/move/link vocabulary applies. Without this the
        // plaque kept showing whatever the last real target had offered —
        // "Переместить … в Downloads" while hovering the bookmarks strip.
        if (_drops.IsBookmarkTarget) {
            Show();
            _preview.SetAction(DragAction.Link, FormatBookmarkDesc(count), null);

            return;
        }

        // Out over another application - a window to drop a photograph
        // into, the taskbar button of the program that should open it.
        // Nothing here has an opinion about that: whether the drop is taken
        // is the other program's answer, and it gives it through the
        // system's own cursor. The plaque stays, because "what am I
        // holding" is still worth showing, and says only that.
        if (!CursorIsOverWander()) {
            Show();
            _preview.SetAction(DragAction.None, DescribeDragged(count), null);

            return;
        }

        if (_drops.Effect == DragDropEffects.None || _drops.Target is null) {
            // Nothing would happen on release. Three sub-cases:
            //  • Self-drop with a specific reason ("into own subfolder", …)
            //    *and* a folder the user actually aimed at — that reason is
            //    worth saying loudly, because they pointed at that folder.
            //  • The refusal is against the fallback target, i.e. the folder
            //    already being listed. Dragging a file across its own list
            //    passes over its neighbours, not over a drop target, and
            //    "… уже лежит в …" there is scolding someone for a gesture
            //    they have not made yet. The plaque stays — you have to be
            //    able to see what you picked up — but it only names it.
            //  • Nothing useful under the cursor (column header, scrollbar,
            //    splitter) — the system's no-drop cursor is enough, and a
            //    red "Cannot drop here" plaque hovering over a perfectly
            //    valid neighbouring folder is just noise. Hide the preview.
            if (IsNeutralDropTarget()) {
                Show();
                action = DragAction.None;
                desc = DescribeDragged(count);
            } else if (_drops.SelfDropReason != SelfDropReason.None && _drops.Target is not null) {
                Show();
                action = DragAction.Forbidden;
                desc = PathSafety.FormatReason(_drops.SelfDropReason, _drops.SelfDropOffender, _drops.Target);
            } else {
                Hide();

                return;
            }
        } else if (_rightButton) {
            // The verb is picked from a menu on release: the plaque names
            // what is in hand and what it is over, and promises nothing.
            Show();
            action = DragAction.None;
            desc = DescribeDragged(count);
            targetText = string.Format(Strings.DragTarget, FormatTarget(_drops.Target));
        } else {
            Show();
            action = _drops.Effect switch {
                DragDropEffects.Move => DragAction.Move,
                DragDropEffects.Link => DragAction.Link,
                _ => DragAction.Copy,
            };
            string verb = action switch {
                DragAction.Move => Strings.DragMove,
                DragAction.Link => Strings.DragLink,
                _ => Strings.DragCopy,
            };
            desc = $"{verb} {DescribeDragged(count)}";
            targetText = string.Format(Strings.DragTarget, FormatTarget(_drops.Target));
        }

        _preview.SetAction(action, desc, targetText);
    }


    private void OnGiveFeedback(object sender, GiveFeedbackEventArgs e) {
        // Keep the system's Copy/Move/None cursor in addition to our
        // preview — except while the cursor is still over the list the drag
        // started in. There the system would draw the "no entry" sign,
        // which is a verdict on a gesture nobody has made yet: let go and
        // the file simply stays where it was. Plain arrow instead.
        if (IsNeutralDropTarget()) {
            e.UseDefaultCursors = false;
            Mouse.SetCursor(Cursors.Arrow);
            e.Handled = true;
        } else {
            e.UseDefaultCursors = true;
        }

        if (_preview is null) {
            return;
        }
        _preview.MoveToCursor();
        UpdateForCurrentTarget();
    }


    /// <summary>
    /// The cursor is over a drop surface that would refuse, but only
    /// because the target fell back to the folder already being listed —
    /// dragging across a file's own neighbours. Nothing is wrong, nothing
    /// is offered, and neither the cursor nor the plaque should say
    /// otherwise.
    /// </summary>
    private bool IsNeutralDropTarget() {
        return _drops.SelfDropReason != SelfDropReason.None
            && _drops.Target is not null
            && _drops.TargetIsFallback
            && CursorIsOverWander();
    }


    /// <summary>
    /// Is the cursor still over one of our own windows?
    ///
    /// <para>
    /// Everything <see cref="DropTargetController"/> knows was learned from
    /// a <c>DragOver</c>, and those stop arriving the moment the cursor
    /// leaves the application — so its last answer goes on standing while
    /// the drag is somewhere else entirely. Acting on it out there is how a
    /// drag over the taskbar ended up drawing our own plain arrow over
    /// another program's refusal, and a plaque about a folder in Wander
    /// over a window that has nothing to do with it.
    /// </para>
    /// </summary>
    private static bool CursorIsOverWander() {
        if (!NativeMethods.GetCursorPos(out var pt)) {
            return true;
        }

        var hwnd = NativeMethods.WindowFromPoint(pt);
        if (hwnd == IntPtr.Zero) {
            return false;
        }

        _ = NativeMethods.GetWindowThreadProcessId(hwnd, out uint owner);

        return owner == (uint)Environment.ProcessId;
    }


    private void Show() {
        if (_preview is { Visibility: not Visibility.Visible } p) {
            p.Visibility = Visibility.Visible;
        }
    }

    private void Hide() {
        if (_preview is { Visibility: Visibility.Visible } p) {
            p.Visibility = Visibility.Hidden;
        }
    }


    private static string FormatTarget(string path) {
        string trimmed = path.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        string name = Path.GetFileName(trimmed);

        return NameShown.Of(string.IsNullOrEmpty(name) ? path : name);
    }


    /// <summary>What is in hand: the file's name, or how many of them and of what.</summary>
    private string DescribeDragged(int count) {
        return count == 1
            ? string.Format(Strings.DragOneItem, _firstName)
            : _counted ?? string.Empty;
    }


    private string FormatBookmarkDesc(int count) {
        return string.Format(Strings.DragAddToBookmarks, DescribeDragged(count));
    }
}
