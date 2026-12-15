using System.Collections.Specialized;
using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Interop;
using System.Windows.Threading;
using Wander.App.Controllers;
using Wander.App.Resources;
using Wander.App.Util;
using Wander.App.ViewModels;
using Wander.Core.Companions;
using Wander.Core.FileSystem;
using Wander.Core.Logging;
using Wander.Core.Persistence;
using Wander.Core.Preview;

namespace Wander.App.Views;

/// <summary>
/// Pictures on their own, full screen: one, walked with the arrow
/// keys, the wheel or the mouse's side buttons, or two side by side
/// (2026-09-24) - the one on the left stays while
/// Shift and the arrows walk the one on the right, and a plain Left or
/// Right keeps that side alone on the screen. Covers the monitor the main
/// window is on; the keyboard is its own while it is open. Each picture
/// carries its stars and the helpers' switches on its bar, and a digit
/// rates it - of two, the one under the mouse; Ctrl+Z takes it back. Delete
/// sends that picture to the bin (2026-09-25). Z zooms to 1:1 and stays
/// there until Z again; Ctrl+wheel steps the zoom, Ctrl+arrows move it
/// (2026-10-15). The pointer goes while the mouse stands still.
/// </summary>
public partial class FullscreenWindow : Window {
    /// <summary>How long a warning or an error stays over the picture.</summary>
    private const int NoticeMs = 4000;

    /// <summary>How long the mouse stands still before the pointer goes (2026-09-25).</summary>
    private const int CursorIdleMs = 1500;

    private readonly MainViewModel _vm;
    private readonly FullscreenPlan _plan;

    // What a walk of the selection goes through: the selected pictures, less
    // the ones deleted from here.
    private readonly List<FileSystemEntry> _selection;

    // The picture on the left, or alone: its pane and viewer, and where it
    // stood in the rows walked when last seen there (PictureWalk.Step).
    // The two panes swap these roles when the right one is kept (KeepSide).
    private PreviewPane _mainPane;
    private PreviewController _mainViewer;
    private int _mainStood;

    // The one on the right while the screen is split. The pane is made on
    // the first split and kept: it is a whole preview pane's worth of
    // controls, and walking the right picture must not rebuild it.
    private PreviewPane? _sidePane;
    private PreviewController? _sideViewer;
    private FileSystemEntry? _side;
    private int _sideStood;
    private ZoomLink? _zoomLink;

    // The list changed: the rows on show are looked up again, once for a burst.
    private bool _rowsPending;
    private bool _closed;

    // Alt is held and the review helpers are off the pictures meanwhile.
    private bool _peeking;

    // Takes the notice away again (OnStatusSaid).
    private DispatcherTimer? _noticeTimer;

    // A delete from here is under way (DeleteShownAsync); Delete again waits for it.
    private bool _deleting;

    // The wheel turned short of a notch so far (OnPreviewMouseWheel).
    private int _wheel;

    // Takes the pointer away once the mouse has stood still (OnPreviewMouseMove).
    private readonly DispatcherTimer _cursorTimer;

    // Where the mouse last moved to, in the window. WPF raises MouseMove for
    // a mouse that stands still too - when the picture under it changes -
    // and that must not bring the pointer back.
    private Point? _cursorAt;


    private FullscreenWindow(MainViewModel vm, FullscreenPlan plan) {
        InitializeComponent();

        _vm = vm;
        _plan = plan;
        _selection = plan.Pictures.ToList();
        _cursorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(CursorIdleMs) };
        _cursorTimer.Tick += (_, _) => HideCursor();
        Background = vm.Preview.ContentPalette.Background;
        _mainPane = PaneA;
        _mainViewer = NewViewer(_mainPane);
        Current = plan.Start;
        _mainStood = PictureWalk.IndexOf(Walked(), plan.Start.FullPath);
        ShowPicture(_mainViewer, plan.Start);
        _mainViewer.SetVisible(true);
        if (plan.Mode == FullscreenMode.Pair) {
            var second = plan.Pictures[1];
            OpenSide(second, PictureWalk.IndexOf(Walked(), second.FullPath));
        }
        UpdateTitle();
        vm.Entries.CollectionChanged += OnEntriesChanged;
        vm.Ratings.CompanionsChanged += OnRatingsWritten;
        // A pin set or taken off is a row replaced, as a star written.
        vm.PinsShown += OnRatingsWritten;
        vm.StatusSaid += OnStatusSaid;

        // Maximised on the monitor it was placed on: the owner's. Not in a
        // headless run - maximising would bring a parked window on screen.
        SourceInitialized += (_, _) => {
            if (!App.Headless) {
                WindowState = WindowState.Maximized;
            }
        };
        App.ParkIfHeadless(this);
        InterfaceTheme.Attach(this);
        Closed += (_, _) => {
            _closed = true;
            vm.Entries.CollectionChanged -= OnEntriesChanged;
            vm.Ratings.CompanionsChanged -= OnRatingsWritten;
            vm.PinsShown -= OnRatingsWritten;
            vm.StatusSaid -= OnStatusSaid;
            _noticeTimer?.Stop();
            _cursorTimer.Stop();
            StopPeeking();
            _mainViewer.Detach();
            _sideViewer?.Detach();
            _mainPane.ReleaseWebView();
            _sidePane?.ReleaseWebView();
        };
    }


    /// <summary>The picture on show - the left one of two; where the list is left when a single one closes.</summary>
    public FileSystemEntry Current { get; private set; }

    /// <summary>What is on screen now: the one picture, or the two of a pair, left first.</summary>
    public IReadOnlyList<FileSystemEntry> Shown => _side is { } side ? new[] { Current, side } : new[] { Current };


    /// <summary>Opens <paramref name="plan"/> over the monitor <paramref name="owner"/> is on.</summary>
    public static FullscreenWindow Open(FullscreenPlan plan, MainViewModel vm, Window owner) {
        var window = new FullscreenWindow(vm, plan);
        window.PlaceOver(owner);
        window.Show();

        return window;
    }


    protected override void OnPreviewKeyDown(KeyEventArgs e) {
        base.OnPreviewKeyDown(e);
        // Alt held: the pictures without the helpers' marks for as long as
        // it is, as in the main window.
        if (e.Key == Key.System && e.SystemKey is Key.LeftAlt or Key.RightAlt) {
            if (!_peeking && _vm.Helpers.AnyOn) {
                _peeking = true;
                _vm.Helpers.SetPeek(true);
            }

            return;
        }
        // The system menu's two keys: a window without a frame has nothing
        // to offer there, and its "Restore" would take the full screen apart.
        if (e.Key == Key.System && e.SystemKey is Key.Space or Key.F10) {
            e.Handled = true;

            return;
        }
        if (TryRate(e.Key)) {
            e.Handled = true;

            return;
        }
        // The pin key: the picture a digit would rate (LISTING, "Pins").
        if (_vm.IsPinKey(e.Key) && _vm.CanPinHere) {
            if (!e.IsRepeat && KeyTarget() is { } pinned) {
                _vm.TogglePin(pinned.Picture);
                pinned.Pane.FlashBar();
            }
            e.Handled = true;

            return;
        }

        var modifiers = Keyboard.Modifiers;
        // Ctrl+Z as in the main window, whose binding does not reach here: a
        // digit pressed by mistake is taken back without leaving the picture.
        if (modifiers == ModifierKeys.Control && e.Key == Key.Z) {
            if (_vm.UndoCommand.CanExecute(null)) {
                _vm.UndoCommand.Execute(null);
            }
            e.Handled = true;

            return;
        }
        // Ctrl+C: the picture a digit would rate, pixels and file (decision
        // 2026-12-10) - the main window's copy does not reach here.
        if (modifiers == ModifierKeys.Control && e.Key == Key.C) {
            if (!e.IsRepeat && KeyTarget()?.Pane.ShownPicture is { } picture) {
                _vm.CopyPictureAsync(picture).Forget(Log.Current, "CopyPicture");
            }
            e.Handled = true;

            return;
        }
        // Delete, and Shift+Delete for good, as in the list: the picture a
        // digit would rate. Once per press - a held key does not go on
        // through the folder.
        if (e.Key == Key.Delete && modifiers is ModifierKeys.None or ModifierKeys.Shift) {
            if (!e.IsRepeat) {
                _ = DeleteShownAsync(permanent: modifiers == ModifierKeys.Shift);
            }
            e.Handled = true;

            return;
        }
        // Shift and an arrow: the picture on the right - brought up beside
        // the one on show, or walked on while the left one stays.
        if (modifiers == ModifierKeys.Shift && e.Key is Key.Left or Key.Up or Key.Right or Key.Down) {
            if (MayStep(e, _side is null ? _mainViewer : _sideViewer)) {
                WalkSide(e.Key is Key.Right or Key.Down ? +1 : -1);
            }
            e.Handled = true;

            return;
        }
        // Over a zoom, Ctrl and an arrow move it a third of the screen and
        // the arrows walk, the place kept - or the other way round, as the
        // settings say (ZoomArrows, 2026-10-15). A held key goes on moving.
        if (modifiers is ModifierKeys.None or ModifierKeys.Control && e.Key is Key.Left or Key.Up or Key.Right or Key.Down
            && ZoomedPane() is { } zoomed) {
            bool moves = (modifiers == ModifierKeys.Control) == (_vm.Settings.ZoomArrows == ZoomArrows.Walk);
            if (moves) {
                zoomed.NudgeZoom(
                    e.Key switch { Key.Left => -1, Key.Right => +1, _ => 0 },
                    e.Key switch { Key.Up => -1, Key.Down => +1, _ => 0 });
                e.Handled = true;

                return;
            }
            // The keys swapped: Ctrl+arrow walks as an arrow would.
            modifiers = ModifierKeys.None;
        }
        if (modifiers != ModifierKeys.None) {
            return;
        }

        // Split, Left and Right choose the side that stays on screen, and
        // the rest of the walking keys wait: the left picture stands still
        // while the two are compared.
        bool split = _side is not null;
        switch (e.Key) {
            case Key.Escape:
            case Key.Enter:
                Close();
                e.Handled = true;
                break;

            case Key.Z:
                ToggleZoom(split);
                e.Handled = true;
                break;

            case Key.Left when split:
                CloseSide();
                e.Handled = true;
                break;

            case Key.Right when split:
                KeepSide();
                e.Handled = true;
                break;

            case Key.Right:
            case Key.Down:
            case Key.Space:
            case Key.PageDown:
                if (!split && MayStep(e, _mainViewer)) {
                    Step(+1);
                }
                e.Handled = true;
                break;

            case Key.Left:
            case Key.Up:
            case Key.Back:
            case Key.PageUp:
                if (!split && MayStep(e, _mainViewer)) {
                    Step(-1);
                }
                e.Handled = true;
                break;

            case Key.Home:
            case Key.End:
                if (!split) {
                    Step(e.Key == Key.Home ? PictureWalk.First : PictureWalk.Last);
                }
                e.Handled = true;
                break;
        }
    }


    protected override void OnPreviewKeyUp(KeyEventArgs e) {
        base.OnPreviewKeyUp(e);
        // After a chord the release of Alt comes as a plain key (MainWindow).
        var released = e.Key == Key.System ? e.SystemKey : e.Key;
        if (released is Key.LeftAlt or Key.RightAlt) {
            StopPeeking();
            // Handled, or letting go would put the window into menu mode:
            // the next key would go to a system menu nobody can see.
            e.Handled = true;
        }
        // Letting go of F10 is menu mode too, and Alt+Space the system menu
        // itself - see OnPreviewKeyDown.
        if (e.Key == Key.System && e.SystemKey is Key.Space or Key.F10) {
            e.Handled = true;
        }
    }


    /// <summary>
    /// The mouse moved: the pointer comes back, and goes again once it has
    /// stood still for <see cref="CursorIdleMs"/> - the picture is what is
    /// looked at here, as in any viewer full screen.
    /// </summary>
    protected override void OnPreviewMouseMove(MouseEventArgs e) {
        base.OnPreviewMouseMove(e);
        var at = e.GetPosition(this);
        if (_cursorAt is { } was && Math.Abs(at.X - was.X) < 1 && Math.Abs(at.Y - was.Y) < 1) {
            return;
        }

        _cursorAt = at;
        ShowCursor();
        _cursorTimer.Start();
    }


    /// <summary>
    /// The wheel walks the pictures: down to the next, up to the one before.
    /// A notch a step; a touchpad's small steps add up to one, and turning
    /// back starts the count again. With Ctrl it zooms - the pane under the
    /// mouse takes it (2026-10-15).
    /// </summary>
    protected override void OnPreviewMouseWheel(MouseWheelEventArgs e) {
        base.OnPreviewMouseWheel(e);
        if (Keyboard.Modifiers == ModifierKeys.Control) {
            return;
        }

        e.Handled = true;
        if (Math.Sign(e.Delta) != Math.Sign(_wheel)) {
            _wheel = 0;
        }
        _wheel += e.Delta;
        while (Math.Abs(_wheel) >= Mouse.MouseWheelDeltaForOneLine) {
            int by = _wheel < 0 ? +1 : -1;
            _wheel += by * Mouse.MouseWheelDeltaForOneLine;
            WalkByMouse(by);
        }
    }


    /// <summary>The mouse's back and forward buttons: the picture before and the next one.</summary>
    protected override void OnPreviewMouseDown(MouseButtonEventArgs e) {
        base.OnPreviewMouseDown(e);
        if (e.ChangedButton is MouseButton.XButton1 or MouseButton.XButton2) {
            e.Handled = true;
            WalkByMouse(e.ChangedButton == MouseButton.XButton2 ? +1 : -1);
        }
    }


    protected override void OnActivated(EventArgs e) {
        base.OnActivated(e);
        _cursorTimer.Start();
    }


    /// <summary>
    /// Opened from the keyboard, over a mouse that stands still (2026-10-07):
    /// the pointer goes at once, a tooltip the gallery had up under it goes
    /// too - it is a window over every other - and the mouse is looked up
    /// again, or WPF would go on taking it for over the main window and leave
    /// the pointer as it was until it moved.
    /// </summary>
    protected override void OnContentRendered(EventArgs e) {
        base.OnContentRendered(e);
        CloseToolTips();
        _cursorAt = Mouse.GetPosition(this);
        HideCursor();
        Mouse.Synchronize();
    }


    /// <summary>
    /// Alt+Tab with Alt held: the key-up lands in another window, so the
    /// marks would stay off. The pointer is back while another window has
    /// the keyboard.
    /// </summary>
    protected override void OnDeactivated(EventArgs e) {
        base.OnDeactivated(e);
        StopPeeking();
        ShowCursor();
    }


    /// <summary>Puts the window over the monitor <paramref name="owner"/> is on, before it is shown.</summary>
    private void PlaceOver(Window owner) {
        Owner = owner;
        WindowStartupLocation = WindowStartupLocation.Manual;
        Left = owner.Left + 20;
        Top = owner.Top + 20;
    }

    /// <summary>A viewer for <paramref name="pane"/>: the window's helpers, stars that write to its own picture, the rows walked to decode ahead from.</summary>
    private PreviewController NewViewer(PreviewPane pane) {
        var viewer = _vm.NewPictureViewer(Walked);
        viewer.PropertyChanged += OnViewerChanged;
        pane.DataContext = viewer;
        // Nothing to show yet: see OnViewerChanged.
        pane.Opacity = 0;

        return viewer;
    }

    /// <summary>What the arrow keys walk: the list, or only the pictures selected.</summary>
    private IReadOnlyList<FileSystemEntry> Walked() {
        return _plan.Mode == FullscreenMode.Selection ? _selection : _vm.Entries;
    }

    /// <summary>The row as the list has it now: a walked selection keeps the rows it was opened with, and a star written since made new ones.</summary>
    private FileSystemEntry Fresh(FileSystemEntry row) {
        return _vm.Ratings.FindInSource(row.FullPath) ?? row;
    }

    /// <summary>
    /// Whether a walking key moves on now. A press always does; a held key
    /// waits until the picture it stands on is up (2026-10-08): nothing but
    /// the picture is on screen here, so one passed over undecoded is never
    /// seen. The pictures flicker by at the pace they decode.
    /// </summary>
    private static bool MayStep(KeyEventArgs e, PreviewController? viewer) {
        return !e.IsRepeat || viewer is null || viewer.IsSettled;
    }

    /// <summary>The picture on the left, or alone, to the next one the given way (<see cref="PictureWalk.Step"/>); at an end it stays.</summary>
    private void Step(int by) {
        var rows = Walked();
        int to = PictureWalk.Step(rows, Current.FullPath, _mainStood, by);
        if (to < 0) {
            return;
        }

        _mainStood = to;
        Current = Fresh(rows[to]);
        ShowPicture(_mainViewer, Current);
        UpdateTitle();
    }

    /// <summary>
    /// Shift and an arrow. One picture on show: the screen splits, and the
    /// next one the given way comes up on the right. Split: the right one
    /// walks on, past the left one. At an end nothing moves.
    /// </summary>
    private void WalkSide(int by) {
        var rows = Walked();
        int to = _side is { } side
            ? PictureWalk.Step(rows, side.FullPath, _sideStood, by, skip: Current.FullPath)
            : PictureWalk.Step(rows, Current.FullPath, _mainStood, by);
        if (to < 0) {
            return;
        }

        if (_side is null) {
            OpenSide(Fresh(rows[to]), to);
        } else {
            ShowSide(Fresh(rows[to]), to);
        }
    }

    /// <summary>Splits the screen: <paramref name="entry"/> on the right, the picture on show stays on the left.</summary>
    private void OpenSide(FileSystemEntry entry, int stood) {
        if (_sidePane is null || _sideViewer is null) {
            _sidePane = new PreviewPane { PictureMargin = new Thickness(0), BarPinned = true };
            _sideViewer = NewViewer(_sidePane);
            Room.Children.Add(_sidePane);
            // A held zoom looks at the same place of both, while there are two.
            _zoomLink = PreviewPane.Link(_mainPane, _sidePane, () => _side is not null);
            // The mouse down by either bar brings up both (2026-09-24): the
            // stars and the levels of the two are read side by side. The two
            // panes themselves, not the roles - KeepSide swaps those.
            var first = _mainPane;
            var second = _sidePane;
            first.BarReached += (_, reached) => second.ReachBarWith(reached);
            second.BarReached += (_, reached) => first.ReachBarWith(reached);
        }

        ShowSide(entry, stood);
        _sideViewer.SetVisible(true);
        Place();
    }

    private void ShowSide(FileSystemEntry entry, int stood) {
        _side = entry;
        _sideStood = stood;
        // Another pair: whatever lined the last one up was about that one.
        _zoomLink?.Reset();
        ShowPicture(_sideViewer!, entry);
        UpdateTitle();
    }

    /// <summary>Back to one picture, the left one: the right one goes, and its viewer lets go of its file.</summary>
    private void CloseSide() {
        _side = null;
        _zoomLink?.Reset();
        _sideViewer?.SetVisible(false);
        Place();
        UpdateTitle();
    }

    /// <summary>
    /// The right picture alone. The panes swap roles rather than pictures:
    /// the right one is on screen and decoded already, and loaded into the
    /// left pane instead it would come up only after the left picture had
    /// shown full screen for a moment.
    /// </summary>
    private void KeepSide() {
        if (_side is not { } side || _sidePane is null || _sideViewer is null) {
            return;
        }

        (_mainPane, _sidePane) = (_sidePane, _mainPane);
        (_mainViewer, _sideViewer) = (_sideViewer, _mainViewer);
        _mainStood = _sideStood;
        Current = side;
        CloseSide();
    }

    /// <summary>The left, or only, picture in the first column; the right one in the second, while there is one.</summary>
    private void Place() {
        bool split = _side is not null;
        Grid.SetColumn(_mainPane, 0);
        _mainPane.BorderThickness = new Thickness(0);
        _mainPane.Visibility = Visibility.Visible;
        if (_sidePane is not null) {
            Grid.SetColumn(_sidePane, 1);
            // The line between the two is the right pane's own border.
            _sidePane.BorderThickness = new Thickness(1, 0, 0, 0);
            _sidePane.Visibility = split ? Visibility.Visible : Visibility.Collapsed;
        }
        SecondColumn.Width = split ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
    }

    private static void ShowPicture(PreviewController viewer, FileSystemEntry entry) {
        viewer.SetSelection(new[] { entry });
        viewer.SetPrimary(entry);
    }

    private void UpdateTitle() {
        Title = _side is { } side ? string.Format(Strings.CompareTitlePair, Current.Name, side.Name) : Current.Name;
    }

    /// <summary>
    /// 0..5 set that many stars, Shift + 1..5 a colour label and Shift + 0
    /// takes it off - the gallery's keys, here for the picture on show; of
    /// two, for the one under the mouse.
    /// </summary>
    private bool TryRate(Key key) {
        var modifiers = Keyboard.Modifiers;
        bool colour = modifiers == ModifierKeys.Shift;
        if (modifiers != ModifierKeys.None && !colour) {
            return false;
        }

        int digit = key switch {
            >= Key.D0 and <= Key.D5 => key - Key.D0,
            >= Key.NumPad0 and <= Key.NumPad5 when !colour => key - Key.NumPad0,
            _ => -1,
        };
        if (digit < 0) {
            return false;
        }

        if (KeyTarget() is { } rated) {
            _vm.RatePicture(rated.Picture, colour ? RatingField.ColorLabel : RatingField.Rank, digit);
            // The bar comes up with the key, whatever it changed: what was
            // set is seen - and so is a rating that already was the one
            // pressed, or one that could not be written.
            rated.Pane.FlashBar();
        }

        return true;
    }

    /// <summary>
    /// Z: the 1:1 zoom that stays until Z again (2026-09-24). A zoom on
    /// anywhere goes off - both pictures of a pair, whichever the mouse is
    /// over; otherwise it comes on on the picture under the mouse, or the
    /// left one, and the other follows it.
    /// </summary>
    private void ToggleZoom(bool split) {
        var side = split ? _sidePane : null;
        var pane = _mainPane.IsZoomed ? _mainPane
            : side is { IsZoomed: true } ? side
            : side is { IsMouseOver: true } ? side
            : _mainPane;
        // The pointer hidden, the mouse says nothing about where to look: the
        // spot the settings name (2026-10-08).
        if (ForceCursor && !pane.IsZoomed) {
            _ = pane.ZoomToSpotAsync(_vm.Settings.ZoomSpot);
        } else {
            pane.ToggleZoom();
        }
    }

    /// <summary>
    /// A walk by the mouse - the wheel, the side buttons (2026-10-08) - goes
    /// as the arrows: with Shift the right one of two; of two without it,
    /// nothing moves, as Down and Space do not.
    /// </summary>
    private void WalkByMouse(int by) {
        if (Keyboard.Modifiers == ModifierKeys.Shift) {
            WalkSide(by);
        } else if (_side is null) {
            Step(by);
        }
    }

    /// <summary>The pane whose picture is zoomed in, the left one first; of a pair, its move carries the other along. Null when neither is.</summary>
    private PreviewPane? ZoomedPane() {
        return _mainPane.IsZoomed ? _mainPane
            : _side is not null && _sidePane is { IsZoomed: true } side ? side
            : null;
    }

    /// <summary>What a digit rates or Delete takes, and on which pane: the picture on show; of two, the one the mouse is over, none when it is over neither.</summary>
    private (FileSystemEntry Picture, PreviewPane Pane)? KeyTarget() {
        if (_side is not { } side || _sidePane is not { } sidePane) {
            return (Current, _mainPane);
        }

        return _mainPane.IsMouseOver ? (Current, _mainPane)
            : sidePane.IsMouseOver ? (side, sidePane)
            : null;
    }

    /// <summary>
    /// Delete and Shift+Delete (2026-09-25): the picture a key is about goes,
    /// the way the list's own Delete takes it (<see cref="MainViewModel.DeletePictureAsync"/>).
    /// Of two, the other one stays alone on screen, as Left and Right leave
    /// one. Alone, the walk goes on to the next picture - to the one before
    /// when it was the last, the list's own rule (CurrentRowFallback) - and
    /// the window closes when there is none. A picture walked away from
    /// while the delete ran is not followed.
    /// </summary>
    private async Task DeleteShownAsync(bool permanent) {
        if (_deleting || KeyTarget() is not { } aimed) {
            return;
        }

        _deleting = true;
        try {
            var picture = aimed.Picture;
            if (!await _vm.DeletePictureAsync(picture, permanent) || _closed) {
                return;
            }

            _selection.RemoveAll(e => IsSamePath(e.FullPath, picture.FullPath));
            if (_side is { } side) {
                if (IsSamePath(Current.FullPath, picture.FullPath)) {
                    KeepSide();
                } else if (IsSamePath(side.FullPath, picture.FullPath)) {
                    CloseSide();
                }

                return;
            }
            if (!IsSamePath(Current.FullPath, picture.FullPath)) {
                return;
            }

            var rows = Walked();
            int to = PictureWalk.Step(rows, picture.FullPath, _mainStood, +1);
            if (to < 0) {
                to = PictureWalk.Step(rows, picture.FullPath, _mainStood, -1);
            }
            if (to < 0) {
                Close();

                return;
            }

            _mainStood = to;
            Current = Fresh(rows[to]);
            ShowPicture(_mainViewer, Current);
            UpdateTitle();
        } finally {
            _deleting = false;
        }
    }

    /// <summary>The pointer as the picture under it has it - the magnifier over one that zooms.</summary>
    private void ShowCursor() {
        _cursorTimer.Stop();
        ForceCursor = false;
        ClearValue(CursorProperty);
    }

    /// <summary>The mouse has stood still: no pointer over the pictures, whatever they ask for, until it moves.</summary>
    private void HideCursor() {
        _cursorTimer.Stop();
        Cursor = Cursors.None;
        ForceCursor = true;
    }

    /// <summary>
    /// Every tooltip on screen closed. A tooltip is a popup of its own, and
    /// only those are looked through - a window's tree is not.
    /// </summary>
    private static void CloseToolTips() {
        foreach (var source in PresentationSource.CurrentSources.OfType<HwndSource>()) {
            if (source.RootVisual is { } root and not Window && ListVisuals.FindDescendant<ToolTip>(root) is { IsOpen: true } tip) {
                tip.IsOpen = false;
            }
        }
    }

    private static bool IsSamePath(string a, string b) {
        return string.Equals(a, b, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// A viewer's picture came, or went. A pane is see-through while its
    /// viewer has nothing to show: a fresh one's first decode would
    /// otherwise put "select a file" up for a moment first - unless the
    /// decode is slow enough for the spinner. And the RAW switch pressed on
    /// either picture: the other follows it, and so does the main pane - it
    /// is one mode.
    /// </summary>
    private void OnViewerChanged(object? sender, PropertyChangedEventArgs e) {
        if (sender is not PreviewController viewer) {
            return;
        }

        switch (e.PropertyName) {
            case nameof(PreviewController.Kind):
            case nameof(PreviewController.IsLoading):
                var pane = ReferenceEquals(viewer, _mainViewer) ? _mainPane : _sidePane;
                if (pane is not null) {
                    pane.Opacity = viewer.Kind != PreviewKind.None || viewer.IsLoading ? 1 : 0;
                }
                break;

            case nameof(PreviewController.ShowRawDecode):
                bool raw = viewer.ShowRawDecode;
                _mainViewer.ShowRawDecode = raw;
                if (_sideViewer is not null) {
                    _sideViewer.ShowRawDecode = raw;
                }
                _vm.Preview.ShowRawDecode = raw;
                break;
        }
    }

    private void OnEntriesChanged(object? sender, NotifyCollectionChangedEventArgs e) {
        ScheduleRefresh();
    }

    /// <summary>
    /// A rating was written. The list says so too, but not about a row the
    /// rating filter hides and goes on hiding: a picture already out of the
    /// filter, rated again, changes nothing on the list.
    /// </summary>
    private void OnRatingsWritten(object? sender, EventArgs e) {
        ScheduleRefresh();
    }

    /// <summary>Once for a burst: a rating written is a row replaced and a companion changed.</summary>
    private void ScheduleRefresh() {
        if (_rowsPending) {
            return;
        }

        _rowsPending = true;
        _ = Dispatcher.BeginInvoke(DispatcherPriority.Background, RefreshRows);
    }

    /// <summary>
    /// The pictures on show again as the list has them now. A star written
    /// from here comes back as a new row, and the stars on the picture's bar
    /// are read from it - the same file, so nothing is decoded again. A row
    /// the rating filter hid is found all the same.
    /// </summary>
    private void RefreshRows() {
        _rowsPending = false;
        if (_closed) {
            return;
        }

        if (_vm.Ratings.FindInSource(Current.FullPath) is { } main && !ReferenceEquals(main, Current)) {
            Current = main;
            ShowPicture(_mainViewer, main);
        }
        if (_side is { } side && _sideViewer is not null
            && _vm.Ratings.FindInSource(side.FullPath) is { } fresh && !ReferenceEquals(fresh, side)) {
            _side = fresh;
            ShowPicture(_sideViewer, fresh);
        }

        var rows = Walked();
        int at = PictureWalk.IndexOf(rows, Current.FullPath);
        if (at >= 0) {
            _mainStood = at;
        }
        if (_side is not null) {
            at = PictureWalk.IndexOf(rows, _side.FullPath);
            if (at >= 0) {
                _sideStood = at;
            }
        }
    }

    private void StopPeeking() {
        if (_peeking) {
            _peeking = false;
            _vm.Helpers.SetPeek(false);
        }
    }

    /// <summary>
    /// A line for the status bar, which this window covers: a warning or an
    /// error is said here for a few seconds - a rating that could not be
    /// written, an undo that failed. News is not: the bar shows the stars.
    /// </summary>
    private void OnStatusSaid(object? sender, StatusLine line) {
        if (line.Severity == StatusSeverity.Info) {
            return;
        }
        if (!Dispatcher.CheckAccess()) {
            _ = Dispatcher.BeginInvoke(() => OnStatusSaid(sender, line));

            return;
        }
        if (_closed) {
            return;
        }

        if (_noticeTimer is null) {
            _noticeTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(NoticeMs) };
            _noticeTimer.Tick += (_, _) => {
                _noticeTimer.Stop();
                Notice.Visibility = Visibility.Collapsed;
            };
        }

        NoticeText.Text = line.Text;
        Notice.Visibility = Visibility.Visible;
        _noticeTimer.Stop();
        _noticeTimer.Start();
    }
}
