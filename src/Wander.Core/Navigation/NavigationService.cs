using Wander.Core.FileSystem;
using Wander.Core.Pins;
using Wander.Core.Shell;

namespace Wander.Core.Navigation;

/// <summary>
/// Browser-style back/forward navigation. Each entry carries a
/// <see cref="NavigationSource"/> so consumers (the tree expander, the
/// preview pane, …) can react differently based on how the user got there
/// — see <see cref="CurrentSource"/>.
/// </summary>
public sealed class NavigationService {
    private readonly List<NavigationEntry> _history = new();
    private int _cursor = -1;


    public string? Current => _cursor >= 0 ? _history[_cursor].Path : null;

    /// <summary>
    /// Source of the current entry. Null only when nothing has been
    /// navigated to yet. Updated on every <see cref="NavigateTo"/>,
    /// <see cref="GoBack"/>, <see cref="GoForward"/>, <see cref="GoUp"/>.
    /// </summary>
    public NavigationSource? CurrentSource => _cursor >= 0 ? _history[_cursor].Source : null;

    public bool CanGoBack => _cursor > 0;
    public bool CanGoForward => _cursor >= 0 && _cursor < _history.Count - 1;
    public bool CanGoUp => Current is not null && ParentOf(Current) is { Length: > 0 };

    public event EventHandler<string?>? CurrentChanged;


    public void NavigateTo(string path, NavigationSource source = NavigationSource.External) {
        if (string.IsNullOrWhiteSpace(path)) {
            throw new ArgumentException("Path cannot be empty", nameof(path));
        }

        if (Current == path) {
            return;
        }

        // Replacing the forward tail: anything to the right of the cursor
        // disappears once a new navigation diverges from history.
        if (_cursor < _history.Count - 1) {
            _history.RemoveRange(_cursor + 1, _history.Count - _cursor - 1);
        }

        _history.Add(new NavigationEntry(path, Inherit(source)));
        _cursor = _history.Count - 1;
        RaiseChanged();
    }

    public string? GoBack() {
        if (!CanGoBack) {
            return null;
        }
        _cursor--;
        RaiseChanged();
        return Current;
    }

    public string? GoForward() {
        if (!CanGoForward) {
            return null;
        }
        _cursor++;
        RaiseChanged();
        return Current;
    }

    /// <summary>
    /// Navigate to the parent of the current folder. Inherits the current
    /// entry's source — going Up while browsing a bookmark stays "in
    /// bookmarks context" until the path leaves all known bookmark
    /// subtrees, at which point the expand-on-navigate fallback in the
    /// view model takes over.
    /// </summary>
    /// <summary>
    /// One level up: the folder's parent; from one folder's pins - all the
    /// pins, from all of them - nowhere (PinsPlace).
    /// </summary>
    private static string? ParentOf(string path) {
        if (PinsPlace.Is(path)) {
            return PinsPlace.FolderOf(path) is null ? null : ShellPaths.Pins;
        }

        return Path.GetDirectoryName(path);
    }

    public string? GoUp() {
        if (Current is null) {
            return null;
        }

        var parent = ParentOf(Current);
        if (string.IsNullOrEmpty(parent)) {
            return null;
        }

        NavigateTo(parent, CurrentSource ?? NavigationSource.External);
        return Current;
    }


    /// <summary>
    /// A folder moved or was renamed by Wander itself: every entry of the
    /// history that pointed at it, or inside it, now points at the new
    /// place - "Back" must not lead into a folder that is gone because we
    /// moved it. True when the current entry was among them; then
    /// <see cref="CurrentChanged"/> has been raised, and the listing goes
    /// on where the folder is now.
    /// </summary>
    public bool RewritePaths(string oldRoot, string newRoot) {
        bool currentChanged = false;
        for (int i = 0; i < _history.Count; i++) {
            if (PathRewrite.Under(_history[i].Path, oldRoot, newRoot) is not { } moved) {
                continue;
            }

            _history[i] = _history[i] with { Path = moved };
            currentChanged |= i == _cursor;
        }

        if (currentChanged) {
            RaiseChanged();
        }

        return currentChanged;
    }

    /// <summary>
    /// The open folder is in another panel from now on: a drop on a row of
    /// that one moved it there. Raises nothing - the move's
    /// <see cref="RewritePaths"/>, which comes next, does.
    /// </summary>
    public void SetCurrentSource(NavigationSource source) {
        if (_cursor >= 0) {
            _history[_cursor] = _history[_cursor] with { Source = source };
        }
    }


    /// <summary>
    /// A step taken off the panels - into a folder of the list, a drag held
    /// over one, the address bar and its crumbs, "open file location" -
    /// stays in the bookmarks when the current folder was opened from them.
    /// The panels put the place where the source says (PanelRules, P-10) and
    /// fall back to the drives by themselves once the path leaves every
    /// bookmark. Until 2026-09-29 only the list's Enter kept it, in the view
    /// model: a drag held over a subfolder of a bookmark opened the drives
    /// tree down to it, and Up and Enter from there inherited the drives.
    /// </summary>
    private NavigationSource Inherit(NavigationSource source) {
        bool offThePanels = source is NavigationSource.RightPane or NavigationSource.Address or NavigationSource.External;

        return offThePanels && CurrentSource == NavigationSource.Bookmark ? NavigationSource.Bookmark : source;
    }

    private void RaiseChanged() {
        CurrentChanged?.Invoke(this, Current);
    }
}
