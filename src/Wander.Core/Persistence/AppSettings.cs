using Wander.Core.Actions;
using Wander.Core.Appearance;
using Wander.Core.Companions;
using Wander.Core.FileSystem;
using Wander.Core.Folders;
using Wander.Core.Localization;
using Wander.Core.Pins;

namespace Wander.Core.Persistence;

/// <summary>
/// User-tunable preferences. Distinct from <see cref="AppState"/> session
/// fields (last folder, expanded tree, window geometry) — those describe
/// "where the user left off", while <see cref="AppSettings"/> describes
/// "how the user wants Wander to behave". Both are persisted together in
/// <c>state.json</c> for now; can split into a separate file later if the
/// settings record grows.
///
/// Default values represent the out-of-the-box behaviour: paranoid about
/// deletes, hides Windows hidden/system files (Explorer-parity), no
/// developer Debug menu (since 0.5.0: the build goes to ordinary users).
/// LargeIcons defaults match the values that lived inline in
/// MainWindow.xaml before this record existed.
/// </summary>
public sealed record AppSettings {
    // --- General -------------------------------------------------------
    /// <summary>Restore the last folder on launch instead of going to the working folder (2026-09-28; the first drive before).</summary>
    public bool RestoreLastFolder { get; init; } = true;

    /// <summary>
    /// The user's working folder: where a session starts when the last
    /// folder is not to be restored, and when it was on a medium that is
    /// gone - a flash drive taken out, a share that is not there. Empty
    /// means the system Documents folder.
    /// </summary>
    public string WorkFolder { get; init; } = "";

    /// <summary>
    /// The interface language. Follows Windows by default (2026-10-08):
    /// Russian on a Russian Windows, English on any other. Read once at
    /// startup - windows take their text when they are built.
    /// </summary>
    public UiLanguage Language { get; init; } = UiLanguage.System;

    /// <summary>
    /// Light or dark. Follows Windows by default, as the language does: the
    /// app mode set in Personalisation, read again when it changes.
    /// Applies at once - the windows repaint, nothing is rebuilt.
    /// </summary>
    public UiTheme Theme { get; init; } = UiTheme.System;


    // --- Behaviour -----------------------------------------------------
    /// <summary>
    /// Re-list the current folder by itself when something changes it from
    /// outside — another application saving a file, a download finishing, a
    /// copy done in Explorer. On by default: a listing that quietly lies
    /// until F5 is one of the things this project exists to fix. Off is for
    /// the rare folder where the churn is constant and the re-listing is
    /// more distracting than the staleness.
    /// </summary>
    public bool AutoRefresh { get; init; } = true;

    /// <summary>
    /// Coming back to a folder puts the list where it was left - the same
    /// file selected, the same row on top - however the folder is reached
    /// and in the next session too (decision 2026-10-02: a flag). On by
    /// default: asked for by the author. Off, a folder walked back into by
    /// the history, the address or the list brings the file left selected
    /// into view, as before.
    /// </summary>
    public bool RememberFolderPlace { get; init; } = true;

    /// <summary>
    /// Coming back to a folder puts back the filter by stars and labels it
    /// was left with (2026-10-09). Off by default: a filter coming back by
    /// itself hides files in a folder the user was not filtering in their
    /// head - the filter bar says so, but a list shorter than remembered is
    /// read first.
    /// </summary>
    public bool RememberFolderFilter { get; init; }

    /// <summary>
    /// Icons and thumbnails for what is on screen are loaded ahead of those
    /// for what is not - table rows beyond the window's edge, tree nodes
    /// out of view. On by default since 2026-09-30 (the author's own
    /// setting through 0.5): with it on, a load is held one layout pass to
    /// learn where its icon is, and the "First screen painted" line has not
    /// got worse for it.
    /// </summary>
    public bool VisibleFirstLoading { get; init; } = true;

    /// <summary>
    /// The table's "Размер" says what a folder holds, walked in the background
    /// for the folders on screen (Listing/FolderSizes). A setting for its cost:
    /// on a slow disk the walks are felt. On by default: it is why anyone opens
    /// the table of a folder of folders.
    /// </summary>
    public bool ShowFolderSizes { get; init; } = true;

    /// <summary>
    /// A pin whose file or folder is no longer there, its disk being in
    /// place, is taken off when the folder is listed (PLAN, "Pins": decision
    /// 2026-11-17). On by default, as decided; off keeps such pins for the
    /// user to clear. A disk that is not plugged in keeps its pins either way.
    /// </summary>
    public bool RemoveGonePins { get; init; } = true;

    /// <summary>
    /// The key that puts a pin on and takes it off (PLAN, "Pins": a choice
    /// from a list). <c>\</c> by default - an assumption to be decided in the
    /// live app (2026-12-03): it is not allowed in a name, so it never meets
    /// type-ahead.
    /// </summary>
    public PinHotkey PinKey { get; init; } = PinHotkey.Backslash;


    // --- Safety --------------------------------------------------------
    /// <summary>Show files / folders with the <c>Hidden</c> attribute.</summary>
    public bool ShowHidden { get; init; } = false;

    /// <summary>
    /// Show protected operating system files: the ones carrying
    /// <c>Hidden</c> and <c>System</c> together, which is what Windows
    /// means by the phrase and what Explorer's own checkbox covers. The
    /// <c>System</c> attribute alone is not enough — see
    /// <see cref="EntryVisibility.Allows"/>.
    /// </summary>
    public bool ShowSystem { get; init; } = false;

    /// <summary>
    /// Hide the volume-root bookkeeping folders (<c>$RECYCLE.BIN</c>,
    /// <c>System Volume Information</c>, …) listed in
    /// <see cref="SystemRootFolders"/>, and the files Windows leaves in any
    /// folder (<c>desktop.ini</c>, <c>Thumbs.db</c> - <see cref="ServiceFiles"/>),
    /// even when <see cref="ShowSystem"/> is on. Someone who switches system
    /// files on wants to see their own hidden files, not Windows' plumbing.
    /// </summary>
    public bool HideSystemRootFolders { get; init; } = true;


    // --- File operations ----------------------------------------------
    /// <summary>
    /// Ask for confirmation before moving items to the recycle bin.
    /// When off, Delete (no Shift) just sends the items to the bin straight
    /// away — Ctrl+Z still restores them, so the safety net remains. Shift+Delete
    /// (permanent) always confirms regardless.
    /// </summary>
    public bool ConfirmRecycle { get; init; } = true;

    /// <summary>
    /// Ask before a move — a paste after Ctrl+X, or a drag whose effect is
    /// Move. On by default: a drag that lands one folder off is the classic
    /// way to lose a folder in Explorer, and the dialog names the
    /// destination. Off is for someone who moves files by dragging all day;
    /// Ctrl+Z takes a move back either way.
    /// </summary>
    public bool ConfirmMove { get; init; } = true;

    /// <summary>
    /// In the conflict window, answer for the pairs that turn out to be
    /// byte-for-byte the same: keep what is already there, and everything
    /// stays where it was - a copy is not made, a move leaves the source in
    /// place, as Explorer's own Skip does. On by default: replacing a file
    /// with its own bytes changes nothing, so there is nothing to ask. The
    /// answer is still shown on its row and still goes through OK; this
    /// only saves clicking it.
    /// </summary>
    public bool SkipIdenticalOnConflict { get; init; } = true;

    /// <summary>
    /// Which copies are read back once written and compared with what was
    /// read from the source (decision 2026-10-15): from flash drives, cards,
    /// phones and cameras by default - the copies that fail most, and the
    /// ones whose source is wiped afterwards; or always, or never. The price
    /// is the time of reading the copy once more.
    /// </summary>
    public VerifyPolicy VerifyCopies { get; init; } = VerifyPolicy.Removable;

    /// <summary>
    /// A drag held over a folder in the list goes into it (DragHover).
    /// Off by default (2026-10-07): useful now and then, but more often the
    /// list walks away from under a drag that only paused. A closed folder
    /// of a panel opens under a held drag either way - that leaves the list
    /// where it is.
    /// </summary>
    public bool DragHoverEntersFolders { get; init; }

    /// <summary>
    /// Where scratch copies go - entries unpacked out of an archive for
    /// the preview pane and for "Open": the system's Temp folder, or the
    /// data folder (<c>AppPaths.DataTmp</c>). Null until the user has said:
    /// then it follows the mode - the system folder for a portable run,
    /// where the data folder is a stick and scratch copies on it are
    /// wear and waiting; the data folder otherwise, where the sweep at
    /// startup is the only cleaner it needs.
    /// </summary>
    public bool? UseSystemTemp { get; init; }


    // --- Navigation ----------------------------------------------------
    /// <summary>
    /// Whether moving the tree cursor with the arrow keys also opens the
    /// folder it lands on.
    ///
    /// <para>
    /// On by default since 2026-09-30, as in Explorer. It was off because
    /// Explorer navigates on every selection change - arrowing past ten
    /// folders on the way to the eleventh lists all ten - but Wander's
    /// throttle (<c>TreeNavThrottle</c>) lists only the folder the cursor
    /// stops on. Off is for whoever prefers to move for free and open on
    /// <c>Enter</c>.
    /// </para>
    /// </summary>
    public bool TreeKeyboardNavigates { get; init; } = true;

    /// <summary>
    /// Whether a folder panel scrolls sideways by itself to show the whole
    /// name of the row the keyboard lands on. Off by default (2026-09-22):
    /// a name wider than the panel pulled it right on every click and every
    /// arrow key, and the chevrons and the levels above went off the left
    /// edge. Up and down follow the row either way.
    /// </summary>
    public bool TreeScrollsSideways { get; init; } = false;


    // --- Companions ("integrated items") -------------------------------
    /// <summary>
    /// Fold companion files (Unity <c>.meta</c>, RawTherapee <c>.pp3</c>)
    /// into the file they belong to: one row in the listing, and every
    /// operation on the main file takes its sidecars along. On by default —
    /// a sidecar left behind by a rename is a bug from the user's side of
    /// the screen, whichever tool caused it.
    /// </summary>
    public bool IntegrateCompanions { get; init; } = true;


    // --- Sort ----------------------------------------------------------
    /// <summary>Which column the folder listing is sorted by.</summary>
    public SortKey SortKey { get; init; } = SortKey.Name;

    /// <summary>Sort direction: true = A→Z / oldest→newest / smallest→largest.</summary>
    public bool SortAscending { get; init; } = true;

    /// <summary>Group folders (and folder-like shortcuts) above plain files.</summary>
    public bool GroupFoldersFirst { get; init; } = true;


    // --- Layout (Details view) ----------------------------------------
    //
    // Each view owns its own sizes: what makes a comfortable table is not
    // what makes a comfortable grid of photographs, and a single "icon size"
    // shared between them would be wrong in at least one of them. The three
    // groups below are independent on purpose.
    //
    // The numbers are Explorer's, per view — the point of the project is to
    // be a better Explorer, not a differently-proportioned one, and someone
    // switching between the two should not have to re-learn how much fits on
    // a screen.

    /// <summary>Height of one row in the Details table, in pixels.</summary>
    public int DetailsRowHeight { get; init; } = 22;

    /// <summary>Side of the icon in the Details table's first column, in pixels.</summary>
    public int DetailsIconSize { get; init; } = 16;


    // --- Layout (Tiles view) ------------------------------------------
    /// <summary>Width of one tile in the Tiles grid, in pixels.</summary>
    public int TileCellWidth { get; init; } = 260;

    /// <summary>Side of the icon inside a tile, in pixels.</summary>
    public int TileIconSize { get; init; } = 48;

    /// <summary>Font size of the file-name line inside a tile.</summary>
    public int TileLabelFontSize { get; init; } = 12;


    // --- Layout (LargeIcons view) -------------------------------------
    /// <summary>
    /// Width of one tile in the LargeIcons grid, in pixels. The 36 px it
    /// leaves around a 96 px icon is the air Explorer leaves — wider looks
    /// sparse, narrower starts cutting names that would otherwise fit.
    /// </summary>
    public int LargeIconCellWidth { get; init; } = 132;

    /// <summary>Side length of the icon image inside a tile, in pixels.</summary>
    public int LargeIconImageSize { get; init; } = 96;

    /// <summary>Margin around each tile (all four sides), in pixels.</summary>
    public int LargeIconMargin { get; init; } = 2;

    /// <summary>Font size of the file-name label under each tile.</summary>
    public int LargeIconLabelFontSize { get; init; } = 12;


    // --- Layout (Gallery view) -----------------------------------------
    /// <summary>
    /// Width of one gallery cell, in pixels. The 4 px it leaves around a
    /// 216 px picture (the author's setting, default since 2026-09-30; 16
    /// around 200 before) is deliberately tighter than the LargeIcons
    /// grid: a wall of photographs reads as a wall when the gaps are thin,
    /// and as a list of framed items when they are not.
    /// </summary>
    public int GalleryCellWidth { get; init; } = 220;

    /// <summary>Side of the square a gallery picture is drawn in, in pixels.</summary>
    public int GalleryImageSize { get; init; } = 216;

    /// <summary>Margin around each gallery cell (all four sides), in pixels.</summary>
    public int GalleryMargin { get; init; } = 4;

    /// <summary>Font size of the name under a gallery picture.</summary>
    public int GalleryLabelFontSize { get; init; } = 11;

    /// <summary>
    /// What the gallery draws behind the pictures while the theme is light.
    /// Grey by default (decision 2026-09-30; the window's own background
    /// before): the grey most photographers want, and the change of colour
    /// is what tells a folder of pictures from a folder of files. Light and
    /// dark are one click away and persist once chosen.
    /// </summary>
    public GalleryBackground GalleryBackground { get; init; } = GalleryBackground.Grey;

    /// <summary>
    /// ...and while the theme is dark: a choice of its own, dark by default
    /// (decision 2026-10-09) - in a dark window a grey surround is the
    /// brightest thing on the screen. Chosen in the dark theme, kept for it;
    /// the light theme's stays as it was.
    /// </summary>
    public GalleryBackground GalleryBackgroundDark { get; init; } = GalleryBackground.Dark;

    /// <summary>
    /// Lightness of the "grey" gallery background, 0…255. Settable because
    /// the right neutral depends on the room and the monitor as much as on
    /// the photographs; 110 is the usual mid grey.
    /// </summary>
    public int GalleryGreyLevel { get; init; } = 110;

    /// <summary>
    /// Lightness of the "dark" gallery background, 0…255. Not zero on
    /// purpose: against pure black the edges of a dark photograph vanish.
    /// </summary>
    public int GalleryDarkLevel { get; init; } = 30;

    /// <summary>
    /// Where Z zooms in on the full screen while the pointer is hidden. The
    /// sharp zone by default: it is measured on any picture, while an AF area
    /// is recorded by some cameras only and lies where the camera focused
    /// before the frame was recomposed (PREVIEW, "Хелперы отсмотра").
    /// </summary>
    public ZoomSpot ZoomSpot { get; init; } = ZoomSpot.SharpZone;

    /// <summary>
    /// What the arrows do full screen while the picture is zoomed in. Walk
    /// by default: the zoom kept on one place while the arrows go through a
    /// series is what Z is for, and Ctrl+arrows move it.
    /// </summary>
    public ZoomArrows ZoomArrows { get; init; } = ZoomArrows.Walk;

    /// <summary>
    /// Switch to the gallery by itself on entering a folder that is mostly
    /// pictures (see <see cref="Wander.Core.Listing.ImageFolderProbe"/>).
    /// On by default: the whole point is not having to ask for the right
    /// view in the folder where it is obvious. Choosing a view by hand in a
    /// folder turns the automation off for that folder permanently — an
    /// automatic choice that overrules an explicit one is not a convenience.
    /// </summary>
    public bool AutoGallery { get; init; } = true;

    /// <summary>
    /// How much of a folder has to be pictures before the gallery switches
    /// itself on, in per cent of the <em>content</em> files (see
    /// <see cref="Wander.Core.Listing.ImageFolderProbe"/> for what does
    /// not count). Strictly more than this share. 80 since 2026-09-30 (the
    /// author's setting; 50 before): a folder that is half pictures is a
    /// folder of things, not a shoot.
    /// </summary>
    public int AutoGalleryPercent { get; init; } = 80;

    /// <summary>
    /// The view for a folder that has no pin of its own and is not a
    /// folder of pictures - the third branch of <see cref="ViewChoice"/>.
    /// A preference, not "where I left off": picking a view by hand pins
    /// it to that folder alone; this changes through "Make the default
    /// view" in the View menu or here. Large icons out of the box
    /// (decision 2026-09-23).
    /// </summary>
    public ViewMode DefaultViewMode { get; init; } = ViewMode.LargeIcons;


    // --- Ratings --------------------------------------------------------
    /// <summary>
    /// Which sidecar to create when the user rates a photo that has none.
    /// XMP by default, and the choice is not cosmetic — see
    /// <see cref="SidecarFormat.Pp3"/> for what creating a <c>.pp3</c> does
    /// to how RawTherapee develops the photo.
    /// </summary>
    public SidecarFormat RawRatingFormat { get; init; } = SidecarFormat.Xmp;

    /// <summary>
    /// Ask before creating the sidecar for the first rating on a photo that
    /// has none. On by default - Wander does not write files nobody asked
    /// for. Off is for a rating pass over a folder of RAW, where the answer
    /// is yes every time and the question is the slow part. Clearing a
    /// rating never creates anything, so this only ever gates the first
    /// star; Ctrl+Z takes the file back either way.
    /// </summary>
    public bool ConfirmCreateSidecar { get; init; } = true;


    // --- Thumbnail cache ------------------------------------------------
    /// <summary>
    /// Keep generated thumbnails in <c>%LocalAppData%\Wander\thumbs</c> so
    /// they survive a restart. On by default: the folder that hurts without
    /// it is a folder of RAW photos, and there the difference is seconds
    /// per visit.
    /// </summary>
    public bool ThumbnailDiskCacheEnabled { get; init; } = true;

    /// <summary>
    /// Ceiling on that folder, in megabytes. 256 MB holds a few thousand
    /// thumbnails — enough for the folders someone actually revisits,
    /// small enough that nobody notices it on a system drive.
    /// </summary>
    public int ThumbnailDiskCacheMb { get; init; } = 256;

    /// <summary>
    /// Ceiling on the decoded pictures held in memory, in megabytes: the
    /// thumbnails and the preview's frames together (PictureMemory,
    /// 2026-09-24). 0 is a sixteenth of the machine's memory. Replaces the
    /// count of thumbnails that was here: the count said nothing about the
    /// megabytes, and a thumbnail is four times bigger at 200 %.
    /// </summary>
    public int PictureMemoryMb { get; init; }


    // --- Bookmarks -----------------------------------------------------
    /// <summary>Show the user's Downloads folder as a default bookmark.</summary>
    public bool ShowBookmarkDownloads { get; init; } = true;

    /// <summary>Show the user's Documents folder as a default bookmark.</summary>
    public bool ShowBookmarkDocuments { get; init; } = true;

    /// <summary>Show the user's Pictures folder as a default bookmark.</summary>
    public bool ShowBookmarkPictures { get; init; } = true;

    /// <summary>Show the user's Desktop folder as a default bookmark.</summary>
    public bool ShowBookmarkDesktop { get; init; } = false;

    /// <summary>Show the user's Music folder as a default bookmark.</summary>
    public bool ShowBookmarkMusic { get; init; } = false;

    /// <summary>Show the user's Videos folder as a default bookmark.</summary>
    public bool ShowBookmarkVideos { get; init; } = false;

    /// <summary>Show the Recycle Bin as a default bookmark (read-only browsing).</summary>
    public bool ShowBookmarkRecycleBin { get; init; } = true;


    // --- Context menu --------------------------------------------------
    /// <summary>
    /// Show entries contributed by third-party shell extensions (7-Zip,
    /// TortoiseGit, …). On by default — parity with Explorer is the point.
    /// Turning it off also stops Wander from loading those handlers' DLLs
    /// at all, which is the reason someone might want it off.
    /// </summary>
    public bool ShellExtensionsEnabled { get; init; } = true;

    /// <summary>
    /// Third-party entries the user switched off, by
    /// <c>ShellEntryKey</c> — the canonical verb where the handler
    /// publishes one, the normalised label otherwise. Not CLSIDs, because
    /// <c>IContextMenu</c> never tells us which handler produced a row.
    /// </summary>
    public IReadOnlyList<string> BlockedShellExtensions { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Menu rows Wander has actually met, with what the row said about
    /// itself at the time. The registry knows which handlers are installed
    /// but not what a COM handler will draw; this is the other half, and it
    /// is the only source for the description column — a handler publishes
    /// its help text through <c>IContextMenu</c> and nowhere else.
    /// A convenience cache: deleting it costs nothing but re-discovery.
    /// </summary>
    public IReadOnlyList<KnownShellEntry> KnownShellEntries { get; init; } = Array.Empty<KnownShellEntry>();

    /// <summary>
    /// Registry scopes the user added to the table by hand, beyond the base
    /// ones (<c>ShellScopes.Base</c>) that are always scanned. This is what
    /// the "Добавить" button writes: pick a file type and its handlers join
    /// the table; pick an application and every scope it registers on does.
    /// </summary>
    public IReadOnlyList<string> TrackedShellScopes { get; init; } = Array.Empty<string>();

    /// <summary>
    /// The last few file types a context menu was opened on, newest first.
    /// Feeds one thing only — the "Добавить" picker leads with them instead
    /// of with eight hundred extensions in alphabetical order. Losing it
    /// costs a scroll; see <c>RecentScopes</c>.
    /// </summary>
    public IReadOnlyList<string> RecentShellScopes { get; init; } = Array.Empty<string>();

    /// <summary>
    /// Built-in context-menu entries the user hid, as
    /// <c>MenuCommandId</c> names. Stored as strings so a reordered or
    /// extended enum doesn't reinterpret the saved list.
    /// </summary>
    public IReadOnlyList<string> HiddenContextMenuItems { get; init; } = Array.Empty<string>();


    // --- Custom actions ------------------------------------------------
    /// <summary>
    /// The actions catalog as the user left it: their own rows, plus the
    /// shipped presets they touched (switched off, pointed at a program).
    /// Presets they never touched are not here - they come from the code
    /// and are merged in by id, so a new preset appears on update and an
    /// improved one is not shadowed by a stale copy.
    /// </summary>
    public IReadOnlyList<CustomAction> CustomActions { get; init; } = Array.Empty<CustomAction>();

    /// <summary>
    /// Programs the user pointed Wander at on the "Программы" page. A program
    /// not here is looked for on <c>PATH</c> and in installers' folders.
    /// </summary>
    public IReadOnlyList<ToolPath> ToolPaths { get; init; } = Array.Empty<ToolPath>();


    // --- Debug ---------------------------------------------------------
    /// <summary>Whether the "Debug" submenu is visible in the main menu. Off since 0.5.0: the build goes to ordinary users.</summary>
    public bool ShowDebugMenu { get; init; }

    /// <summary>
    /// The session log also traces what the user does: every key pressed in
    /// the window, every click and where it landed, every change of the
    /// selection in the list and in the folder panels. Off by default -
    /// that is a line every keystroke, wanted while chasing a bug like "the
    /// selection slips every other time" and noise otherwise.
    /// </summary>
    public bool LogActions { get; init; }

    /// <summary>
    /// The session log and the crash report name files by their real paths.
    /// Off by default (2026-09-22): the log is what gets attached to a bug
    /// report, so paths and names in it are tokens that keep the drive, the
    /// depth, the extension and which lines are about the same file, and
    /// nothing anybody could read a name from (<c>Core/Logging/LogMask</c>).
    /// </summary>
    public bool LogPaths { get; init; }

    /// <summary>
    /// Every copy through Windows' own engine, none through Wander's loop
    /// (decision 2026-10-15: a debug switch, not a user's setting - "fast
    /// or careful" is not a choice anybody can weigh). Off by default; for
    /// a complaint about a copy.
    /// </summary>
    public bool CopyWithWindows { get; init; }

    /// <summary>
    /// What is on phones and cameras read through the shell, as Explorer
    /// reads it, instead of Windows Portable Devices directly (decision of
    /// 2026-10-19: the fallback for a device the direct way does not get on
    /// with). Off by default: the shell lists a phone's big folder in
    /// minutes where WPD takes seconds (FILEOPS, "why WPD directly").
    /// </summary>
    public bool DevicesThroughShell { get; init; }
}


/// <summary>
/// One context-menu row as Wander met it, remembered between sessions.
///
/// <para>
/// Everything except <see cref="Key"/> is display material: it exists so the
/// settings table can say what a row is called and what it does without
/// having to open a menu first. None of it is used to match anything —
/// titles and help are localised and change with the file, which is exactly
/// why the key is separate.
/// </para>
/// </summary>
public sealed record KnownShellEntry {
    /// <summary>The blocklist handle — see <c>ShellEntryKey</c>.</summary>
    public string Key { get; init; } = string.Empty;

    /// <summary>The row's label as drawn, minus Win32 decoration.</summary>
    public string Title { get; init; } = string.Empty;

    /// <summary>The handler's own description, or empty where it published none.</summary>
    public string Help { get; init; } = string.Empty;

    /// <summary>Where it was seen: an extension, or one of the base scopes.</summary>
    public string Scope { get; init; } = string.Empty;
}
