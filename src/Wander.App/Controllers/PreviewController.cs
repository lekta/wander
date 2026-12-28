using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using System.Windows.Threading;
using Wander.App.Controls;
using Wander.App.Converters;
using Wander.App.Preview;
using Wander.App.Resources;
using Wander.App.Util;
using Wander.App.ViewModels;
using Wander.Core;
using Wander.Core.Companions;
using Wander.Core.Diagnostics;
using Wander.Core.FileSystem;
using Wander.Core.Icons;
using Wander.Core.Imaging;
using Wander.Core.Logging;
using Wander.Core.Operations;
using Wander.Core.Persistence;
using Wander.Core.Preview;
using Wander.Core.Search;
using Wander.Core.Shell;
using ImageMetadata = Wander.Core.Icons.ImageMetadata;


namespace Wander.App.Controllers;

/// <summary>
/// A star or a swatch was clicked in the preview footer. The pane only
/// knows which one; writing lives with the host's rating machinery —
/// asking before creating a sidecar, choosing the format, updating the row
/// without re-listing the folder, and deciding whether the click sets or
/// clears (<c>RatingToggle</c>: the host knows how many files the click is
/// about, the pane does not). The handler answers through
/// <see cref="Rating"/>: what the sidecar says afterwards, or null when
/// nothing was written (declined, or nowhere to write) — the row is then
/// left unchanged.
/// </summary>
public sealed class RatingRequestedEventArgs : EventArgs {
    public RatingRequestedEventArgs(FileSystemEntry entry, RatingField field, int clicked, int current) {
        Entry = entry;
        Field = field;
        Clicked = clicked;
        Current = current;
    }


    /// <summary>The file on screen when the click happened.</summary>
    public FileSystemEntry Entry { get; }
    public RatingField Field { get; }

    /// <summary>The star or the swatch, 1…5 — not yet resolved into "set" or "clear".</summary>
    public int Clicked { get; }

    /// <summary>What the pane shows for <see cref="Entry"/> in that field right now, 0 for nothing.</summary>
    public int Current { get; }

    /// <summary>The handler's answer; null means nothing was written.</summary>
    public SidecarRating? Rating { get; set; }
}


/// <summary>
/// Owns everything that renders inside the preview pane: the content-kind
/// switch (image / text / code / web), the async load pipeline, and the
/// footer summary (single file, folder, multi-select, current folder).
///
/// <para>
/// The hosting <see cref="MainViewModel"/> still owns layout state
/// (<c>IsPreviewVisible</c>, <c>PreviewWidth</c>) — those are persisted in
/// <see cref="Wander.Core.Persistence.AppState"/> and bound by XAML to the
/// splitter, not to content. MainVM feeds the controller via the small
/// <c>Set*</c> methods, and the controller decides whether to re-run the
/// content load, the summary, or both.
/// </para>
///
/// <para>
/// What the pane cannot answer for itself it raises as an event instead of
/// calling the host: <see cref="RatingRequested"/> to write a rating,
/// <see cref="RevealRequested"/> to take the user to a path. The decisions
/// stay with the host, and the dependency points one way.
/// </para>
/// </summary>
[SuppressMessage("Design", "CA1001",
    Justification = "Cancellation sources and one-at-a-time gates, managed only - no timer, no wait handle, nothing to release; a load still running holds their tokens after its pane or viewer has closed.")]
public sealed partial class PreviewController : ObservableObject {
    /// <summary>
    /// Width a cover is decoded at. Twice what the card draws, so it stays
    /// sharp on a 200 % display without decoding a sleeve scan in full.
    /// </summary>
    private const int CoverDecodeWidth = 520;

    /// <summary>
    /// How many rows of an archive the pane lists. Past this the answer to
    /// "what is in here" is the count, not the names, and every row costs
    /// a shell call for its icon.
    /// </summary>
    private const int ArchiveRowLimit = 200;

    /// <summary>
    /// How big an entry the pane will unpack to look inside. Above it the
    /// wait and the disk both stop being worth a glance, and "Open" is
    /// there for the times they are.
    /// </summary>
    private const long MaxArchivePreviewBytes = 32L * 1024 * 1024;

    /// <summary>
    /// The biggest SVG drawn as a picture. The web view takes a
    /// page as a string of at most 2 MB, and the picture goes into it in
    /// base64 - a third more; a bigger one is shown as its markup.
    /// </summary>
    private const long MaxSvgPictureBytes = 1024 * 1024;

    /// <summary>A file read by its content is copied to be loaded under the right extension - up to this size.</summary>
    private const long MaxContentCopyBytes = 256L * 1024 * 1024;


    /// <summary>
    /// How many pictures of a multi-selection are opened for the shared
    /// EXIF line. Reading a header is cheap; reading two thousand of them
    /// off a spinning disk because somebody pressed Ctrl+A is not, and
    /// the line says how many it looked at.
    /// </summary>
    private const int ShotSummarySample = 100;

    /// <summary>
    /// How long a load runs before the veil and its spinner go up. Most
    /// loads are over sooner, and a veil that flashes for a tenth of a
    /// second on every arrow key through a folder of photographs is the
    /// only thing on screen that says "slow" (2026-09-21). The listing
    /// waits 150 ms for the same reason; a picture takes a little longer.
    /// </summary>
    private const int VeilDelayMs = 250;

    /// <summary>
    /// How long the selection stands on a RAW before its full-size JPEG is
    /// decoded - see <see cref="LoadFullSizeAsync"/>. Longer than a key
    /// repeat, shorter than the hand's way from the arrow keys to the mouse.
    /// </summary>
    private const int FullSizeDwellMs = 150;

    /// <summary>
    /// A program bigger than this has its signature checked only when asked
    /// (2026-09-24): the check reads the whole file and cannot be stopped
    /// once started - an installer of 3 GB is tens of seconds of disk.
    /// </summary>
    private const long SignatureByItselfBytes = 200L * 1024 * 1024;

    /// <summary>Checked signatures kept (<c>_signatures</c>): past this the memory starts again.</summary>
    private const int MaxSignaturesKept = 512;

    /// <summary>
    /// Selection changes closer together than this are a held arrow key:
    /// a picture not decoded yet waits
    /// <see cref="BurstDelayMs"/> before its decode starts - one that cannot
    /// be stopped half-way - in case the key moves on first. A picture
    /// already decoded is shown at once either way.
    /// </summary>
    private const int BurstMs = 150;

    private const int BurstDelayMs = 90;

    /// <summary>
    /// The picture area is reported in steps of this many device pixels. The
    /// footer grows and shrinks by a line between files, and a box that
    /// followed it pixel by pixel would miss the decoded neighbours, keyed by
    /// the box they were fitted to.
    /// </summary>
    private const int BoxStep = 64;

    /// <summary>How long the pane stays one size before a picture too small for it is decoded again.</summary>
    private const int BoxSettleMs = 300;

    /// <summary>
    /// How long a picture waits for a pane that has not said its size yet -
    /// one just shown: the second half of a split, full screen. It comes
    /// with the pane's first layout; past this the picture is decoded whole,
    /// as it would have been.
    /// </summary>
    private const int BoxWaitMs = 500;

    /// <summary>
    /// The chart of levels, in layout units - the Canvas in PreviewPane.xaml.
    /// A third smaller than it was (2026-09-24): in the corner of a picture
    /// full screen, 96 x 56 stood out over the frame.
    /// </summary>
    private const double HistogramWidth = 64;

    private const double HistogramHeight = 36;

    /// <summary>
    /// The share of the frame that is gone before the chart's bar stands at
    /// its full height. A twentieth is a lot; a few stray pixels of a
    /// specular highlight (below <see cref="ClipNoticeShare"/>) are not
    /// worth a line at all.
    /// </summary>
    private const double FullClipShare = 0.05;

    private const double ClipNoticeShare = 0.0005;


    private readonly IImageMetadataReader? _metadataReader;
    private readonly CompanionMetadataService? _companionMetadata;
    private readonly PathClaims? _claims;
    private readonly OperationTracker? _tracker;
    private readonly Dispatcher _dispatcher = Dispatcher.CurrentDispatcher;

    private bool _isVisible;
    private FileSystemEntry? _primary;
    private IReadOnlyList<FileSystemEntry> _selection = Array.Empty<FileSystemEntry>();
    private GalleryPalette _contentPalette = GalleryPalette.Plain;
    private string? _currentFolderPath;
    private string _currentFolderName = "";
    private string? _censusFolder;
    // The census on show is the search's results', not a folder's (ShowResultsCensus).
    private bool _showingResults;
    private bool _insideShown;
    // The sound stack on show is a folder's, not a selection's (StackInsideSounds).
    private bool _insideSounds;
    private bool _isInsideLoading;
    private string? _insideFolderPath;
    private string _insideTitle = "";
    private string _insideHeadline = "";
    private string _insideDate = "";
    private string _insideMoreHint = "";
    private string _folderEmptyText = Strings.PreviewFolderEmpty;
    private string _folderHeadline = "";
    private string _folderTitle = "";
    private string _folderNote = "";
    private string _archiveHeadline = "";
    private string _archiveMore = "";
    private bool _archiveEntryTooBig;

    // The last zip whose directory was read: the arrows through one
    // archive's folders read it once (ShowZipCensusAsync).
    private ZipSnapshot? _zip;

    // One archive entry is unpacked for a preview at a time - see
    // ArchiveEntryCopyAsync for why the queue is kept this short.
    private readonly SemaphoreSlim _archiveCopyGate = new(1, 1);

    // Whose load the pane belongs to (PreviewEpoch): begun by every change
    // of what it is on, asked before anything a load found is written.
    private readonly PreviewEpoch _epoch = new();
    private CancellationTokenSource? _summaryCts;
    private CancellationTokenSource? _soundsCts;

    // What Release let go of, until the next load: the file Restore shows
    // again when the operation left it where it was.
    private string? _releasedPath;

    // The file whose picture is on screen, which between two photographs is
    // not the file selected - see FooterWaitsForPicture. And whether the EXIF
    // kept with that picture is still the old file's.
    private string? _pictureOf;

    // The picture last put up, the file it was decoded from and the row
    // it is of (an archive's entry, a phone's file), for Ctrl+C.
    private (string Path, string Entry, DecodedPicture Picture)? _shownPicture;
    private bool _pictureFactsStale;

    // The file whose load last ended - its picture up, or the pane saying
    // why there is none. See IsSettled.
    private string? _settledFor;

    // The file the footer's summary is about; null when it is about several,
    // a folder or nothing - see FooterWaitsForPicture.
    private string? _summaryOf;

    private PreviewKind _kind = PreviewKind.None;
    private bool _isLoading;
    private bool _isCensusLoading;
    private string? _text;

    // The text on show is the start of a longer one: what the
    // find counts through past it - the file itself, read again from its
    // start less the characters shown, or the rest already in memory - and
    // how much of the shown text comes before the note that says so.
    private string? _restPath;
    private string? _restText;
    private long _restSkip;
    private int? _shownTextLength;
    private System.Windows.TextWrapping _textWrap = System.Windows.TextWrapping.NoWrap;
    private ImageSource? _image;
    private ImageSource? _zoomImage;
    private bool _isRawImage;
    private bool _showRawDecode;
    private bool _isSvg;
    private bool _showSvgSource;
    private bool _isTableText;
    private bool _showTableSource;
    private string? _codeText;
    private HexFile? _hexFile;
    private bool _canShowHex;
    private bool _hexOffered;
    private bool? _hexChoice;
    private string? _hexChoiceFor;
    private string? _codeExtension;
    private Uri? _webUri;
    private string? _webHtml;
    private Uri? _gifUri;
    private Uri? _mediaUri;
    private double _mediaVolume = 0.5;
    private AudioTrackInfo? _audio;
    private IReadOnlyList<ModelPart> _modelParts = Array.Empty<ModelPart>();
    private Point3D _modelCenter;
    private double _modelRadius = 1;
    private string _modelDetail = "";
    private ModelWire? _modelWire;
    private bool _modelLit = true;
    private bool _modelTextured = true;
    private bool _modelWireOn;
    private bool _modelBackOn;
    private ImageSource? _audioCover;
    private ImageSource? _executableIcon;
    private string _executableTitle = "";
    private IReadOnlyList<PreviewFact> _executableFacts = Array.Empty<PreviewFact>();
    private string? _documentPath;
    private ImageMetadata? _imageMetadata;

    // A video's streams, and the file they were read from - the footer
    // takes them only for that file (or a shortcut to it).
    private MediaInfo? _media;
    private string? _mediaOf;

    // The model on screen, for the view it is turned to (RememberModelView).
    private string? _modelPath;
    private FontFace? _font;
    private IReadOnlyList<FontSample> _fontSamples = Array.Empty<FontSample>();
    private string _fontSampleText = "";
    private double _fontSampleSize = FontStack.DefaultSize;
    // The selected fonts (SetFonts); a folder's go through FolderInside.
    private FontStack? _fontStack;
    private IReadOnlyList<FontRow> _fontRows = Array.Empty<FontRow>();
    // The files the rows are of (path, time, size), to keep them when the same fonts come again.
    private IReadOnlyList<string> _fontRowsOf = Array.Empty<string>();
    private string _fontsMore = "";
    private string _fontsOthers = "";
    private IReadOnlyList<MediaRow> _mediaRows = Array.Empty<MediaRow>();
    private string _mediaSubtitles = "";
    private string _summary = "";
    private string? _linkTarget;
    private bool _linkBroken;

    // The shortcut points at a host of the network other than its own: not gone to (audit 2026-11-18, V3).
    private bool _linkOnNetwork;
    // Who holds the file shut when nothing could be shown: the names, ""
    // when nobody can be named, null when the file is not held.
    private string? _lockedBy;

    // The Store extension a picture could not be shown without, and the
    // format named in the words (StoreCodecs).
    private MissingCodec _missingCodec;
    private string _missingFor = "";

    // Why a clip or a track did not play with either player - said instead
    // of the transport (ReportUnplayableAsync).
    private string? _mediaProblem;
    private VolumeInfo? _volume;
    private string _workLine = "";
    private int _workLinePending;

    private CancellationTokenSource? _companionCts;
    // The file the rating row and the GUID were filled for. Between two
    // files they stay up until the next file's sidecar is read (see
    // UpdateCompanionsAsync), and a click there must not land on the next
    // file with the previous one's stars.
    private string? _companionsOf;
    private string _summaryNote = "";
    private string _companionStatus = "";
    private string? _unityGuid;
    private string? _unityDetail;

    // The sidecars a star writes into, the one the rating is read from
    // first; empty when the photo has none.
    private IReadOnlyList<string> _ratingSidecars = Array.Empty<string>();

    // The stars on show came out of the photo itself - the camera's.
    private bool _ratingInPhoto;

    // The photo a star would have to create a sidecar for. Set only when
    // there is no sidecar yet; the two are never both meaningful.
    private string? _ratingTarget;
    private int _rank;
    private int _colorLabel;
    private string _customColorLabel = "";

    // The rating last shown and whose it was: a change to it that is not a
    // change of file is news (RatingChanged).
    private string? _ratedFile;
    private int _ratedRank;
    private int _ratedColor;

    private bool _showPictureBar;

    // The review helpers (RAWHELPERS): which are on, and what they made of
    // the pictures on screen - the fitted one and the zoom's. What was
    // measured is kept as long as the pictures are, so switching a second
    // helper on does not measure again; it goes with them and when every
    // helper is off.
    private ReviewHelpers? _helpers;
    private bool _listIsGallery;
    private CancellationTokenSource? _helpersCts;
    private ReviewOverlay.Cache? _helpersCache;
    private ImageSource? _shownInstead;
    private ImageSource? _overlay;
    private ImageSource? _zoomInstead;
    private ImageSource? _zoomOverlay;
    private HistogramData? _histogram;
    private PointCollection[]? _histogramOutline;
    private double? _sharpnessScore;

    // A bigger picture of the file is on its way - the full JPEG of a CR3,
    // the sensor decode - and what is measured on the quick one would be
    // withdrawn when it lands (ReviewOverlay.Request.FullReady).
    private bool _fullPending;
    private bool _isRawDecoding;

    // One sensor decode at a time: a second of work that cannot be stopped
    // half-way, and a held arrow key must not queue one per frame passed.
    private readonly SemaphoreSlim _rawDecodeGate = new(1, 1);

    // One signature check at a time, for the same reason: each reads its
    // whole file. And the program on the card while its
    // signature is still to come - what the check is for.
    private readonly SemaphoreSlim _signatureGate = new(1, 1);
    private string? _executablePath;
    private ExecutableInfo? _executableInfo;
    private bool _canCheckSignature;

    // Signatures checked, by path, size and time: an installer of 3 GB
    // checked once is not read again on the way back to it. UI thread only.
    private readonly Dictionary<string, SignatureInfo> _signatures = new(StringComparer.OrdinalIgnoreCase);
    private string? _signatureKey;

    // Pictures decoded for the pane - the one on show and its neighbours -
    // and the picture area they are fitted to, in device pixels (0 until
    // the pane reports it: pictures are then decoded whole).
    private readonly PictureCache _pictures = new();
    private double _boxWidth;
    private double _boxHeight;
    private CancellationTokenSource? _boxCts;

    // Completed by the pane's first size (SetViewport) - see BoxWaitMs.
    private TaskCompletionSource? _boxKnown;

    // The pixels of the whole frame on show - what the pane caps the
    // fitted copy at. Infinite when there is no picture.
    private double _imageCapWidth = double.PositiveInfinity;
    private double _imageCapHeight = double.PositiveInfinity;

    // When the selection last moved, and whether it moved in a burst - see
    // BurstMs; and where from, which says which neighbour comes next. And
    // whether the picture it moved to has been measured yet (preview.shown).
    private long _primaryChangedAt;
    private bool _primaryBurst;
    private string? _previousPrimaryPath;
    private bool _shownMeasured;


    /// <param name="claims">What operations of the user's are working on - the footer's "running / queued" line; null shows none.</param>
    /// <param name="tracker">Which of them is on which file right now.</param>
    public PreviewController(
        IImageMetadataReader? metadataReader,
        CompanionMetadataService? companionMetadata,
        PathClaims? claims = null,
        OperationTracker? tracker = null) {

        _metadataReader = metadataReader;
        _companionMetadata = companionMetadata;
        _claims = claims;
        _tracker = tracker;
        if (claims is not null) {
            claims.Changed += (_, _) => ScheduleWorkLine();
        }
        if (tracker is not null) {
            tracker.Changed += (_, _) => ScheduleWorkLine();
        }

        ColorLabelChoices = ColorLabelViewModel.CreateChoices();

        SetRankCommand = new RelayCommand(p => SetRating(RatingField.Rank, p, _rank), _ => HasRating);
        SetColorLabelCommand = new RelayCommand(p => SetRating(RatingField.ColorLabel, p, _colorLabel), _ => HasRating);
        CopyGuidCommand = new RelayCommand(_ => CopyGuid(), _ => HasUnityGuid);
        GoToLinkTargetCommand = new RelayCommand(_ => GoToLinkTarget(), _ => HasLinkTarget);
        CheckSignatureCommand = new RelayCommand(_ => CheckSignatureNow(), _ => CanCheckSignature);
        OpenStoreCommand = new RelayCommand(_ => OpenStore(), _ => HasStoreHint);
    }


    /// <summary>
    /// A rating write is wanted; see <see cref="RatingRequestedEventArgs"/>.
    /// With no handler attached the rating row never offers itself.
    /// </summary>
    public event EventHandler<RatingRequestedEventArgs>? RatingRequested;

    /// <summary>
    /// The pin key with the keyboard in the pane (LISTING, "Pins"): the
    /// file on show is handed over, and whether it is about that file alone
    /// or the selection is the host's call, as for the stars.
    /// </summary>
    public event EventHandler<FileSystemEntry>? PinRequested;

    /// <summary>
    /// The user wants to be taken to this path — navigate to its folder,
    /// select it, scroll it into view. Navigation is the host's, so the
    /// pane only says which path the button pointed at.
    /// </summary>
    public event EventHandler<string>? RevealRequested;

    /// <summary>
    /// <see cref="Release"/> let go of the content: whatever the view holds
    /// open by itself - the browser's page - is to be let go of too.
    /// </summary>
    public event EventHandler? ContentReleased;

    /// <summary>
    /// The rating of the file on show changed while it was on show - a
    /// star, a digit, an undo; not a walk to another file. The picture's
    /// bar comes up for a moment to show it.
    /// </summary>
    public event EventHandler? RatingChanged;


    // --- Output properties (the pane's DataContext is this object) -----

    /// <summary>
    /// The colours of the surround the content is drawn on - the gallery's
    /// while the gallery is on screen, the plain one otherwise. Handed in
    /// by the host, which owns both the view mode and the setting; the
    /// pane only has to agree with the list beside it.
    /// </summary>
    public GalleryPalette ContentPalette {
        get => _contentPalette;
        private set => SetField(ref _contentPalette, value);
    }

    /// <summary>
    /// Whether the pane draws its footer - the summary, the RAW switch, the
    /// companions and the rating row. Off for the second half of a split:
    /// the split doubles the picture only, and the one footer under both
    /// belongs to the selection as a whole.
    /// </summary>
    public bool ShowFooter { get; init; } = true;

    /// <summary>
    /// The picture carries its own stars and readouts - the score, the
    /// levels - on a bar over its lower edge: full
    /// screen, and each half of a split, where one footer cannot speak for
    /// two pictures. The footer then leaves them out.
    /// </summary>
    public bool ShowPictureBar {
        get => _showPictureBar;
        set => SetField(ref _showPictureBar, value);
    }

    /// <summary>The picture's bar carries the helpers' switches as well: full screen, where there is no footer to hold them.</summary>
    public bool PictureBarSwitches { get; init; }

    /// <summary>
    /// Walked one shown picture at a time - the full screen, where a held
    /// key waits for each (<see cref="IsSettled"/>): selection changes close
    /// together are not a key passing over pictures, and a decode does not
    /// wait out <see cref="BurstDelayMs"/> first.
    /// </summary>
    public bool WalksEveryPicture { get; init; }

    /// <summary>
    /// The load of the file on show has ended: its picture is up, or the
    /// pane says why there is none. Full screen shows nothing but the
    /// picture, so a held arrow key walks on only then (2026-10-08) - a
    /// picture passed over undecoded is one never seen.
    /// </summary>
    public bool IsSettled => _primary is { } shown
        && string.Equals(_settledFor, shown.FullPath, StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// The name of the file whose picture is on screen, empty while none is:
    /// the full screen's bar says it (PreviewPane.BarPinned, 2026-10-07).
    /// It changes with the picture, not ahead of it.
    /// </summary>
    public string PictureName => _pictureOf is { } shown ? NameShown.Of(Path.GetFileName(shown)) : "";

    /// <summary>
    /// The rows of the list in their order - where the pane finds the
    /// pictures around the one on show, to decode them ahead
    /// (<see cref="PreviewNeighbors"/>). Null decodes nothing ahead: the
    /// second half of a split has no "next".
    /// </summary>
    public Func<IReadOnlyList<FileSystemEntry>>? Listing { get; init; }

    /// <summary>
    /// The text a row was found by, when it came from a search inside
    /// files - what the pane's find field opens with. Null for
    /// every other row.
    /// </summary>
    public Func<FileSystemEntry, string?>? FindTextFor { get; init; }

    /// <summary>
    /// The folder a search started in while the list shows its results,
    /// else null: the footer then names a file by its path from there
    /// (<see cref="ResultPath.Relative"/>) - a result's name alone does not
    /// say which of the folders below it is in.
    /// </summary>
    public Func<string?>? ResultsRoot { get; init; }

    /// <summary>
    /// Raised with every text the pane has just shown: what to find in it
    /// at once, or null. The pane opens its find field on the first match
    /// without taking the keyboard - the user is walking the results.
    /// </summary>
    public string? FindRequest { get; private set; }

    public PreviewKind Kind {
        get => _kind;
        private set {
            if (SetField(ref _kind, value)) {
                Raise(nameof(IsPlaceholderVisible));
                Raise(nameof(PlaceholderText));
                Raise(nameof(ShowsHelperSwitches));
                Raise(nameof(ShowHex));
            }
        }
    }

    public bool IsLoading {
        get => _isLoading;
        private set => SetField(ref _isLoading, value);
    }

    /// <summary>
    /// The folder census is still walking the tree.
    ///
    /// <para>
    /// Separate from <see cref="IsLoading"/>, which raises a veil over the
    /// whole pane, because most of what the census pane shows is ready
    /// before the walk starts: the folder's name, and the drive's capacity
    /// when it is one. Covering those to say "counting" hides information
    /// the user already has in order to announce information they do not.
    /// The spinner goes where the numbers will appear, and says what it is
    /// waiting for.
    /// </para>
    /// </summary>
    public bool IsCensusLoading {
        get => _isCensusLoading;
        private set => SetField(ref _isCensusLoading, value);
    }

    public string? Text {
        get => _text;
        private set => SetField(ref _text, value);
    }

    /// <summary>
    /// How <see cref="Text"/> wraps. A document read as its text
    /// is prose, a paragraph to a line, and a line of a thousand characters
    /// runs off the pane; a text file keeps its lines as they are.
    /// </summary>
    public System.Windows.TextWrapping TextWrap {
        get => _textWrap;
        private set => SetField(ref _textWrap, value);
    }

    /// <summary>
    /// The text or code on show is only the start of the file's - the pane
    /// draws the first megabyte, 200 000 characters at most. The find field
    /// still counts the matches past it (<see cref="CountPastShownAsync"/>)
    /// and says they are there to be seen by opening the file
    /// (decision of 2026-09-25).
    /// </summary>
    public bool TextGoesOn => _restPath is not null || _restText is not null;

    /// <summary>
    /// Where the note about the rest begins in <see cref="Text"/> or
    /// <see cref="CodeText"/> - what the find looks through, so the note's
    /// own words are not a match. Null when the whole text is on show.
    /// </summary>
    public int? ShownTextLength {
        get => _shownTextLength;
        private set => SetField(ref _shownTextLength, value);
    }

    public ImageSource? Image {
        get => _image;
        private set {
            if (SetField(ref _image, value)) {
                Raise(nameof(ZoomSource));
                // What the helpers made is about the picture that went.
                _helpersCts?.Cancel();
                _helpersCache = null;
                ShowHelpers(null);
            }
        }
    }

    /// <summary>
    /// What the pane fits into its width: the picture, or the picture
    /// through a helper's tone curve - except while Alt is held
    /// (<see cref="ReviewHelpers.Peek"/>). The size cap stays
    /// <see cref="Image"/>'s: the helper's copy may be smaller than the frame.
    /// </summary>
    public ImageSource? DisplayImage => !Peeking && _shownInstead is not null ? _shownInstead : _image;

    /// <summary>
    /// What the 1:1 zoom draws: the biggest picture there is of the file.
    /// For most that is <see cref="Image"/> itself. A RAW is fitted into
    /// the pane from its quick embedded preview, and the full-size JPEG
    /// that arrives a moment later (<see cref="LoadFullSizeAsync"/>) goes
    /// here and nowhere else: put in place of <see cref="Image"/>, the same
    /// picture resampled from four times the pixels was a visible twitch a
    /// quarter of a second after every arrow key - most of all on portrait
    /// frames, which the pane draws biggest (2026-09-21).
    /// </summary>
    public ImageSource? ZoomSource => _zoomImage ?? _image;

    /// <summary>What the 1:1 zoom draws: <see cref="ZoomSource"/>, or it through the tone curve. Sized by ZoomSource.</summary>
    public ImageSource? ZoomDisplay => !Peeking && _zoomInstead is not null ? _zoomInstead : ZoomSource;

    /// <summary>
    /// Device pixels of the whole frame on show, across - the most the
    /// fitted picture is drawn at. Not <see cref="Image"/>'s own size: that
    /// is decoded to the pane and would hold a picture
    /// smaller than the pane below what it could show.
    /// </summary>
    public double ImageCapWidth {
        get => _imageCapWidth;
        private set => SetField(ref _imageCapWidth, value);
    }

    /// <inheritdoc cref="ImageCapWidth"/>
    public double ImageCapHeight {
        get => _imageCapHeight;
        private set => SetField(ref _imageCapHeight, value);
    }

    /// <summary>
    /// A RAW's sensor decode is on its way (<see cref="ShowRawDecode"/>):
    /// the quick preview is on screen meanwhile, and a small spinner in the
    /// corner says the real frame is coming.
    /// </summary>
    public bool IsRawDecoding {
        get => _isRawDecoding;
        private set => SetField(ref _isRawDecoding, value);
    }

    /// <summary>
    /// The file on screen is a RAW — the only case where there are two
    /// pictures to choose between, so the only case that shows the switch.
    /// </summary>
    public bool IsRawImage {
        get => _isRawImage;
        private set => SetField(ref _isRawImage, value);
    }

    /// <summary>
    /// Show the sensor decode instead of the preview the camera embedded.
    /// The embedded one is what makes the pane instant (~10 ms against
    /// ~1150 ms) but it is a small JPEG the camera baked with its own
    /// rendering; the sensor decode is the actual frame. A mode rather than
    /// a per-file choice — someone comparing shots wants it to stay on.
    /// The embedded one still goes up first and the decode replaces it when
    /// ready (<see cref="LoadRawDecodeAsync"/>).
    /// </summary>
    public bool ShowRawDecode {
        get => _showRawDecode;
        set {
            if (SetField(ref _showRawDecode, value)) {
                SchedulePreviewUpdate();
            }
        }
    }

    /// <summary>The file on screen is an SVG - drawn or read as markup; it shows the switch between the two.</summary>
    public bool IsSvg {
        get => _isSvg;
        private set => SetField(ref _isSvg, value);
    }

    /// <summary>
    /// An SVG is shown as its markup rather than as the picture it draws.
    /// A mode, like <see cref="ShowRawDecode"/>: someone reading
    /// the markup of a folder of icons wants it to stay that way.
    /// </summary>
    public bool ShowSvgSource {
        get => _showSvgSource;
        set {
            if (SetField(ref _showSvgSource, value) && _isSvg) {
                SchedulePreviewUpdate();
            }
        }
    }

    /// <summary>The file on screen is a CSV or a TSV - a table or its text; it shows the switch between the two.</summary>
    public bool IsTableText {
        get => _isTableText;
        private set => SetField(ref _isTableText, value);
    }

    /// <summary>A text table is shown as its text rather than as a grid; a mode, as <see cref="ShowSvgSource"/> is.</summary>
    public bool ShowTableSource {
        get => _showTableSource;
        set {
            if (SetField(ref _showTableSource, value) && _isTableText) {
                SchedulePreviewUpdate();
            }
        }
    }

    public string? CodeText {
        get => _codeText;
        private set => SetField(ref _codeText, value);
    }

    /// <summary>The file shown as bytes (<see cref="PreviewKind.Hex"/>), its first page read.</summary>
    public HexFile? HexFile {
        get => _hexFile;
        private set => SetField(ref _hexFile, value);
    }

    /// <summary>The file on screen has the <c>0x</c> switch (<see cref="HexPolicy.Offers"/>).</summary>
    public bool CanShowHex {
        get => _canShowHex;
        private set => SetField(ref _canShowHex, value);
    }

    /// <summary>
    /// The file is shown as its bytes. Set by the <c>0x</c> switch for this
    /// file alone, not as a mode (decision 2026-12-15): a mode would turn
    /// every text after it into bytes, and a binary file goes to bytes by
    /// itself. Another file, and the choice is forgotten.
    /// </summary>
    public bool ShowHex {
        get => _kind == PreviewKind.Hex;
        set {
            if (value != (_kind == PreviewKind.Hex) && _canShowHex) {
                _hexChoice = value;
                _hexChoiceFor = _primary?.FullPath;
                SchedulePreviewUpdate();
            }
        }
    }

    public string? CodeExtension {
        get => _codeExtension;
        private set => SetField(ref _codeExtension, value);
    }

    public Uri? WebUri {
        get => _webUri;
        private set => SetField(ref _webUri, value);
    }

    public string? WebHtml {
        get => _webHtml;
        private set => SetField(ref _webHtml, value);
    }

    public Uri? GifUri {
        get => _gifUri;
        private set => SetField(ref _gifUri, value);
    }

    /// <summary>
    /// What the transport plays. One property for video and for audio,
    /// because it is one <c>MediaElement</c> and one set of play / pause /
    /// seek controls underneath both — an audio file is a video with
    /// nothing to draw, and giving it a transport of its own would have
    /// been a second copy of the same state machine.
    /// </summary>
    public Uri? MediaUri {
        get => _mediaUri;
        private set => SetField(ref _mediaUri, value);
    }

    /// <summary>
    /// How loud the transport plays, 0..1. One level for the window: the
    /// host keeps both halves of a split at the same one and remembers it
    /// between sessions (2026-10-08).
    /// </summary>
    public double MediaVolume {
        get => _mediaVolume;
        set => SetField(ref _mediaVolume, Math.Clamp(value, 0, 1));
    }

    /// <summary>
    /// What the file's tags say about the track. Null for everything that
    /// is not music, so the whole card binds its visibility to this.
    /// </summary>
    public AudioTrackInfo? Audio {
        get => _audio;
        private set {
            SetField(ref _audio, value);
            Raise(nameof(HasAudioText));
            Raise(nameof(AudioTitle));
            Raise(nameof(AudioArtist));
            Raise(nameof(AudioAlbum));
            Raise(nameof(AudioDetail));
            Raise(nameof(HasAudioArtist));
            Raise(nameof(HasAudioAlbum));
        }
    }

    /// <summary>The cover the file carries, decoded. Null when it carries none.</summary>
    public ImageSource? AudioCover {
        get => _audioCover;
        private set {
            SetField(ref _audioCover, value);
            Raise(nameof(HasAudioCover));
        }
    }

    public bool HasAudioCover => _audioCover is not null;

    /// <summary>A program's or a library's own icon, big - the card's picture.</summary>
    public ImageSource? ExecutableIcon {
        get => _executableIcon;
        private set => SetField(ref _executableIcon, value);
    }

    /// <summary>What the program calls itself - its description, or the file name when it has none.</summary>
    public string ExecutableTitle {
        get => _executableTitle;
        private set => SetField(ref _executableTitle, NameShown.Of(value));
    }

    /// <summary>The card's lines: version, publisher, platform, signature - whichever the file has.</summary>
    public IReadOnlyList<PreviewFact> ExecutableFacts {
        get => _executableFacts;
        private set => SetField(ref _executableFacts, value);
    }

    /// <summary>
    /// The program on the card is too big for its signature to be checked
    /// unasked (<see cref="SignatureByItselfBytes"/>), and it has not been:
    /// the card offers the check.
    /// </summary>
    public bool CanCheckSignature {
        get => _canCheckSignature;
        private set {
            if (SetField(ref _canCheckSignature, value)) {
                CheckSignatureCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>Checks the big program's signature - see <see cref="CanCheckSignature"/>.</summary>
    public RelayCommand CheckSignatureCommand { get; }

    public bool HasAudioText => _audio is not null;

    /// <summary>
    /// The title, falling back to the file name. A track whose tags were
    /// never filled in is still a track, and an empty headline over a
    /// transport says less than the name the user is looking at in the
    /// list.
    /// </summary>
    public string AudioTitle =>
        _audio?.Title ?? (_primary is null ? "" : NameShown.Of(Path.GetFileNameWithoutExtension(_primary.Name)));

    public string AudioArtist => _audio?.Artist ?? "";

    public bool HasAudioArtist => !string.IsNullOrEmpty(_audio?.Artist);

    /// <summary>
    /// Album and year on one line — they are one fact about the release.
    /// The year only beside an album, and only the year: a WAV's creation
    /// stamp (<c>ICRD</c>, "2026-04-02T17:32:14-05:00") on its own is when
    /// a file was written, not something about the sound (2026-10-27).
    /// </summary>
    public string AudioAlbum {
        get {
            if (_audio?.Album is not { } album) {
                return "";
            }

            string? year = _audio.Year is { Length: >= 4 } stamp && stamp[..4].All(char.IsAsciiDigit) ? stamp[..4] : null;

            return year is null ? album : album + SummaryText.Gap + year;
        }
    }

    public bool HasAudioAlbum => AudioAlbum.Length > 0;

    /// <summary>
    /// The technical line under the name: codec, bitrate, sampling rate,
    /// bit depth, channels. Whatever of it the container actually stated —
    /// a missing figure is left out rather than printed as a zero.
    /// </summary>
    public string AudioDetail {
        get {
            if (_audio is null) {
                return "";
            }

            var parts = new List<string>();
            if (_audio.Codec is { } codec) {
                parts.Add(codec);
            }
            if (_audio.BitrateKbps is { } kbps and > 0) {
                parts.Add(string.Format(Strings.PreviewAudioBitrate, kbps));
            }
            if (_audio.SampleRate is { } rate and > 0) {
                parts.Add(string.Format(Strings.PreviewAudioSampleRate, rate / 1000.0));
            }
            if (_audio.BitDepth is { } bits and > 0) {
                parts.Add(string.Format(Strings.MediaBitDepth, bits));
            }
            if (Preview.MediaRows.Layout(_audio.Channels ?? 0) is { } layout) {
                parts.Add(layout);
            }

            return string.Join(SummaryText.Gap, parts);
        }
    }


    /// <summary>
    /// The model, ready for a <c>Viewport3D</c>: one drawable per material.
    /// Everything in it is frozen, because it is built on a worker thread
    /// and a live WPF object cannot cross to the dispatcher.
    /// </summary>
    public IReadOnlyList<ModelPart> ModelParts {
        get => _modelParts;
        private set {
            SetField(ref _modelParts, value);
            Raise(nameof(HasModel));
        }
    }

    public bool HasModel => _modelParts.Count > 0;

    /// <summary>Middle of the model's bounding box — what the camera looks at.</summary>
    public Point3D ModelCenter {
        get => _modelCenter;
        private set => SetField(ref _modelCenter, value);
    }

    /// <summary>
    /// Half the model's longest side. The camera distance and the lights
    /// are both scaled by it, so a model in millimetres and the same model
    /// in metres frame identically.
    /// </summary>
    public double ModelRadius {
        get => _modelRadius;
        private set => SetField(ref _modelRadius, value);
    }

    /// <summary>The font on screen (<see cref="PreviewKind.Font"/>); null for anything else.</summary>
    public FontFace? Font {
        get => _font;
        private set {
            if (SetField(ref _font, value)) {
                FontSamples = value is null ? Array.Empty<FontSample>() : FontCard.Samples(value, _fontSampleText);
            }
        }
    }

    /// <summary>The card's sample lines: the pangram or the user's text at each size, then the alphabet (<see cref="FontCard.Samples"/>).</summary>
    public IReadOnlyList<FontSample> FontSamples {
        get => _fontSamples;
        private set => SetField(ref _fontSamples, value);
    }

    /// <summary>
    /// The text the fonts are set in - the card's and the list's; empty for
    /// a pangram. One for every font and both panes, kept between runs
    /// (<c>SessionState.FontSampleText</c>): the window hands it over.
    /// </summary>
    public string FontSampleText {
        get => _fontSampleText;
        set {
            if (!SetField(ref _fontSampleText, value ?? "")) {
                return;
            }
            if (_font is { } face) {
                FontSamples = FontCard.Samples(face, _fontSampleText);
            }
            foreach (var row in _fontRows) {
                if (row.Face is { } read) {
                    row.Runs = FontCard.Line(read, _fontSampleText);
                }
            }
        }
    }

    /// <summary>The list's text size (<see cref="FontStack.MinSize"/> to <see cref="FontStack.MaxSize"/>), kept as the text is.</summary>
    public double FontSampleSize {
        get => _fontSampleSize;
        set {
            if (SetField(ref _fontSampleSize, Math.Round(Math.Clamp(value, FontStack.MinSize, FontStack.MaxSize)))) {
                Raise(nameof(FontSampleSizeHint));
                Raise(nameof(FontLineHeight));
                Raise(nameof(FontRowMaxHeight));
            }
        }
    }

    /// <summary>A line of a row's text: fixed, so that two of them are a height the row is cut at.</summary>
    public double FontLineHeight => Math.Ceiling(_fontSampleSize * 1.3);

    /// <summary>A row's text wraps to two lines at most (decision 2026-12-15, view D).</summary>
    public double FontRowMaxHeight => FontLineHeight * 2;

    public string FontSampleSizeHint => string.Format(CultureInfo.CurrentCulture, Strings.PreviewFontSizeHint, _fontSampleSize);

    /// <summary>The list of fonts (<see cref="PreviewKind.Fonts"/>): a row a face, in listing order.</summary>
    public IReadOnlyList<FontRow> FontRows {
        get => _fontRows;
        private set => SetField(ref _fontRows, value);
    }

    /// <summary>"12 more..." under the list past <see cref="FontStack.MaxFonts"/>; empty otherwise.</summary>
    public string FontsMore {
        get => _fontsMore;
        private set {
            if (SetField(ref _fontsMore, value)) {
                Raise(nameof(HasFontsMore));
            }
        }
    }

    public bool HasFontsMore => _fontsMore.Length > 0;

    /// <summary>"and 3 other files" over the list, when the selection holds more than fonts; empty otherwise.</summary>
    public string FontsOthers {
        get => _fontsOthers;
        private set {
            if (SetField(ref _fontsOthers, value)) {
                Raise(nameof(HasFontsOthers));
            }
        }
    }

    public bool HasFontsOthers => _fontsOthers.Length > 0;

    /// <summary>
    /// Two fonts or more selected (<see cref="FontStack"/>): the pane lists
    /// them, one text in each, instead of one font's card; null otherwise.
    /// The same fonts again - a selection event that changed nothing - keep
    /// what is shown.
    /// </summary>
    public void SetFonts(FontStack? fonts) {
        if (fonts is null && _fontStack is null) {
            return;
        }
        if (fonts is not null && _fontStack is { } shown && shown.Others == fonts.Others
            && shown.Fonts.Select(e => e.FullPath).SequenceEqual(fonts.Fonts.Select(e => e.FullPath), StringComparer.OrdinalIgnoreCase)) {
            return;
        }

        _fontStack = fonts;
        SchedulePreviewUpdate();
    }

    /// <summary>A row of the list clicked: in a folder's list, into the folder with its file under the caret; in a selection, nothing.</summary>
    public void ChooseFontRow(FontRow row) {
        if (_insideShown) {
            RevealRequested?.Invoke(this, row.FullPath);
        }
    }

    /// <summary>How the model opens turned: as it was last left (<see cref="IModelViews"/>), or the default view.</summary>
    public ModelView ModelView { get; private set; } = ModelView.Default;

    /// <summary>Triangle and vertex counts, for the footer under the viewport.</summary>
    public string ModelDetail {
        get => _modelDetail;
        private set => SetField(ref _modelDetail, value);
    }

    /// <summary>The model's edges for the wireframe; null past <see cref="MeshWire.MaxEdges"/>, and the switch is off.</summary>
    public ModelWire? ModelWire {
        get => _modelWire;
        private set {
            SetField(ref _modelWire, value);
            Raise(nameof(HasModelWire));
        }
    }

    public bool HasModelWire => _modelWire is not null;

    /// <summary>The model's colours are dark: the wireframe over them goes light.</summary>
    public bool ModelDark { get; private set; }

    /// <summary>
    /// The switches under the model: shading and shine, the file's colours
    /// (off - clay), the wireframe, back faces in pink. For the window's
    /// session, as the review helpers.
    /// </summary>
    public bool ModelLit {
        get => _modelLit;
        set => SetField(ref _modelLit, value);
    }

    public bool ModelTextured {
        get => _modelTextured;
        set => SetField(ref _modelTextured, value);
    }

    public bool ModelWireOn {
        get => _modelWireOn;
        set => SetField(ref _modelWireOn, value);
    }

    public bool ModelBackOn {
        get => _modelBackOn;
        set => SetField(ref _modelBackOn, value);
    }

    /// <summary>
    /// File for the rich-text viewer (<c>.rtf</c>). A path rather than a
    /// document: WPF parses RTF itself, but only into a
    /// <c>FlowDocument</c>, which is a UI object and belongs on the other
    /// side of the binding.
    /// </summary>
    public string? DocumentPath {
        get => _documentPath;
        private set => SetField(ref _documentPath, value);
    }

    /// <summary>
    /// What the previewed <c>.lnk</c> points at, when the selection is a
    /// shortcut and its target still exists. The pane shows the target's
    /// content, so the footer has to say whose content it is — and offer
    /// the way over to it.
    /// </summary>
    public string? LinkTarget {
        get => _linkTarget;
        private set {
            if (SetField(ref _linkTarget, value)) {
                Raise(nameof(HasLinkTarget));
                Raise(nameof(LinkTargetName));
                GoToLinkTargetCommand.RaiseCanExecuteChanged();
            }
        }
    }

    public bool HasLinkTarget => !string.IsNullOrEmpty(_linkTarget);

    /// <summary>
    /// "Running: copy" while an operation of the user's is on the file
    /// shown, "Queued: ..." while it has it claimed and is busy elsewhere;
    /// empty otherwise.
    /// </summary>
    public string WorkLine {
        get => _workLine;
        private set {
            if (SetField(ref _workLine, value)) {
                Raise(nameof(HasWorkLine));
            }
        }
    }

    public bool HasWorkLine => _workLine.Length > 0;

    /// <summary>Target's file name, for the button caption.</summary>
    public string LinkTargetName => _linkTarget is null ? "" : NameShown.Of(Path.GetFileName(_linkTarget.TrimEnd(Path.DirectorySeparatorChar)));

    /// <summary>Goes to the file the shortcut points at: its folder, selected and scrolled to.</summary>
    public RelayCommand GoToLinkTargetCommand { get; }

    public ImageMetadata? ImageMetadata {
        get => _imageMetadata;
        private set => SetField(ref _imageMetadata, value);
    }

    public string Summary {
        get => _summary;
        private set {
            if (SetField(ref _summary, value)) {
                Raise(nameof(SummaryHead));
                Raise(nameof(SummaryRest));
            }
        }
    }

    /// <summary>The first line of <see cref="Summary"/> - the name. The footer draws <see cref="SummaryNote"/> after it.</summary>
    public string SummaryHead => _summary.IndexOf('\n') is >= 0 and int end ? _summary[..end] : _summary;

    /// <summary>The lines under the name, line break included; empty when there are none.</summary>
    public string SummaryRest => _summary.IndexOf('\n') is >= 0 and int end ? _summary[end..] : "";

    /// <summary>A video's streams under the summary, a row each (<see cref="Preview.MediaRows"/>); empty for anything else.</summary>
    public IReadOnlyList<MediaRow> MediaRows {
        get => _mediaRows;
        private set {
            if (SetField(ref _mediaRows, value)) {
                Raise(nameof(HasMediaRows));
            }
        }
    }

    public bool HasMediaRows => _mediaRows.Count > 0;

    /// <summary>A video's subtitles on one line under its rows; empty when it has none.</summary>
    public string MediaSubtitles {
        get => _mediaSubtitles;
        private set {
            if (SetField(ref _mediaSubtitles, value)) {
                Raise(nameof(HasMediaSubtitles));
            }
        }
    }

    public bool HasMediaSubtitles => _mediaSubtitles.Length > 0;

    /// <summary>
    /// The mention of the file's sidecars beside its name: "(+.xmp)", dim,
    /// and nothing more (<see cref="CompanionLabel"/>). It used to be a line
    /// of its own with their full names, which made the footer of a
    /// photograph with a sidecar a line taller than its neighbour's - and
    /// the picture above it, fitted by height, a line shorter.
    /// </summary>
    public string SummaryNote {
        get => _summaryNote;
        private set => SetField(ref _summaryNote, value);
    }

    // --- Companion ("integrated item") block ---------------------------
    // Everything below describes the sidecars folded into the selected
    // row. It sits under the summary in the preview footer, which is where
    // the answer to "what is this file's GUID / how did I rate this shot"
    // belongs: next to the file, not behind a dialog.

    /// <summary>Unity asset GUID, or null when the selection has no <c>.meta</c>.</summary>
    public string? UnityGuid {
        get => _unityGuid;
        private set {
            if (SetField(ref _unityGuid, value)) {
                Raise(nameof(HasUnityGuid));
                Raise(nameof(HasUnityMeta));
            }
        }
    }

    public bool HasUnityGuid => !string.IsNullOrEmpty(_unityGuid);

    /// <summary>A <c>.meta</c> with something to show - the only sidecar that gets rows of its own in the footer.</summary>
    public bool HasUnityMeta => HasUnityGuid || !string.IsNullOrEmpty(_unityDetail);

    /// <summary>Importer name / "folder asset" — context for the GUID above.</summary>
    public string? UnityDetail {
        get => _unityDetail;
        private set {
            if (SetField(ref _unityDetail, value)) {
                Raise(nameof(HasUnityMeta));
            }
        }
    }

    /// <summary>
    /// Whether the rating row has anything to do: the selection carries a
    /// sidecar whose rating can be shown and edited (a RawTherapee
    /// <c>.pp3</c> or an XMP), or it is a picture that could have one.
    /// </summary>
    public bool HasRating => _ratingSidecars.Count > 0 || _ratingTarget is not null;

    /// <summary>
    /// True for a picture with no rating sidecar yet: the stars are there
    /// to be clicked, and the first click creates the file. Shown differently
    /// from a real rating — five hollow stars that mean "not rated" and five
    /// that mean "no file to rate into" are not the same statement. Stars
    /// the camera wrote into the photo are a real rating, shown as one.
    /// </summary>
    public bool IsRatingUnsaved => _ratingSidecars.Count == 0 && _ratingTarget is not null && !_ratingInPhoto;

    /// <summary>
    /// The stars' tooltip: the files a star writes into; or that the stars
    /// are the photo's own and a click makes a sidecar over them (decision
    /// 2026-10-01: the camera's stars look like any, the tooltip tells); or
    /// that a click makes the first sidecar.
    /// </summary>
    public string RatingTip => _ratingSidecars.Count > 0
        ? string.Format(Strings.PreviewRatingWrittenTo, string.Join(", ", _ratingSidecars.Select(Path.GetFileName)))
        : _ratingInPhoto ? Strings.PreviewRatingInPhoto : Strings.PreviewRatingUnsaved;

    /// <summary>Stars currently written in the sidecar, 0…5.</summary>
    public int Rank {
        get => _rank;
        private set => SetField(ref _rank, value);
    }

    /// <summary>
    /// The five colour swatches, always present so the row doesn't change
    /// shape as the selection moves. Which one reads as chosen is the
    /// swatch's own <c>IsSelected</c>.
    /// </summary>
    public IReadOnlyList<ColorLabelViewModel> ColorLabelChoices { get; }

    /// <summary>Free-text colour label an XMP carried that isn't one of the standard five.</summary>
    public string CustomColorLabel {
        get => _customColorLabel;
        private set => SetField(ref _customColorLabel, value);
    }

    /// <summary>
    /// How many other files a star or a swatch would write to besides the
    /// one on screen - the rest of a multi-selection the file is part of.
    /// Zero for a single file, and for a file shown outside its selection.
    /// </summary>
    public int RatingOthersCount =>
        _primary is null || _selection.Count < 2
            || !_selection.Any(e => string.Equals(e.FullPath, _primary.FullPath, StringComparison.OrdinalIgnoreCase))
            ? 0
            : _selection.Count - 1;

    public bool HasRatingOthers => RatingOthersCount > 0;

    /// <summary>"и ещё 4" beside the stars, when the click is about more than the picture shown.</summary>
    public string RatingOthers => HasRatingOthers ? string.Format(Strings.PreviewRatingOthers, RatingOthersCount) : "";

    public string RatingOthersHint => HasRatingOthers ? string.Format(Strings.PreviewRatingOthersHint, RatingOthersCount) : "";

    /// <summary>Writes a new star count into the sidecar. Parameter is the star clicked, 1…5.</summary>
    public RelayCommand SetRankCommand { get; }

    /// <summary>Writes a colour label into the sidecar. Parameter is the swatch index, 1…5.</summary>
    public RelayCommand SetColorLabelCommand { get; }

    /// <summary>Puts the Unity GUID on the clipboard — the reason it's shown at all.</summary>
    public RelayCommand CopyGuidCommand { get; }

    /// <summary>Status line for the last companion write, shown next to the stars.</summary>
    public string CompanionStatus {
        get => _companionStatus;
        private set => SetField(ref _companionStatus, value);
    }


    /// <summary>
    /// "Select a file" when there is none, "no preview" when it could not be
    /// shown. Not while a file's first load is still on its way: a pane
    /// just shown - the second half of a split, a picture full screen -
    /// has nothing up yet, and "select a file" over a selected file until
    /// the picture comes is a frame that says the wrong thing (pillar 4).
    /// </summary>
    public bool IsPlaceholderVisible =>
        _isVisible && (_kind == PreviewKind.Unsupported
            || (_kind == PreviewKind.None && _primary is not { Kind: EntryKind.File }));

    /// <summary>The file the pane is showing, while it is shown - what the gallery's helpers work out first.</summary>
    public string? ShownPath => _isVisible ? _primary?.FullPath : null;

    /// <summary>
    /// A file needs an extension from the Microsoft Store (<see cref="StoreCodecs"/>):
    /// the placeholder says which, and a button under it opens its page -
    /// the system's own way to get it (pillar 3).
    /// </summary>
    public bool HasStoreHint => _missingCodec != MissingCodec.None;

    /// <summary>Opens the Store's page of the extension <see cref="HasStoreHint"/> names.</summary>
    public RelayCommand OpenStoreCommand { get; }

    public string PlaceholderText =>
        _kind == PreviewKind.None ? Strings.PreviewSelectFile
        : _linkBroken ? Strings.PreviewLinkBroken
        : _linkOnNetwork ? Strings.PreviewLinkOnNetwork
        // An entry too big to unpack for a look. Everything else inside an
        // archive is previewed off its scratch copy, and a format the pane
        // cannot read says so in the ordinary words.
        : _archiveEntryTooBig ? (DevicePath.Is(_primary?.FullPath) ? Strings.PreviewDeviceTooBig : Strings.PreviewArchiveTooBig)
        : _mediaProblem is { } problem ? problem
        : _missingCodec == MissingCodec.Hevc ? Strings.PreviewNeedsHevc
        : _missingCodec != MissingCodec.None ? string.Format(Strings.PreviewNeedsCodec, _missingFor, StoreName(_missingCodec))
        : _lockedBy is { Length: > 0 } holders ? string.Format(Strings.PreviewFileLockedBy, holders)
        : _lockedBy is not null ? Strings.PreviewFileLocked
        : Strings.PreviewUnsupported;


    // --- Folder census (B2) --------------------------------------------
    // What the content area shows when the selection is a folder, or when
    // nothing is selected and the current folder is the subject. A grid of
    // thumbnails was the alternative; the census answers "what is in here
    // and what is eating the space", which is the question a folder
    // actually raises.

    /// <summary>Headline over the type table: file / folder counts and total size.</summary>
    public string FolderHeadline {
        get => _folderHeadline;
        private set => SetField(ref _folderHeadline, value);
    }

    /// <summary>Name of the folder being described.</summary>
    public string FolderTitle {
        get => _folderTitle;
        private set => SetField(ref _folderTitle, NameShown.Of(value));
    }

    /// <summary>Non-empty when the walk hit its budget and the numbers are a floor.</summary>
    public string FolderNote {
        get => _folderNote;
        private set {
            if (SetField(ref _folderNote, value)) {
                Raise(nameof(HasFolderNote));
            }
        }
    }

    public bool HasFolderNote => _folderNote.Length > 0;

    /// <summary>What an empty census says: the folder is empty, or the search found nothing.</summary>
    public string FolderEmptyText {
        get => _folderEmptyText;
        private set => SetField(ref _folderEmptyText, value);
    }

    /// <summary>Biggest file types first, with a bar proportional to their share.</summary>
    public ObservableCollection<CensusRow> FolderTypes { get; } = new();

    /// <summary>The folders right under the one counted, biggest first.</summary>
    public ObservableCollection<CensusRow> FolderSubfolders { get; } = new();

    private string _folderSubfoldersMore = "";

    /// <summary>"и ещё 12" under the subfolders, when not all of them made the list.</summary>
    public string FolderSubfoldersMore {
        get => _folderSubfoldersMore;
        private set {
            if (SetField(ref _folderSubfoldersMore, value)) {
                Raise(nameof(HasFolderSubfoldersMore));
            }
        }
    }

    public bool HasFolderSubfoldersMore => _folderSubfoldersMore.Length > 0;

    /// <summary>A line of the census clicked: this folder, these files in it (its path, the extension).</summary>
    public event Action<string, string>? CensusTypeChosen;

    /// <summary>A line of the census clicked: this subfolder (its path).</summary>
    public event Action<string>? CensusFolderChosen;


    // --- Archive listing -------------------------------------------------
    // An archive file selected in an ordinary folder. The census above
    // cannot describe it - it walks the filesystem, and what is inside an
    // archive is not on one - so the first level is listed instead, which
    // is the question "what is in this zip" asked plainly.

    /// <summary>Counts and the archive file's own size, over the listing.</summary>
    public string ArchiveHeadline {
        get => _archiveHeadline;
        private set => SetField(ref _archiveHeadline, value);
    }

    /// <summary>"and N more" when the listing was cut at the ceiling; blank otherwise.</summary>
    public string ArchiveMore {
        get => _archiveMore;
        private set {
            if (SetField(ref _archiveMore, value)) {
                Raise(nameof(HasArchiveMore));
            }
        }
    }

    public bool HasArchiveMore => _archiveMore.Length > 0;

    /// <summary>First level of the archive, folders first.</summary>
    public ObservableCollection<ArchiveEntryRow> ArchiveEntries { get; } = new();


    // --- Volume block ---------------------------------------------------
    // A drive root is a folder like any other as far as the census goes,
    // but "what is in here" is the wrong first question about a disk. The
    // one the user is actually asking — how full is it, and what is it —
    // is answered above the census, from the volume itself rather than
    // from a walk.

    /// <summary>True when the folder on screen is the root of a volume.</summary>
    public bool HasVolume => _volume is not null;

    /// <summary>Volume label, or the drive letter when the volume is unnamed.</summary>
    public string VolumeLabel => _volume is null
        ? ""
        : _volume.Label.Length > 0 ? _volume.Label : _volume.Root;

    /// <summary>File system and kind: "NTFS   Локальный диск".</summary>
    public string VolumeDetail {
        get {
            if (_volume is null) {
                return "";
            }
            if (!_volume.IsReady) {
                return Strings.PreviewVolumeNotReady;
            }

            var parts = new List<string>();
            if (_volume.FileSystem.Length > 0) {
                parts.Add(_volume.FileSystem);
            }
            parts.Add(DescribeKind(_volume.Kind));

            return string.Join(SummaryText.Gap, parts);
        }
    }

    /// <summary>"Занято 412 GB из 931 GB" — the headline number for a disk.</summary>
    public string VolumeUsage => _volume is not { IsReady: true, TotalBytes: > 0 }
        ? ""
        : string.Format(
            Strings.PreviewVolumeUsage,
            SizeFormatter.Format(_volume.UsedBytes),
            SizeFormatter.Format(_volume.TotalBytes));

    /// <summary>"Свободно 519 GB" — the number people actually go looking for.</summary>
    public string VolumeFree => _volume is not { IsReady: true, TotalBytes: > 0 }
        ? ""
        : string.Format(Strings.PreviewVolumeFree, SizeFormatter.Format(_volume.FreeBytes));

    /// <summary>Width of the filled part of the capacity bar, as a percentage of the track.</summary>
    public double VolumeUsedPercent => (_volume?.UsedFraction ?? 0) * 100;

    /// <summary>
    /// The bar turns amber and then red as the disk fills (<see cref="VolumeInfo.Fill"/>).
    /// Explorer does the same thing and it is the one piece of colour on
    /// this panel that carries information rather than decoration.
    /// </summary>
    public Brush VolumeBarColor => VolumeFillBrushConverter.BrushOf(_volume?.Fill ?? VolumeFill.Normal);


    // --- Review helpers (RAWHELPERS) -----------------------------------
    // Marks and numbers over a photograph while picking the keepers: edges
    // in focus, clipped channels, the levels, where the camera focused, a
    // look into the shadows. Only shown, never written: the file stays as
    // the camera made it.

    /// <summary>The switches - for the buttons in the footer.</summary>
    public ReviewHelpers? Helpers => _helpers;

    /// <summary>What the helpers draw over the fitted picture: peaking, clipping, autofocus frames. Null when nothing, and while Alt is held.</summary>
    public ImageSource? Overlay => Peeking ? null : _overlay;

    /// <summary>The same over the 1:1 zoom, at the zoom's resolution.</summary>
    public ImageSource? ZoomOverlay => Peeking ? null : _zoomOverlay;

    /// <summary>The levels of the picture on screen, while the histogram helper is on.</summary>
    public HistogramData? Histogram {
        get => _histogram;
        private set {
            if (SetField(ref _histogram, value)) {
                Raise(nameof(HasHistogram));
                Raise(nameof(HistogramOverBar));
                Raise(nameof(HistogramUnderBar));
                Raise(nameof(HistogramTip));
            }
        }
    }

    public bool HasHistogram => _histogram is not null;

    /// <summary>The red, green and blue of <see cref="Histogram"/>, as outlines on a chart of <see cref="HistogramWidth"/> by <see cref="HistogramHeight"/>.</summary>
    public PointCollection? HistogramRed => _histogramOutline?[0];

    public PointCollection? HistogramGreen => _histogramOutline?[1];

    public PointCollection? HistogramBlue => _histogramOutline?[2];

    /// <summary>How tall the bar at the right of the chart stands: the share of the frame burnt out.</summary>
    public double HistogramOverBar => ClipBar(_histogram?.Over);

    /// <summary>The same at the left, for what is crushed to black.</summary>
    public double HistogramUnderBar => ClipBar(_histogram?.Under);

    /// <summary>The two shares in words, for the chart's tooltip.</summary>
    public string HistogramTip => _histogram is null
        ? ""
        : string.Format(Strings.HelperHistNote, _histogram.Over * 100, _histogram.Under * 100);

    /// <summary>The sharpness score of the picture shown, 0..100, while the sharpness helper is on; null when there is none to give.</summary>
    public double? SharpnessScore {
        get => _sharpnessScore;
        private set {
            if (SetField(ref _sharpnessScore, value)) {
                Raise(nameof(HasSharpnessScore));
                Raise(nameof(SharpnessText));
                Raise(nameof(SharpnessTip));
            }
        }
    }

    public bool HasSharpnessScore => _sharpnessScore is not null;

    /// <summary>The file on show carries a pin - the pin on the picture's bar, full screen and in the split.</summary>
    public bool IsPrimaryPinned => _primary?.IsPinned == true;

    public string SharpnessText => _sharpnessScore is { } score ? score.ToString("0") : "";

    public string SharpnessTip => _sharpnessScore is { } score
        ? string.Format(Strings.HelperSharpScoreTip, score)
        : "";

    /// <summary>Some helper is switched on.</summary>
    public bool HelpersActive => _helpers?.AnyOn == true;

    /// <summary>The list draws the open folder as a gallery, whose cells carry the helpers too (MainViewModel.ViewMode).</summary>
    public bool ListIsGallery {
        get => _listIsGallery;
        set {
            if (SetField(ref _listIsGallery, value)) {
                Raise(nameof(ShowsHelperSwitches));
                // Nothing selected: the open folder's inside or its census
                // turns on the gallery (FolderInside.Applies).
                if (_isVisible && _primary is null) {
                    SchedulePreviewUpdate();
                }
            }
        }
    }

    /// <summary>
    /// The helpers' switches in the footer: under a picture, and under the
    /// open folder - nothing selected - while it is a gallery: the helpers
    /// on its cells are switched without picking a photo first (2026-10-23).
    /// </summary>
    public bool ShowsHelperSwitches => _kind == PreviewKind.Image
        || (_kind == PreviewKind.Folder && _primary is null && _listIsGallery);

    private bool Peeking => _helpers?.Peek == true;


    /// <summary>
    /// The switches to follow. One set for the window: both halves of a
    /// split show the same helpers, and the footer's buttons edit it.
    /// </summary>
    public void SetHelpers(ReviewHelpers helpers) {
        _helpers = helpers;
        helpers.PropertyChanged += OnHelpersChanged;
        Raise(nameof(Helpers));
        ScheduleHelpers();
    }


    private void OnHelpersChanged(object? sender, PropertyChangedEventArgs e) {
        // Alt held or let go: the same pictures, shown or hidden.
        if (e.PropertyName == nameof(ReviewHelpers.Peek)) {
            RaiseShown();

            return;
        }

        ScheduleHelpers();
    }


    /// <summary>
    /// Works the helpers out again for the pictures on screen - a switch
    /// moved, a new picture is up, the bigger one arrived. With every
    /// helper off it costs nothing and keeps nothing.
    /// </summary>
    private void ScheduleHelpers() {
        _helpersCts?.Cancel();
        _helpersCts = null;
        Raise(nameof(HelpersActive));
        if (_helpers is not { AnyOn: true } helpers) {
            // The cache stays: it belongs to the picture, not to the
            // switches, and a helper switched off and on again on the same
            // photograph must not measure it a second time. It goes when the
            // picture does (the Image setter).
            ShowHelpers(null);

            return;
        }
        if (_kind != PreviewKind.Image || _image is not BitmapSource fit || ZoomSource is not BitmapSource full) {
            return;
        }

        // Tied to the load as well: a new selection cancels it with the
        // load that brought these pictures.
        _helpersCts = CancellationTokenSource.CreateLinkedTokenSource(_epoch.Current);
        var request = new ReviewOverlay.Request(
            helpers.Peaking, helpers.Sharpness, helpers.Clipping, helpers.Histogram, helpers.AfPoints,
            helpers.Shadows ? ToneCurve.Shadows() : helpers.Highlights ? ToneCurve.Highlights() : null,
            _imageMetadata?.AfPoints, FullReady: !_fullPending, _primary?.FullPath,
            FileStamp.Of(_primary?.ModifiedUtc ?? default, _primary?.Size), Noisy: _showRawDecode,
            ColorOf(Palette.ReviewPeaking), ColorOf(Palette.ReviewUnder),
            ColorOf(Palette.ReviewAfFocused), ColorOf(Palette.ReviewAfOther),
            HistogramWidth, HistogramHeight);
        RecomputeHelpersAsync(fit, full, request, _helpersCache, _helpersCts.Token).Forget(Log.Current, "RecomputeHelpers");
    }

    private async Task RecomputeHelpersAsync(
        BitmapSource fit, BitmapSource full, ReviewOverlay.Request request, ReviewOverlay.Cache? cache, CancellationToken ct) {
        ReviewOverlay.Result result;
        try {
            result = await Task.Run(() => {
                using var measure = PerfLog.Measure("bg.helpers");

                return ReviewOverlay.Build(fit, full, request, cache, ct);
            }, ct);
        } catch (OperationCanceledException) {
            return;
        } catch (Exception ex) {
            Log.Warn($"Preview: review helpers failed - {ex.Message}");

            return;
        }

        // Only for the pictures it was worked out for: the selection may
        // have moved on while it ran, or the bigger picture arrived.
        if (ct.IsCancellationRequested || !ReferenceEquals(_image, fit) || !ReferenceEquals(ZoomSource, full)) {
            return;
        }

        _helpersCache = result.Cache;
        ShowHelpers(result);
    }

    private void ShowHelpers(ReviewOverlay.Result? result) {
        _shownInstead = result?.Instead;
        _overlay = result?.Overlay;
        _zoomInstead = result?.ZoomInstead;
        _zoomOverlay = result?.ZoomOverlay;
        RaiseShown();
        _histogramOutline = result?.Outline;
        Raise(nameof(HistogramRed));
        Raise(nameof(HistogramGreen));
        Raise(nameof(HistogramBlue));
        Histogram = result?.Histogram;
        SharpnessScore = result?.Score;
    }

    /// <summary>What the pane draws for the pictures - with the helpers, or without them while Alt is held.</summary>
    private void RaiseShown() {
        Raise(nameof(DisplayImage));
        Raise(nameof(Overlay));
        Raise(nameof(ZoomDisplay));
        Raise(nameof(ZoomOverlay));
    }

    /// <summary>
    /// The height of a clipping bar, in layout units: nothing at all below
    /// a twentieth of a percent of the frame, the chart's full height at
    /// <see cref="FullClipShare"/>, and never thinner than three units in
    /// between - a bar that cannot be seen says nothing.
    /// </summary>
    private static double ClipBar(double? share) {
        if (share is not { } value || value < ClipNoticeShare) {
            return 0;
        }

        return Math.Max(3, Math.Round(HistogramHeight * Math.Clamp(value / FullClipShare, 0, 1)));
    }


    private static Color ColorOf(Brush brush) {
        return brush is SolidColorBrush solid ? solid.Color : Colors.Magenta;
    }


    // --- Inputs from MainViewModel -------------------------------------

    public void SetVisible(bool visible) {
        if (_isVisible == visible) {
            return;
        }
        _isVisible = visible;
        if (!visible) {
            // A pane nobody sees holds no frames: the split's second half
            // between pairs, the pane put away (PictureMemory).
            _pictures.Clear();
        } else {
            // The picture the pane comes back to was selected some time
            // ago: that time is not what preview.shown measures.
            _shownMeasured = true;
        }
        Raise(nameof(IsPlaceholderVisible));
        SchedulePreviewUpdate();
        ScheduleSummaryUpdate();
        ScheduleCompanionUpdate();
    }

    public void SetPrimary(FileSystemEntry? entry) {
        if (ReferenceEquals(_primary, entry)) {
            return;
        }

        // The same file in a new row object. The listing replaces a row
        // whenever anything about it changes, and a rating written into its
        // sidecar is the everyday case — nothing the preview shows has moved,
        // so re-decoding a 30 MB RAW to draw the same picture would be a
        // second of nothing for no reason. Only the sidecar block is re-read.
        bool sameFile = entry is not null && _primary is not null
            && string.Equals(entry.FullPath, _primary.FullPath, StringComparison.OrdinalIgnoreCase)
            && entry.Size == _primary.Size
            && entry.ModifiedUtc == _primary.ModifiedUtc;

        if (!sameFile) {
            long now = Stopwatch.GetTimestamp();
            _primaryBurst = !WalksEveryPicture && _primaryChangedAt != 0
                && Stopwatch.GetElapsedTime(_primaryChangedAt, now).TotalMilliseconds < BurstMs;
            _primaryChangedAt = now;
            // Measured only when the pane can show it: a selection moved
            // while the pane was put away is not a wait.
            _shownMeasured = !_isVisible;
            _previousPrimaryPath = _primary?.FullPath;
        }
        _primary = entry;
        Raise(nameof(IsPlaceholderVisible));
        Raise(nameof(IsPrimaryPinned));
        RaiseRatingOthers();
        UpdateWorkLine();
        if (sameFile) {
            ScheduleCompanionUpdate();

            return;
        }

        SchedulePreviewUpdate();
        ScheduleSummaryUpdate();
        ScheduleCompanionUpdate();
    }

    /// <summary>
    /// Where a zoom with no mouse to aim it goes in (2026-10-08), in shares
    /// of the picture on show: the AF area in focus when that is asked for
    /// and the camera recorded one, else the thickest crisp edges; null when
    /// there is neither - the middle then.
    /// </summary>
    public async Task<(double X, double Y)?> ZoomSpotAsync(ZoomSpot choice) {
        if (choice == ZoomSpot.AfPoint && AfGeometry.FocusCentre(_imageMetadata?.AfPoints) is { } af) {
            return af;
        }
        if (_kind != PreviewKind.Image || ZoomSource is not BitmapSource full || _primary is not { } shown) {
            return null;
        }

        string path = shown.FullPath;
        var stamp = FileStamp.Of(shown.ModifiedUtc, shown.Size);
        bool noisy = _showRawDecode;
        try {
            return await Task.Run(() => {
                using var measure = PerfLog.Measure("bg.sharp-zone");

                return ReviewOverlay.SharpSpot(full, path, stamp, noisy);
            });
        } catch (Exception ex) {
            Log.Warn($"Preview: sharp zone failed - {ex.Message}");

            return null;
        }
    }

    /// <summary>
    /// The room the pane has for a picture, in device pixels - what a
    /// picture is decoded to. Grown past the picture on
    /// show, the picture is decoded again at the new size once the pane has
    /// settled.
    /// </summary>
    public void SetViewport(double width, double height) {
        double w = Math.Ceiling(Math.Max(0, width) / BoxStep) * BoxStep;
        double h = Math.Ceiling(Math.Max(0, height) / BoxStep) * BoxStep;
        if (w == _boxWidth && h == _boxHeight) {
            return;
        }

        _boxWidth = w;
        _boxHeight = h;
        if (w > 0 && h > 0) {
            _boxKnown?.TrySetResult();
            _boxKnown = null;
        }
        _boxCts?.Cancel();
        if (_kind != PreviewKind.Image || _image is not BitmapSource shown
            || !PictureFit.TooSmall(shown.PixelWidth, shown.PixelHeight, (int)_imageCapWidth, (int)_imageCapHeight, w, h)) {
            return;
        }

        _boxCts = new CancellationTokenSource();
        RefitWhenSettledAsync(_boxCts.Token).Forget(Log.Current, "RefitWhenSettled");

        async Task RefitWhenSettledAsync(CancellationToken ct) {
            try {
                await Task.Delay(BoxSettleMs, ct);
            } catch (OperationCanceledException) {
                // The pane is still moving.
                return;
            }

            // Asked again: meanwhile the bigger picture of a RAW may have
            // landed fitted to this box, and loading over it would put the
            // quick preview back up for a moment - a blink of softness.
            if (_kind == PreviewKind.Image && _image is BitmapSource now
                && PictureFit.TooSmall(now.PixelWidth, now.PixelHeight, (int)_imageCapWidth, (int)_imageCapHeight, _boxWidth, _boxHeight)) {
                SchedulePreviewUpdate();
            }
        }
    }

    /// <summary>The surround's colours changed - see <see cref="ContentPalette"/>.</summary>
    public void SetPalette(GalleryPalette palette) {
        ContentPalette = palette;
    }


    /// <summary>The pin key over the pane: the file on show goes to the host. False with nothing on show.</summary>
    public bool RequestPin() {
        if (PinRequested is not { } pin || _primary is null) {
            return false;
        }

        pin(this, _primary);

        return true;
    }


    /// <summary>
    /// Re-reads the sidecars of the current selection. Needed after a
    /// Ctrl+Z that put an old rating back: the file changed underneath a
    /// footer that is otherwise only refreshed by a new selection.
    /// </summary>
    public void ReloadCompanions() {
        ScheduleCompanionUpdate();
    }

    /// <summary>Says the footer again - after a debug switch changed how it is worded.</summary>
    public void RefreshSummary() {
        ScheduleSummaryUpdate();
    }

    /// <summary>
    /// Several sounds selected and nothing else: the pane stacks their
    /// shapes instead of one track's card (<see cref="SoundStack"/>); null
    /// otherwise.
    /// </summary>
    public IReadOnlyList<SoundRow>? Sounds { get; private set; }

    public bool HasSounds => Sounds is not null;

    /// <summary>
    /// The stack for <paramref name="sounds"/>: rows at once, full width;
    /// the lengths read from the files' headers on the pool, then the rows
    /// again with each shape's share of the width (<see cref="SoundStack.Shares"/>).
    /// The same files again - a selection event that changed nothing - keep
    /// what is shown.
    /// </summary>
    public void SetSounds(IReadOnlyList<FileSystemEntry>? sounds) {
        // A selected folder's own sounds are the pane's (StackInsideSounds):
        // the list's "no sounds selected" is not about them.
        if (sounds is null && _insideSounds) {
            return;
        }
        _insideSounds = false;
        if (sounds is null && Sounds is null) {
            return;
        }
        if (sounds is not null && Sounds is { } shown && shown.Count == sounds.Count
            && shown.Select(r => r.FullPath).SequenceEqual(sounds.Select(e => e.FullPath), StringComparer.OrdinalIgnoreCase)) {
            return;
        }

        _soundsCts?.Cancel();
        _soundsCts = null;
        ShowSounds(sounds?.Select((e, i) => new SoundRow(e.Name, e.FullPath, "", 1, i == 0)).ToList());
        if (sounds is null) {
            return;
        }

        var cts = new CancellationTokenSource();
        _soundsCts = cts;
        var paths = sounds.Select(e => e.FullPath).ToList();
        // The token checked per file: a stack walked away from stops reading its headers.
        _ = Task.Run(() => paths.Select(p => {
            cts.Token.ThrowIfCancellationRequested();

            return ReadLength(p);
        }).ToList(), cts.Token).ContinueWith(read => {
            if (cts.IsCancellationRequested || read.Status != TaskStatus.RanToCompletion) {
                return;
            }

            var lengths = read.Result;
            var shares = SoundStack.Shares(lengths);
            ShowSounds(sounds.Select((e, i) => new SoundRow(
                e.Name, e.FullPath, lengths[i] is { } l ? Timecode.Format(l, roundUp: true) : "", shares[i], i == 0)).ToList());
        }, CancellationToken.None, TaskContinuationOptions.None, TaskScheduler.FromCurrentSynchronizationContext());

        static TimeSpan? ReadLength(string path) {
            try {
                return AudioTags.Read(path)?.Duration;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return null;
            }
        }
    }

    private void ShowSounds(IReadOnlyList<SoundRow>? rows) {
        Sounds = rows;
        Raise(nameof(Sounds));
        Raise(nameof(HasSounds));
    }

    public void SetSelection(IReadOnlyList<FileSystemEntry> selection) {
        _selection = selection ?? Array.Empty<FileSystemEntry>();
        RaiseRatingOthers();
        ScheduleSummaryUpdate();
    }

    private void RaiseRatingOthers() {
        Raise(nameof(RatingOthersCount));
        Raise(nameof(HasRatingOthers));
        Raise(nameof(RatingOthers));
        Raise(nameof(RatingOthersHint));
    }

    public void SetCurrentFolder(string? path, string name) {
        if (_currentFolderPath == path && _currentFolderName == name) {
            return;
        }
        if (_currentFolderPath != path) {
            // The neighbours decoded ahead were this folder's.
            _pictures.Clear();
        }
        _currentFolderPath = path;
        _currentFolderName = name;
        ScheduleSummaryUpdate();
    }

    /// <summary>
    /// Lets go of the file on show when it is one of <paramref name="paths"/>
    /// or inside one - before a delete, a move or a rename takes them away.
    /// Nothing else makes the pane let go but a
    /// new selection, and a video playing or a PDF on screen holds its file
    /// for as long as it is shown. Playback stops without a word. UI thread,
    /// before the operation starts.
    /// </summary>
    public void Release(IReadOnlyList<string> paths) {
        if (_primary?.FullPath is not { } shown || !paths.Any(p => IsSameOrInside(shown, p))) {
            return;
        }

        _epoch.Leave();
        ClearPreviewContent();
        IsLoading = false;
        // A footer held for a picture whose load was just cancelled
        // (FooterWaitsForPicture) has nothing left to wait for.
        ScheduleSummaryUpdate();
        _releasedPath = shown;
        ContentReleased?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    /// The operation is over: what <see cref="Release"/> let go of is shown
    /// again when it is still there and still what the pane is on - the
    /// operation failed or left it alone. Anything else is the new
    /// selection's to show.
    /// </summary>
    public void Restore() {
        if (_releasedPath is not { } released) {
            return;
        }
        // Another operation still at work on it - a long move of the video
        // on show, while a rename that started earlier ends. Opened again
        // now, the move's last step fails "in use" and leaves a duplicate.
        // That operation's own end brings it back.
        if (_claims?.Covering(released).Any(c => c.Kind == ClaimKind.UserOperation) == true) {
            return;
        }

        _releasedPath = null;
        if (string.Equals(_primary?.FullPath, released, StringComparison.OrdinalIgnoreCase)
            && (File.Exists(released) || Directory.Exists(released))) {
            SchedulePreviewUpdate();
        }
    }

    /// <summary>
    /// The pane is gone for good - a window of its own closed: stops
    /// following the helpers, which outlive it and would keep it alive with
    /// every picture it decoded, and lets go of those.
    /// </summary>
    public void Detach() {
        if (_helpers is { } helpers) {
            helpers.PropertyChanged -= OnHelpersChanged;
        }
        SetVisible(false);
        _pictures.Clear();
    }

    /// <summary>
    /// How many times <paramref name="query"/> occurs past the part of the
    /// text on show (<see cref="TextGoesOn"/>) - counted off the UI thread,
    /// from the rest in memory or from the file read again; the matches on
    /// show are the pane's own. 0 when the whole text is on show or the file
    /// cannot be read any more.
    /// </summary>
    public Task<int> CountPastShownAsync(string query, CancellationToken ct) {
        string? path = _restPath;
        string? rest = _restText;
        long skip = _restSkip;
        if (query.Length == 0 || (path is null && rest is null)) {
            return Task.FromResult(0);
        }

        return Task.Run(() => {
            if (rest is not null) {
                return TextFind.Count(new StringReader(rest), query, 0, ct);
            }

            try {
                using var file = SharedRead.Open(path!, bufferSize: 64 * 1024);
                // More than the sample, so the guess is the one the shown
                // part was decoded with (EncodingProbe.Detect trims a
                // character cut by the sample's end only when it is cut).
                var head = new byte[Math.Min(file.Length, EncodingProbe.SampleSize * 2)];
                file.ReadExactly(head);
                file.Position = 0;
                using var reader = EncodingProbe.Reader(file, EncodingProbe.Detect(head));

                return TextFind.Count(reader, query, skip, ct);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return 0;
            }
        }, ct);
    }


    // --- Preview content pipeline --------------------------------------

    private void SchedulePreviewUpdate() {
        var load = _epoch.Begin();
        _releasedPath = null;
        UpdatePreviewAsync(load).Forget(Log.Current, "UpdatePreview");
    }

    /// <summary>
    /// The claims or the operations changed, on whatever thread: the line is
    /// worked out again on this one, once for a burst - the tracker alone
    /// reports ten times a second while a copy runs.
    /// </summary>
    private void ScheduleWorkLine() {
        if (Interlocked.Exchange(ref _workLinePending, 1) == 0) {
            _dispatcher.BeginInvoke(DispatcherPriority.Background, () => {
                Interlocked.Exchange(ref _workLinePending, 0);
                UpdateWorkLine();
            });
        }
    }

    private void UpdateWorkLine() {
        if (_claims is null || _primary?.FullPath is not { } path
            || _claims.Covering(path).FirstOrDefault(c => c.Kind == ClaimKind.UserOperation) is not { } claim) {
            WorkLine = "";

            return;
        }

        bool running = _tracker?.Snapshot().Any(op =>
            op.Verb == claim.Owner && op.CurrentPath is { } current && IsSameOrInside(path, current)) == true;
        WorkLine = string.Format(running ? Strings.PreviewWorkRunning : Strings.PreviewWorkQueued, Strings.Get(claim.Owner));
    }

    private static bool IsSameOrInside(string path, string root) {
        string trimmed = Path.TrimEndingDirectorySeparator(root);

        return string.Equals(path, trimmed, StringComparison.OrdinalIgnoreCase)
            || path.StartsWith(trimmed + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase);
    }

    private async Task UpdatePreviewAsync(CancellationToken ct) {
        // Picture to picture, the one on screen stays until the next is
        // decoded: blanking the pane for the tenth of a second between two
        // photographs is a flash on every arrow key. It goes when the load
        // ends on anything else (below). What the footer says about it
        // stays with it (FooterWaitsForPicture): a footer that loses its
        // EXIF lines for that tenth of a second and gets them back changes
        // height twice, and a portrait picture - fitted by height - was
        // seen to twitch with it (2026-09-21).
        bool pictureToPicture = _isVisible && _kind == PreviewKind.Image
            && _primary is { Kind: EntryKind.File } next
            && PreviewRouter.Route(next.FullPath) is PreviewRoute.Image;
        string? loadingFor = _primary?.FullPath;
        _showingResults = false;
        FolderEmptyText = Strings.PreviewFolderEmpty;
        ClearPreviewContent(keepImage: pictureToPicture);
        _pictureFactsStale = pictureToPicture;
        // Decided up front, not cleared with the content: from one SVG to the
        // next the switch stays put, and the footer does not change height
        // twice a file. A shortcut's target or an archive entry's copy is
        // asked again when it is loaded (LoadSvgAsync).
        IsSvg = _primary is { Kind: EntryKind.File } file && PreviewRouter.Route(file.FullPath) is PreviewRoute.Svg;
        IsTableText = _primary is { Kind: EntryKind.File } table && SheetReader.IsText(table.FullPath);
        IsSfz = _primary is { Kind: EntryKind.File } sfz && PreviewRouter.Route(sfz.FullPath) is PreviewRoute.Sfz;
        CanShowHex = _primary is { Kind: EntryKind.File } bytes && HexPolicy.Offers(PreviewRouter.Route(bytes.FullPath));
        if (_hexChoiceFor != loadingFor) {
            _hexChoice = null;
            _hexChoiceFor = null;
        }

        if (!_isVisible) {
            Kind = PreviewKind.None;
            IsLoading = false;
            return;
        }

        // Several fonts selected: the list, whatever the caret is on.
        if (_fontStack is { } stack) {
            ResetInside();
            IsLoading = false;
            await ShowFontsAsync(stack.Fonts, stack.Others, ct);

            return;
        }

        // A folder — or an empty selection with a folder open — gets the
        // census instead of "Select a file to preview". Recycled folders do
        // not: their backing path under $Recycle.Bin is not reliably
        // walkable, and the footer already says where they came from.
        // Inside an archive there is no filesystem to walk: a zip is counted
        // from its own directory, any other archive gets the shell's
        // listing of the folder - the same one an archive file gets when it
        // is selected from outside (LoadArchiveAsync).
        string? insideFile = null;
        if (_primary is null || _primary.Kind != EntryKind.File) {
            // Nothing selected among search results: what was found, not the
            // folder the search started in.
            if (_primary is null && ResultsRoot?.Invoke() is { } resultsRoot) {
                ResetInside();
                IsLoading = false;
                ShowResultsCensus(resultsRoot);

                return;
            }
            string? folder = _primary?.Kind == EntryKind.Directory && _primary.OriginalLocation is null
                ? _primary.FullPath
                : _primary is null ? _currentFolderPath : null;
            if (folder is not null && Archives.Contains(folder)) {
                ResetInside();
                IsLoading = true;
                try {
                    await LoadArchiveAsync(folder, ct);
                } catch (OperationCanceledException) {
                    // A newer selection took over; it will draw its own.
                } finally {
                    // Not when overtaken: the veil is the newer load's by
                    // then, and it lowers it itself.
                    if (!ct.IsCancellationRequested) {
                        IsLoading = false;
                    }
                }

                return;
            }
            // The bin and the computer are no folder to count: nothing selected there shows nothing.
            if (folder is not null && ServiceLocator.TryGet<IShellNamespace>() is { } shell && shell.IsShellPath(folder)) {
                folder = null;
            }
            if (folder is null) {
                ResetInside();
                Kind = PreviewKind.None;
                IsLoading = false;
                return;
            }

            // A folder shown by what it holds (FolderInside): its tiles
            // here; its one file or its sounds through the file's way
            // below, under the folder's head.
            if (FolderInside.Applies(_primary is { Kind: EntryKind.Directory }, _primary is null, _listIsGallery)
                && await ReadInsideAsync(folder, ct) is { } inside) {
                if (ct.IsCancellationRequested) {
                    return;
                }
                if (inside.Kind == FolderInsideKind.Tiles) {
                    IsLoading = false;
                    await ShowInsideTilesAsync(folder, inside, ct);
                    return;
                }
                if (inside.Kind == FolderInsideKind.Fonts) {
                    IsLoading = false;
                    StackInsideSounds(null);
                    ShowInsideHead(folder, inside);
                    await ShowFontsAsync(inside.Files, 0, ct);
                    return;
                }
                ShowInsideHead(folder, inside);
                StackInsideSounds(inside.Kind == FolderInsideKind.Sounds ? inside.Files : null);
                insideFile = inside.Files[0].FullPath;
            } else {
                if (ct.IsCancellationRequested) {
                    return;
                }
                ResetInside();
                // A slow load this selection overtook never lowers its
                // veil (it was cancelled), and the census has a spinner of
                // its own.
                IsLoading = false;
                await ShowFolderCensusAsync(folder, ct);
                return;
            }
        } else {
            ResetInside();
        }

        bool finished = false;
        RaiseVeilWhenSlowAsync().Forget(Log.Current, "RaiseVeilWhenSlow");
        // No inside file: a file is selected (the branch above).
        string path = insideFile ?? _primary!.FullPath;
        try {

            // A file inside an archive has no bytes anyone but the shell
            // can read, so a copy is unpacked into scratch space and the
            // copy goes through the ordinary pipeline. Past the ceiling
            // there is no copy: unpacking half a gigabyte because a row was
            // clicked is not a preview, and "Open" is the way to it.
            // A folder's inside is never read in an archive: the row is the file.
            if (Containers.Inside(path) && _primary is { } item) {
                // A RAW on a phone or a camera: the head of it, with its
                // pictures in it, rather than the whole - 6 MB of a 30 MB
                // CR3 (2026-10-19), and no ceiling while the pictures are
                // within it.
                if (DevicePath.IsInside(path) && ImageFormats.IsRaw(path) && await DeviceHeadAsync(item, ct) is { } head) {
                    await LoadFileAsync(head, ct);

                    return;
                }

                // No head, and the wait for it may have been overtaken.
                _epoch.Enter(ct);
                if (item.Size > MaxArchivePreviewBytes) {
                    _archiveEntryTooBig = true;
                    Kind = PreviewKind.Unsupported;
                    Raise(nameof(PlaceholderText));

                    return;
                }

                if (await ArchiveEntryCopyAsync(item, ct) is not { } copy) {
                    _epoch.Enter(ct);
                    Kind = PreviewKind.Unsupported;

                    return;
                }

                await LoadFileAsync(copy, ct);

                return;
            }

            // A shortcut is a file about another file. Nobody opens the
            // preview pane to look at a .lnk, so it stands aside and the
            // target is previewed in its place — with the footer saying
            // whose content is on screen and offering the way over.
            if (PreviewRouter.Route(path) is PreviewRoute.Shortcut) {
                // Asked on the pool, the shortcut read and its target looked
                // for: a target on a share that is not there - or the
                // shortcut itself on one that dropped - held the window for
                // seconds on an arrow key (audit 2026-11-18, P5).
                var (resolved, foreign, isFolder, isFile) = await Task.Run(() => {
                    string? target = ResolveShortcut(path);
                    if (target is null) {
                        return ((string?)null, false, false, false);
                    }
                    // A target on another host is not looked at - not even
                    // whether it is there: the look alone is an SMB call
                    // that hands the host who is looking (audit 2026-11-18,
                    // V3). Going there is the user's: Enter, "Go to original".
                    if (NetworkPath.IsForeign(target, path, VolumeKindOf)) {
                        return (target, true, false, false);
                    }

                    return Directory.Exists(target) ? (target, false, true, false) : (target, false, false, File.Exists(target));
                }, ct);
                ct.ThrowIfCancellationRequested();
                if (resolved is null) {
                    Kind = PreviewKind.Unsupported;
                    return;
                }

                LinkTarget = resolved;
                if (foreign) {
                    _linkOnNetwork = true;
                    Kind = PreviewKind.Unsupported;
                    Raise(nameof(PlaceholderText));
                    return;
                }
                if (isFolder) {
                    await ShowFolderCensusAsync(resolved, ct);
                    return;
                }
                if (!isFile) {
                    // A shortcut whose target has been moved or deleted.
                    // Worth saying in those words: "no preview for this
                    // file" would blame the wrong file.
                    _linkBroken = true;
                    Kind = PreviewKind.Unsupported;
                    Raise(nameof(PlaceholderText));
                    return;
                }

                path = resolved;
            }

            await LoadFileAsync(path, ct);
            // Nothing shown: a picture may need an extension Windows does
            // not have, anything may be a file another program holds shut.
            if (_kind == PreviewKind.Unsupported && !await ExplainMissingCodecAsync(path, ct)) {
                await ExplainUnreadableAsync(path, ct);
            }
        } catch (OperationCanceledException) {
            // newer selection won — ignore
        } catch (Exception ex) {
            // A loader that let its parser's exception through: started as
            // _ = UpdatePreviewAsync(...), it would die unseen and leave the
            // pane blank. Said in the log, and the pane says "no preview".
            Log.Error($"Preview failed: {path}", ex);
            if (!ct.IsCancellationRequested) {
                Kind = PreviewKind.Unsupported;
                try {
                    await ExplainUnreadableAsync(path, ct);
                } catch (OperationCanceledException) {
                    // newer selection won
                } catch (Exception explainFailed) {
                    // "No preview" is on screen already; only the reason is missing.
                    Log.Warn($"Preview: why {path} is unreadable not found - {explainFailed.Message}");
                }
            }
        } finally {
            finished = true;
            if (!ct.IsCancellationRequested) {
                IsLoading = false;
                if (_kind != PreviewKind.Image) {
                    // The picture kept across the load, which turned out
                    // not to be one.
                    _zoomImage = null;
                    Image = null;
                    ImageCapWidth = double.PositiveInfinity;
                    ImageCapHeight = double.PositiveInfinity;
                }
                if (_pictureFactsStale) {
                    // Nor did the load get as far as reading the new
                    // file's EXIF over the kept one's.
                    _pictureFactsStale = false;
                    ImageMetadata = null;
                    IsRawImage = false;
                }
                // An SVG that is shown neither way - too big an entry, a file
                // that would not read - has no switch to offer.
                if (_kind is not (PreviewKind.Web or PreviewKind.Code)) {
                    IsSvg = false;
                }
                if (_kind is not (PreviewKind.Web or PreviewKind.Text)) {
                    IsTableText = false;
                }
                if (_kind is not (PreviewKind.Instrument or PreviewKind.Text)) {
                    IsSfz = false;
                }
                CanShowHex = _hexOffered;
                Raise(nameof(ShowHex));
                _pictureOf = _kind == PreviewKind.Image ? loadingFor : null;
                _settledFor = loadingFor;
                Raise(nameof(PictureName));
                ScheduleSummaryUpdate();  // metadata might have arrived
                // Raised every time, the same text too: it is about this file.
                FindRequest = _kind is PreviewKind.Text or PreviewKind.Code or PreviewKind.Document
                    && _primary is { } shown ? FindTextFor?.Invoke(shown) : null;
                Raise(nameof(FindRequest));
            }
        }

        // The veil only for a load worth announcing - see VeilDelayMs. The
        // picture kept on screen (above) is what the wait is spent looking at.
        async Task RaiseVeilWhenSlowAsync() {
            await Task.Delay(VeilDelayMs, ct);
            if (!finished && !ct.IsCancellationRequested) {
                IsLoading = true;
            }
        }
    }

    /// <summary>
    /// A file no loader could show may simply be one another program holds
    /// shut - then the pane says who, instead of "no preview for this
    /// file", which blames the file. Asked only after a load came back
    /// empty: the check opens the file, and the answer names processes.
    /// </summary>
    private async Task ExplainUnreadableAsync(string path, CancellationToken ct) {
        string? holders = await Task.Run(() => {
            if (!IsHeldShut(path)) {
                return null;
            }

            var lockers = ServiceLocator.TryGet<IFileLockInspector>()?.WhoIsLocking(path);

            return lockers is null ? "" : FileLockInfo.Describe(lockers);
        }, ct);
        if (ct.IsCancellationRequested || holders is null) {
            return;
        }

        _lockedBy = holders;
        Raise(nameof(PlaceholderText));
    }

    /// <summary>
    /// A file that did not open: whether Windows lacks an extension from
    /// the Microsoft Store it is read with (<see cref="StoreCodecs"/>) -
    /// then the pane says which and offers its page. False for a format
    /// Windows reads itself, and when every extension is there: the file
    /// itself is at fault.
    /// </summary>
    private async Task<bool> ExplainMissingCodecAsync(string path, CancellationToken ct) {
        var needed = StoreCodecs.ForFile(path);
        if (needed.Count == 0 || ServiceLocator.TryGet<ICodecProbe>() is not { } probe) {
            return false;
        }

        var missing = await Task.Run(() => StoreCodecs.FirstMissing(needed, probe), ct);
        if (ct.IsCancellationRequested || missing == MissingCodec.None) {
            return false;
        }

        _missingCodec = missing;
        _missingFor = Path.GetExtension(path).TrimStart('.').ToUpperInvariant();
        Raise(nameof(PlaceholderText));
        Raise(nameof(HasStoreHint));
        OpenStoreCommand.RaiseCanExecuteChanged();
        Log.Info($"Preview: a {_missingFor} file cannot be read - Windows lacks the {missing} extension from the Microsoft Store");

        return true;
    }

    /// <summary>The extension's name as the Store shows it, for the placeholder's words.</summary>
    private static string StoreName(MissingCodec codec) {
        return codec switch {
            MissingCodec.Heif => Strings.PreviewStoreHeif,
            MissingCodec.Av1 => Strings.PreviewStoreAv1,
            MissingCodec.JpegXl => Strings.PreviewStoreJpegXl,
            MissingCodec.Webp => Strings.PreviewStoreWebp,
            MissingCodec.Raw => Strings.PreviewStoreRaw,
            MissingCodec.Vp9 => Strings.PreviewStoreVp9,
            MissingCodec.Mpeg2 => Strings.PreviewStoreMpeg2,
            MissingCodec.WebMedia => Strings.PreviewStoreWebMedia,
            _ => "",
        };
    }

    /// <summary>The Store's page of the missing extension, in the Store itself.</summary>
    private void OpenStore() {
        // Product ids from apps.microsoft.com (2026-10-13); all free but
        // HEVC Video Extensions - its free "from Device Manufacturer" twin is
        // not listed by the Store's search, and comes with the machines it
        // is meant for.
        string? product = _missingCodec switch {
            MissingCodec.Heif => "9PMMSR1CGPWG",
            MissingCodec.Hevc => "9NMZLZ57R3T7",
            MissingCodec.Av1 => "9MVZQVXJBQ9V",
            MissingCodec.JpegXl => "9MZPRTH5C0TB",
            MissingCodec.Webp => "9PG2DK419DRG",
            MissingCodec.Raw => "9NCTDW2W1BH8",
            MissingCodec.Vp9 => "9N4D0MSMP0PT",
            MissingCodec.Mpeg2 => "9N95Q1ZZPMH4",
            MissingCodec.WebMedia => "9N5TDP8VCMHS",
            _ => null,
        };
        if (product is null) {
            return;
        }

        try {
            ServiceLocator.Get<IShellLauncher>().Open("ms-windows-store://pdp/?ProductId=" + product);
        } catch (Exception ex) {
            Log.Warn($"Preview: the Microsoft Store did not open - {ex.Message}");
        }
    }

    /// <summary>The file exists and cannot even be opened for reading: somebody holds it without sharing.</summary>
    private static bool IsHeldShut(string path) {
        try {
            using var probe = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);

            return false;
        } catch (IOException ex) {
            return FileInUse.Is(ex);
        } catch (UnauthorizedAccessException) {
            return false;
        }
    }

    /// <summary>
    /// Picks a renderer for one file. Split out of the update pass because
    /// it is also where a shortcut's target lands — the dispatch has to be
    /// the same whether the user selected the file or something pointing
    /// at it.
    /// </summary>
    private async Task LoadFileAsync(string path, CancellationToken ct) {
        // A load overtaken while it waited - for a device's head, an
        // archive entry's copy, here for the shell and the first bytes -
        // goes no further (PreviewEpoch): what it wrote put a file already
        // left on show, playing and held.
        _epoch.Enter(ct);
        string ext = Path.GetExtension(path);

        // Whether a file opens as a folder is the shell's answer and costs
        // a call into it, so the cheap half - is this an archive extension
        // on this machine at all - is asked first and settles it for every
        // ordinary file without leaving this thread.
        bool isArchive = Archives.Of(path) is { IsRoot: true }
            && await Task.Run(() => CanNavigate(path), ct);
        _epoch.Enter(ct);
        var route = PreviewRouter.Route(path, isArchive);

        // An extension the pane does not know, or none on a file that may
        // not be text: the first bytes say what it is (ContentSniffer).
        if (route == PreviewRoute.Unsupported || (route == PreviewRoute.Text && ext.Length == 0)) {
            string? real = await SniffAsync(path, ct);
            if (real is not null && await LoadByContentAsync(path, real, ct)) {
                return;
            }
            // Named by nothing: text is shown as text, whatever the file is called.
            if (route == PreviewRoute.Unsupported && real is null && await Task.Run(() => LooksLikeTextAsync(path, ct), ct)) {
                route = PreviewRoute.Text;
            }
            _epoch.Enter(ct);
        }

        // Bytes (HexPolicy): nothing else shows the file, its text is not
        // text, or the 0x switch asks for them. Text and code are asked by
        // their first bytes before they are read; a file that will not open
        // goes on to the loaders, which say why.
        if (HexPolicy.Offers(route)) {
            _hexOffered = true;
            bool? choice = _hexChoiceFor == _primary?.FullPath ? _hexChoice : null;
            bool looksLikeText = route != PreviewRoute.Unsupported
                && (choice is not null || await Task.Run(() => LooksLikeTextAsync(path, ct), ct));
            if (HexPolicy.Shows(route, looksLikeText, choice) && await LoadHexAsync(path, ct)) {
                return;
            }
        }

        await LoadRoutedAsync(path, route, ext, ct);

        // The extension promised a format the file is not - a PDF saved as
        // .png, a video renamed .dat: asked again by its bytes.
        if (_kind == PreviewKind.Unsupported && _epoch.IsCurrent(ct)
            && route is not (PreviewRoute.Unsupported or PreviewRoute.Archive or PreviewRoute.Shortcut)
            && await SniffAsync(path, ct) is { } actual && PreviewRouter.ForExtension(actual) != route) {
            await LoadByContentAsync(path, actual, ct);
        }
    }

    /// <summary>
    /// A file loaded as what its bytes say (<paramref name="extension"/>)
    /// rather than its name. Sound and video go to the players as they are
    /// - the system's reads by content; everything else is loaded from a
    /// scratch copy named with the right extension, up to
    /// <see cref="MaxContentCopyBytes"/>, so every loader keyed by the
    /// extension takes it as its own. False when no route takes it.
    /// </summary>
    private async Task<bool> LoadByContentAsync(string path, string extension, CancellationToken ct) {
        _epoch.Enter(ct);
        var route = PreviewRouter.ForExtension(extension);
        if (route is PreviewRoute.Unsupported) {
            return false;
        }

        Log.Info($"Preview: read by its content as {extension}");
        if (route is PreviewRoute.Video or PreviewRoute.Audio) {
            await LoadRoutedAsync(path, route, extension, ct);

            return true;
        }

        string? copy = await Task.Run(() => {
            try {
                var info = new FileInfo(path);
                if (info.Length > MaxContentCopyBytes) {
                    return null;
                }

                string folder = TempFiles.FolderFor($"{path}|content|{info.LastWriteTimeUtc.Ticks}|{info.Length}");
                string target = Path.Combine(folder, info.Name + extension);
                if (!File.Exists(target)) {
                    Directory.CreateDirectory(folder);
                    File.Copy(path, target);
                }

                return target;
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return null;
            }
        }, ct);
        _epoch.Enter(ct);
        if (copy is null) {
            return false;
        }

        await LoadRoutedAsync(copy, route, extension, ct);

        return true;
    }

    /// <summary>The extension the file's first bytes name (<see cref="ContentSniffer"/>), or null.</summary>
    private static async Task<string?> SniffAsync(string path, CancellationToken ct) {
        return await Task.Run(() => {
            try {
                using var file = SharedRead.Open(path);
                var head = new byte[(int)Math.Min(file.Length, ContentSniffer.HeadBytes)];
                file.ReadExactly(head);

                return ContentSniffer.Extension(head);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return null;
            }
        }, ct);
    }

    /// <summary>Whether a WebP is animated, by its header (<see cref="ContentSniffer.IsAnimatedWebp"/>); unreadable - a still.</summary>
    private static async Task<bool> IsAnimatedWebpAsync(string path, CancellationToken ct) {
        return await Task.Run(() => {
            try {
                using var file = SharedRead.Open(path);
                var head = new byte[(int)Math.Min(file.Length, 32)];
                file.ReadExactly(head);

                return ContentSniffer.IsAnimatedWebp(head);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return false;
            }
        }, ct);
    }

    /// <summary>Whether a GIF has a second frame (<see cref="ContentSniffer.IsAnimatedGif"/>); unreadable - the player, as before.</summary>
    private static async Task<bool> IsAnimatedGifAsync(string path, CancellationToken ct) {
        return await Task.Run(() => {
            try {
                using var file = SharedRead.Open(path);

                return ContentSniffer.IsAnimatedGif(file);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return true;
            }
        }, ct);
    }

    /// <summary>The loader for <paramref name="route"/>; <paramref name="ext"/> picks the highlighting of code (and tells a WebP).</summary>
    private async Task LoadRoutedAsync(string path, PreviewRoute route, string ext, CancellationToken ct) {
        _epoch.Enter(ct);
        switch (route) {
            case PreviewRoute.Archive:
                await LoadArchiveAsync(path, ct);
                break;

            // A GIF of one frame is a picture - the loupe, the zoom, the
            // compare; one that moves goes to the player.
            case PreviewRoute.Animation:
                if (await IsAnimatedGifAsync(path, ct)) {
                    _epoch.Enter(ct);
                    LoadGif(path);
                } else {
                    await LoadImageAsync(path, ct);
                }
                break;

            case PreviewRoute.Video:
                await LoadVideoAsync(path, ct);
                break;

            case PreviewRoute.Audio:
                await LoadAudioAsync(path, ct);
                break;

            case PreviewRoute.Model:
                await LoadModelAsync(path, ct);
                break;

            // A WebP is a picture - the loupe, the neighbours, the compare -
            // unless its header says it moves: then the compositor plays it.
            case PreviewRoute.Image:
                if (ext.Equals(".webp", StringComparison.OrdinalIgnoreCase) && await IsAnimatedWebpAsync(path, ct)) {
                    _epoch.Enter(ct);
                    LoadGif(path);
                } else {
                    await LoadImageAsync(path, ct);
                }
                break;

            case PreviewRoute.Web:
                WebUri = new Uri(path);
                Kind = PreviewKind.Web;
                break;

            case PreviewRoute.Book:
                await LoadBookAsync(path, ct);
                break;

            case PreviewRoute.Document:
                DocumentPath = path;
                Kind = PreviewKind.Document;
                break;

            case PreviewRoute.Markdown:
                await LoadMarkdownAsync(path, ct);
                break;

            case PreviewRoute.Code:
                await LoadCodeAsync(path, ext, ct);
                break;

            // Unity's serialised assets: text only when the project says
            // so, so the bytes are asked before the pane commits to
            // showing them.
            case PreviewRoute.MaybeText:
                if (await Task.Run(() => LooksLikeTextAsync(path, ct), ct)) {
                    await LoadCodeAsync(path, ext, ct);
                } else {
                    _epoch.Enter(ct);
                    Kind = PreviewKind.Unsupported;
                }
                break;

            case PreviewRoute.Text:
                await LoadTextAsync(path, ct);
                break;

            case PreviewRoute.Executable:
                await LoadExecutableAsync(path, ct);
                break;

            case PreviewRoute.DocumentText:
                await LoadDocumentTextAsync(path, ct);
                break;

            case PreviewRoute.Svg:
                await LoadSvgAsync(path, ext, ct);
                break;

            case PreviewRoute.Table:
                await LoadTableAsync(path, ct);
                break;

            case PreviewRoute.Font:
                await LoadFontAsync(path, ct);
                break;

            case PreviewRoute.Sfz:
                await LoadSfzAsync(path, ct);
                break;

            // A shortcut is resolved before we get here; one pointing at
            // another shortcut is where this lands, and there is nothing
            // to show for it.
            default:
                Kind = PreviewKind.Unsupported;
                break;
        }
    }


    /// <summary>
    /// The scratch copy of one archive entry, unpacked on demand, or null
    /// when the shell would not give it up (a password, a broken archive).
    ///
    /// <para>
    /// A copy already on disk with the entry's size is that entry: the
    /// scratch folder is keyed by the path, and walking a list back and
    /// forth with the arrow keys must not unpack the same file every time
    /// it comes round. Size, because an archive rebuilt under the same name
    /// is a different file - the copy is then made again.
    /// </para>
    ///
    /// <para>
    /// One extraction at a time. The engine cannot be stopped inside an
    /// entry, so a cancelled request keeps its pool thread until the entry
    /// is out; arrow keys over a RAR of scanned pages queued dozens of
    /// those, the pool ran out of threads, and everything else that needed
    /// one - the shell asked whether a file opens as a folder, the listing
    /// of the next archive - waited behind them (session of 2026-09-04,
    /// 85 threads). Waiting at the gate costs nothing: a request cancelled
    /// while it waits leaves before it starts.
    /// </para>
    /// </summary>
    private async Task<string?> ArchiveEntryCopyAsync(FileSystemEntry entry, CancellationToken ct) {
        // A copy is reused when it is still the one this session made - its
        // size and time as recorded, not edited in whatever "Open" handed it
        // to (audit 2026-11-18, F4) - and its size matches the entry, or the
        // listing gave no size to match against: RAR entries through the
        // shell come without one, and unpacking them again on every pass is
        // what starved the pool.
        string expected = TempExtraction.CopyPathFor(entry.FullPath);
        long onDisk = SizeOnDisk(expected);
        if (onDisk >= 0 && (entry.Size is null || entry.Size == onDisk)
            && TempExtraction.StateOf(ServiceLocator.Get<IFileSystem>(), expected) == TempCopyState.Fresh) {
            return expected;
        }

        if (ServiceLocator.TryGet<IShellNamespace>() is not { } ns) {
            return null;
        }

        var log = Log.Current;
        try {
            // The queue and the unpacking watched as one wait: what the
            // person sees is a spinner, and which half of it is slow is
            // the second question.
            return await LongWait.WatchAsync(
                UnpackThroughGateAsync(ns, log, entry.FullPath, ct), log, $"preview: unpacking {entry.FullPath}");
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            log.Info($"Preview: cannot unpack {entry.FullPath} - {ex.Message}");

            return null;
        }
    }

    /// <summary>
    /// What the pane shows of a RAW on a device: the whole copy when "Open"
    /// made one already, else its head (<see cref="TempExtraction.CopyHead"/>)
    /// - through the same gate as an archive entry's copy. Null when the
    /// pictures are not within <see cref="MaxArchivePreviewBytes"/> or the
    /// device would not give them: the caller then goes the way of any
    /// file on a device.
    /// </summary>
    private async Task<string?> DeviceHeadAsync(FileSystemEntry entry, CancellationToken ct) {
        string whole = TempExtraction.CopyPathFor(entry.FullPath);
        if (entry.Size is { } size && SizeOnDisk(whole) == size) {
            return whole;
        }
        if (ServiceLocator.TryGet<IDeviceContent>() is not { } devices) {
            return null;
        }

        var log = Log.Current;
        try {
            return await LongWait.WatchAsync(
                HeadThroughGateAsync(devices, log, entry, ct), log, $"preview: reading the head of {entry.FullPath}");
        } catch (OperationCanceledException) {
            throw;
        } catch (Exception ex) {
            log.Info($"Preview: cannot read the head of {entry.FullPath} - {ex.Message}");

            return null;
        }
    }

    private async Task<string?> HeadThroughGateAsync(IDeviceContent devices, ILogger log, FileSystemEntry entry, CancellationToken ct) {
        await _archiveCopyGate.WaitAsync(ct);
        try {
            bool had = entry.Size is { } size && File.Exists(TempExtraction.HeadPathFor(entry.FullPath, size));
            string? head = await Task.Run(
                () => TempExtraction.CopyHead(devices, ServiceLocator.Get<IFileSystem>(), log, entry, MaxArchivePreviewBytes, ct), ct);
            // A head read just now: the tile is drawn again from it, turned
            // the way the picture was shot (DeviceThumbnail).
            if (!had && head is not null) {
                AsyncIcon.Invalidate(entry.FullPath);
            }

            return head;
        } finally {
            _archiveCopyGate.Release();
        }
    }

    private async Task<string> UnpackThroughGateAsync(IShellNamespace ns, ILogger log, string source, CancellationToken ct) {
        await _archiveCopyGate.WaitAsync(ct);
        try {
            var copy = await TempExtraction.CopyOutAsync(
                ns, ServiceLocator.Get<IFileSystem>(), ServiceLocator.Get<IRecycleBin>(), log, source, ct);

            return copy.Path;
        } finally {
            _archiveCopyGate.Release();
        }
    }

    /// <summary>The file's length, or -1 when there is no file there.</summary>
    private static long SizeOnDisk(string path) {
        try {
            var info = new FileInfo(path);

            return info.Exists ? info.Length : -1;
        } catch {
            return -1;
        }
    }


    /// <summary>
    /// The first level of an archive: what is in it, without opening it as
    /// a folder. Names and sizes only - no thumbnails and no walk into the
    /// subfolders, both of which mean unpacking, and the pane is for
    /// looking rather than for work.
    /// </summary>
    private async Task LoadArchiveAsync(string path, CancellationToken ct) {
        if (Archives.Of(path) is { } archive && await ShowZipCensusAsync(archive, ct)) {
            return;
        }

        FolderTitle = Path.GetFileName(path);
        ArchiveHeadline = "";
        ArchiveMore = "";
        ArchiveEntries.Clear();
        Kind = PreviewKind.Archive;

        var listing = await LongWait.WatchAsync(
            Task.Run(() => ReadArchive(path, ct), ct), Log.Current, $"preview: listing {path}");
        if (ct.IsCancellationRequested) {
            return;
        }

        if (listing is null) {
            ArchiveHeadline = Strings.PreviewArchiveBroken;

            return;
        }

        foreach (var row in listing.Rows) {
            ArchiveEntries.Add(row);
        }
        ArchiveMore = listing.Hidden > 0
            ? string.Format(Strings.PreviewArchiveMore, listing.Hidden)
            : "";
        // The archive itself, or a folder inside it: only the first has a
        // size of its own to report, and only the first can be "empty or
        // encrypted" - an archive whose entries are encrypted lists as
        // nothing at all, and is not told apart from a genuinely empty one
        // from here.
        bool isRoot = Archives.Of(path) is { IsRoot: true };
        ArchiveHeadline = listing.Files == 0 && listing.Folders == 0
            ? (isRoot ? Strings.PreviewArchiveEmpty : Strings.PreviewFolderEmpty)
            : isRoot
                ? string.Format(
                    Strings.PreviewArchiveHeadline,
                    listing.Files, listing.Folders, SizeFormatter.Format(SizeOf(path)))
                : string.Format(Strings.PreviewArchiveFolderHeadline, listing.Files, listing.Folders);
    }

    /// <summary>
    /// A zip, or a folder in one, counted the way a folder on disk is -
    /// files, folders, unpacked size, types - from the zip's directory
    /// (<see cref="ZipCatalog"/>), read once per archive. False when that is
    /// not to be had - not a zip, a broken one, a folder the directory does
    /// not name (a name in another code page): the shell's listing then.
    /// </summary>
    private async Task<bool> ShowZipCensusAsync(ArchivePath archive, CancellationToken ct) {
        string ext = Path.GetExtension(archive.Archive);
        if (!ext.Equals(".zip", StringComparison.OrdinalIgnoreCase) && !ext.Equals(".nupkg", StringComparison.OrdinalIgnoreCase)) {
            return false;
        }

        FolderTitle = archive.IsRoot ? archive.ArchiveName : Path.GetFileName(archive.Inner);
        FolderHeadline = "";
        FolderNote = "";
        ClearCensusRows();
        SetVolume(null);
        Kind = PreviewKind.Folder;
        Raise(nameof(ShowsHelperSwitches));
        IsCensusLoading = true;

        var cached = _zip;
        ZipSnapshot zip;
        FolderStats? stats;
        try {
            (zip, stats) = await LongWait.WatchAsync(
                Task.Run(() => {
                    var read = ReadZip(archive.Archive, cached, ct);

                    return (read, read.Catalog.Census(archive.Inner));
                }, ct),
                Log.Current, $"preview: zip directory {archive.Archive}");
        } catch (OperationCanceledException) {
            // A newer selection took over; it draws its own.
            return true;
        } catch (Exception ex) when (ex is IOException or InvalidDataException or UnauthorizedAccessException) {
            // Failed after a newer selection took over: as the cancel above.
            if (!_epoch.IsCurrent(ct)) {
                return true;
            }
            Log.Info($"Zip directory not read: {archive.Archive} ({ex.Message}) - the shell lists it");
            IsCensusLoading = false;

            return false;
        }

        if (ct.IsCancellationRequested) {
            return true;
        }

        _zip = zip;
        if (stats is null) {
            IsCensusLoading = false;

            return false;
        }

        // Its folders open like any others; its types do not filter: a filter
        // does not walk into the folders of an archive, and would show a
        // fraction of the number it was clicked for.
        ShowCensus(
            stats,
            archive.IsRoot
                ? string.Format(Strings.PreviewZipHeadline, stats.Files, stats.Folders, SizeFormatter.Format(stats.TotalSize), SizeFormatter.Format(zip.Length))
                : FormatHeadline(stats.Files, stats.Folders, stats.TotalSize),
            archive.IsRoot ? archive.Archive : Path.Combine(archive.Archive, archive.Inner),
            typesFilter: false);

        return true;
    }

    /// <summary>The zip's directory: the one already read if the file is the same, by length and time.</summary>
    private static ZipSnapshot ReadZip(string file, ZipSnapshot? cached, CancellationToken ct) {
        var info = new FileInfo(file);
        if (cached is not null && string.Equals(cached.Path, file, StringComparison.OrdinalIgnoreCase)
            && cached.Length == info.Length && cached.Modified == info.LastWriteTimeUtc) {
            return cached;
        }

        using var stream = new FileStream(file, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete);
        var catalog = ZipCatalog.Read(stream, CultureInfo.CurrentCulture.TextInfo.OEMCodePage, ct);

        return new ZipSnapshot(file, info.Length, info.LastWriteTimeUtc, catalog);
    }

    /// <summary>
    /// Off the UI thread: the listing, its counts, and an icon per row.
    /// Null when the archive could not be opened at all - a broken file, a
    /// disk that went away.
    /// </summary>
    private static ArchiveListing? ReadArchive(string path, CancellationToken ct) {
        if (ServiceLocator.TryGet<IShellNamespace>() is not { } ns) {
            return null;
        }

        IReadOnlyList<FileSystemEntry> entries;
        try {
            entries = ns.Enumerate(path);
        } catch (Exception) {
            return null;
        }

        int files = entries.Count(e => e.Kind == EntryKind.File);
        var ordered = entries
            .OrderBy(e => e.Kind == EntryKind.Directory ? 0 : 1)
            .ThenBy(e => e.Name, StringComparer.CurrentCultureIgnoreCase)
            .ToList();

        var rows = new List<ArchiveEntryRow>(Math.Min(ordered.Count, ArchiveRowLimit));
        foreach (var entry in ordered.Take(ArchiveRowLimit)) {
            ct.ThrowIfCancellationRequested();
            rows.Add(new ArchiveEntryRow(
                LoadIcon(entry.FullPath),
                entry.ShownName,
                entry.Size is { } size ? SizeFormatter.Format(size) : ""));
        }

        return new ArchiveListing(rows, files, entries.Count - files, ordered.Count - rows.Count);
    }

    /// <summary>
    /// The icon for one row, built frozen so it can be made here rather
    /// than back on the UI thread. A failure is an icon that stays blank -
    /// the name is what the row is for.
    /// </summary>
    private static ImageSource? LoadIcon(string path, IconSize size = IconSize.Small) {
        try {
            byte[]? bytes = ServiceLocator.Get<IIconProvider>().GetIcon(path, size);

            return bytes is null ? null : IconConverter.ToImage(bytes);
        } catch {
            return null;
        }
    }

    private static bool CanNavigate(string path) {
        try {
            return ServiceLocator.TryGet<IShellNamespace>()?.CanNavigate(path) == true;
        } catch {
            return false;
        }
    }

    private static long SizeOf(string path) {
        try {
            return new FileInfo(path).Length;
        } catch {
            return 0;
        }
    }


    /// <summary>
    /// Where a <c>.lnk</c> points, or null when there is no shortcut
    /// service registered or the file cannot be resolved.
    /// </summary>
    /// <summary>The kind of a drive's volume - <c>GetDriveType</c>, which does not go out to the network.</summary>
    private static VolumeKind VolumeKindOf(string root) => ServiceLocator.Get<IVolumeInfoProvider>().KindOf(root);

    private static string? ResolveShortcut(string path) {
        try {
            string? target = ServiceLocator.Get<IShortcutService>().Resolve(path);

            return string.IsNullOrEmpty(target) ? null : target;
        } catch {
            // A .lnk to a shell namespace ("This PC"), or a malformed one.
            return null;
        }
    }


    /// <summary>
    /// The file as bytes: its length and first page read on the pool, so
    /// the view has its first rows when it shows (pillar 4). False when the
    /// file would not open - the loaders after it say why.
    /// </summary>
    private async Task<bool> LoadHexAsync(string path, CancellationToken ct) {
        var file = await Task.Run(() => {
            try {
                using var stream = SharedRead.Open(path);
                long length = stream.Length;
                var head = new byte[(int)Math.Min(length, HexWindow.PageSize)];
                stream.ReadExactly(head);

                return new HexFile(path, length, head);
            } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                return null;
            }
        }, ct);
        ct.ThrowIfCancellationRequested();
        if (file is null) {
            return false;
        }

        HexFile = file;
        Kind = PreviewKind.Hex;

        return true;
    }

    private static async Task<bool> LooksLikeTextAsync(string path, CancellationToken ct) {
        try {
            using var file = SharedRead.Open(path);
            var head = new byte[TextProbe.SampleSize];
            int read = await file.ReadAsync(head.AsMemory(), ct);

            return TextProbe.LooksLikeText(head.AsSpan(0, read));
        } catch (OperationCanceledException) {
            return false;
        } catch {
            return false;
        }
    }


    private void LoadGif(string path) {
        // A header WIC cannot read - no codec (a .webp without its extension
        // from the Store), a damaged file - would leave the player blank;
        // the pane says why instead (ExplainMissingCodecAsync).
        if (ImageDecoder.StoredSize(path) is null) {
            Kind = PreviewKind.Unsupported;

            return;
        }

        // GifImage decodes the file lazily on the UI thread; we just set the URI.
        // Metadata (pixel size, EXIF if any) goes through the same reader as
        // for normal images so the footer summary line still works.
        GifUri = new Uri(path);
        if (_metadataReader is not null) {
            try { ImageMetadata = _metadataReader.Read(path); } catch { /* best effort */ }
        }
        Kind = PreviewKind.Gif;
    }

    private async Task LoadVideoAsync(string path, CancellationToken ct) {
        // MediaElement does its own threaded decode; we just hand it the URI.
        //
        // Kind first, then the URI. The view picks which player to hand the
        // file to from the kind, so setting the URI while the kind still
        // says "folder" hands a track to the video element — which opens
        // it, reports its length and then never plays it.
        Kind = PreviewKind.Video;
        MediaUri = new Uri(path);

        // The streams for the footer: the container's own headers, read
        // after the player has the file - a footer a moment late is better
        // than a player a moment late.
        var media = await Task.Run(() => MediaProbe.Read(path), ct);
        if (ct.IsCancellationRequested) {
            return;
        }

        _media = media;
        _mediaOf = path;
        ScheduleSummaryUpdate();
    }

    /// <summary>
    /// Neither the pane's player nor the system's opened the file at
    /// <paramref name="uri"/>: the transport goes - nothing in it would
    /// work - and the pane says why in its place. The codec, when the
    /// container named it (<see cref="MediaProbe"/>); for an extension from
    /// the Microsoft Store Windows lacks (<see cref="StoreCodecs"/>), the
    /// extension and the button to its page. A report about a file no
    /// longer shown is dropped.
    /// </summary>
    public async Task ReportUnplayableAsync(Uri? uri) {
        if (uri is null || MediaUri != uri || _kind is not (PreviewKind.Video or PreviewKind.Audio)) {
            return;
        }

        string path = uri.LocalPath;
        // A track's codec is on its card (AudioTags); a video's, in the probe.
        var codecs = _media?.Tracks.Where(t => t.Kind != MediaTrackKind.Subtitle).Select(t => (string?)t.Codec).ToList()
            ?? new List<string?> { _audio?.Codec };
        var (name, missing) = ServiceLocator.TryGet<ICodecProbe>() is { } probe
            ? await Task.Run(() => StoreCodecs.FirstMissingForMedia(path, codecs, probe))
            : (null, MissingCodec.None);
        // The registry was asked off the UI thread; the selection may have moved meanwhile.
        if (MediaUri != uri || _kind is not (PreviewKind.Video or PreviewKind.Audio)) {
            return;
        }

        string? codec = _media?.Video?.Codec ?? _media?.Tracks.FirstOrDefault(t => t.Kind == MediaTrackKind.Audio)?.Codec ?? _audio?.Codec;
        _missingCodec = missing;
        _mediaProblem = missing switch {
            MissingCodec.None when codec is null => Strings.PreviewMediaUnplayable,
            MissingCodec.None => string.Format(Strings.PreviewMediaUnplayableCodec, codec),
            MissingCodec.Hevc => Strings.PreviewVideoNeedsHevc,
            _ => string.Format(Strings.PreviewMediaNeedsCodec, name, StoreName(missing)),
        };
        Log.Info($"Preview: no player opened the file ({codec ?? "codec unknown"}; missing extension: {missing})");

        MediaUri = null;
        Kind = PreviewKind.Unsupported;
        Raise(nameof(PlaceholderText));
        Raise(nameof(HasStoreHint));
        OpenStoreCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    /// A music file: the same transport the video preview uses, plus what
    /// the container says about the track.
    ///
    /// <para>
    /// The playback itself needs nothing but the URI — Media Foundation
    /// reads both MP3 and FLAC on Windows 10 and later. The tags are ours
    /// to read (see <see cref="AudioTags"/>), on the pool: a cover can be
    /// a megabyte of JPEG, and that is a decode, on a file that may be on a
    /// network share.
    /// </para>
    /// </summary>
    private async Task LoadAudioAsync(string path, CancellationToken ct) {
        // Kind before the URI — see LoadVideoAsync for why the order matters.
        Kind = PreviewKind.Audio;
        MediaUri = new Uri(path);

        AudioTrackInfo? info = null;
        BitmapImage? cover = null;

        await Task.Run(() => {
            ct.ThrowIfCancellationRequested();
            info = AudioTags.Read(path);

            if (info?.Cover is { Length: > 0 } bytes) {
                cover = ImageDecoder.Stream(bytes);
            } else if (AudioTags.CoverBeside(path) is { } beside) {
                // A sleeve scan next to the tracks is regularly several
                // megabytes, and it is about to be drawn at 260 px — so it
                // is decoded at that size rather than in full and thrown
                // away.
                cover = ImageDecoder.File(beside, CoverDecodeWidth);
            }
        }, ct);

        if (ct.IsCancellationRequested) {
            return;
        }

        Audio = info;
        AudioCover = cover;
    }


    /// <summary>
    /// A 3D model. Parsed in Core (see <see cref="MeshFile"/>) and turned
    /// into WPF geometry by <see cref="ModelBuilder"/>, both on the worker
    /// thread, because building a mesh of a million triangles on the
    /// dispatcher is a frozen window.
    /// </summary>
    private async Task LoadModelAsync(string path, CancellationToken ct) {
        ModelScene? scene = null;

        await Task.Run(() => {
            ct.ThrowIfCancellationRequested();
            var mesh = MeshFile.Read(path);
            if (mesh is not null) {
                scene = ModelBuilder.Build(mesh, ct);
            }
        }, ct);

        if (ct.IsCancellationRequested) {
            return;
        }
        if (scene is not { } model) {
            Kind = PreviewKind.Unsupported;

            return;
        }

        ModelCenter = model.Center;
        ModelRadius = model.Radius;
        ModelDetail = string.Format(Strings.PreviewModelDetail, model.Triangles, model.Vertices);
        ModelDark = model.Dark;
        ModelWire = model.Wire;
        // Before the parts: their arrival is what places the model.
        _modelPath = path;
        ModelView = ServiceLocator.TryGet<IModelViews>()?.Get(path) ?? ModelView.Default;
        ModelParts = model.Parts;
        Kind = PreviewKind.Model;
    }

    /// <summary>
    /// The model on screen was turned by hand: the view is kept for the
    /// next time it opens (<see cref="IModelViews"/>), and its tile is drawn
    /// again the way it now stands.
    /// </summary>
    public void RememberModelView(ModelView view) {
        if (_modelPath is not { } path || ServiceLocator.TryGet<IModelViews>() is not { } views) {
            return;
        }

        ModelView = view.Normalized();
        views.Set(path, ModelView);
        AsyncIcon.Invalidate(path);
    }


    private async Task LoadImageAsync(string path, CancellationToken ct) {
        // A pane just shown has not been laid out: with no box the picture
        // would be decoded whole - a 45-megapixel JPEG is hundreds of
        // milliseconds and a couple of hundred megabytes - for a pane that
        // says its size a frame or two later.
        if (_boxWidth <= 0 || _boxHeight <= 0) {
            _boxKnown ??= new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
            await Task.WhenAny(_boxKnown.Task, Task.Delay(BoxWaitMs, ct));
            ct.ThrowIfCancellationRequested();
        }

        // The cache knows files by their row: a shortcut's target and an
        // archive entry's scratch copy are decoded every time, as before.
        var entry = _primary;
        string? key = entry is not null && string.Equals(entry.FullPath, path, StringComparison.OrdinalIgnoreCase)
            ? PictureCache.KeyOf(entry, _boxWidth, _boxHeight)
            : null;
        if (key is not null) {
            // The picture on show stays in the cache whatever the pictures
            // decoded ahead of it need.
            _pictures.Keep(new[] { key });
        }
        if (key is null || !_pictures.TryGet(key, out var picture)) {
            // A held arrow key: this picture is likely gone before its
            // decode ends, and a decode cannot be stopped half-way.
            if (_primaryBurst) {
                await Task.Delay(BurstDelayMs, ct);
            }

            // Asked again after the wait: the picture decoded ahead that
            // the selection has just come to may have been finished meanwhile.
            if (key is null || !_pictures.TryGet(key, out picture)) {
                double boxWidth = _boxWidth;
                double boxHeight = _boxHeight;
                var decoded = await Task.Run(() => {
                    using var measure = PerfLog.Measure("bg.preview-decode");

                    return PictureLoader.Decode(path, _metadataReader, boxWidth, boxHeight, ct);
                }, ct);
                // Kept even when the selection has moved on: it may come
                // straight back, and the work is done.
                if (decoded is not null && key is not null && _isVisible) {
                    _pictures.Put(key, decoded);
                }
                if (ct.IsCancellationRequested) {
                    return;
                }
                if (decoded is null) {
                    _pictureFactsStale = false;
                    ImageMetadata = null;
                    IsRawImage = false;
                    Kind = PreviewKind.Unsupported;

                    return;
                }

                picture = decoded;
            }
        }

        ShowPicture(path, picture, ct);
        // Measured from the selection moving to the picture being
        // put up; a line in the log only for the slow ones (PerfLog). Once
        // per move: the same file loaded again - a refit, the RAW switch,
        // the pane shown again - is not a selection taking that long.
        if (!_shownMeasured) {
            _shownMeasured = true;
            PerfLog.Note("preview.shown", Stopwatch.GetElapsedTime(_primaryChangedAt).TotalMilliseconds);
        }
        // Only for a picture shown from its own row: the rows around an
        // archive entry's scratch copy are paths inside the archive, which
        // nothing on disk answers to.
        if (key is not null) {
            DecodeNeighborsAsync(ct).Forget(Log.Current, "DecodeNeighbors");
        }
    }


    /// <summary>Puts a decoded picture up and starts what follows it: the whole frame for the zoom, the sensor decode.</summary>
    private void ShowPicture(string path, DecodedPicture picture, CancellationToken ct) {
        _shownPicture = (path, _primary?.FullPath ?? path, picture);
        _pictureFactsStale = false;
        ImageMetadata = picture.Meta;
        IsRawImage = picture.IsRaw;

        bool decode = _showRawDecode && (picture.Embedded is not null || picture.CodecPreview);
        // Only a CR3 carries a bigger JPEG than its quick one: a TIFF-shaped
        // RAW already gave its biggest, and asking again read those
        // megabytes a second time to find the same length.
        bool bigger = !decode && picture.Embedded is not null
            && Path.GetExtension(path).Equals(".cr3", StringComparison.OrdinalIgnoreCase);
        bool whole = !decode && !bigger && picture.Downscaled;
        // Before the picture goes up: the helpers wait for the bigger one.
        _fullPending = decode || bigger || whole;
        _zoomImage = null;
        // Capped at the frame the camera recorded only while a frame that
        // big is on its way (PictureLoader.WholeFrame): the preview is drawn
        // at that size at once and then sharpens. A preview that is all
        // there is is not stretched past its own pixels.
        bool framed = (decode || bigger) && picture.FrameWidth > 0;
        ImageCapWidth = framed ? picture.FrameWidth : picture.NaturalWidth;
        ImageCapHeight = framed ? picture.FrameHeight : picture.NaturalHeight;
        Image = picture.Fit;
        Kind = PreviewKind.Image;
        ScheduleHelpers();
        if (decode) {
            LoadRawDecodeAsync(path, picture.Meta?.Orientation, picture.Fit, ct).Forget(Log.Current, "LoadRawDecode");
        } else if (bigger || whole) {
            LoadFullSizeAsync(path, picture, bigger, ct).Forget(Log.Current, "LoadFullSize");
        }
    }


    /// <summary>A picture is on show, to be copied whole (<see cref="PictureToCopyAsync"/>).</summary>
    public bool ShowsPicture => _kind == PreviewKind.Image && _shownPicture is not null;

    /// <summary>The name of the picture Ctrl+C copies, for the status line.</summary>
    public string ShownPictureName => _shownPicture is { } shown ? NameShown.Of(Path.GetFileName(shown.Path)) : "";

    /// <summary>
    /// Ctrl+C on the picture on show (decision 2026-12-10): the whole frame,
    /// turned upright, as PNG and as a DIB - encoded on the pool - with the
    /// file it came from: a shortcut's target, a folder's one file. Inside
    /// an archive or on a phone the file is the entry, which no other
    /// program can open (<c>OnDisk</c> false). The frame is the zoom's; when
    /// it has not come yet, it is decoded here. Null when nothing could be
    /// had.
    /// </summary>
    public async Task<(string Path, bool OnDisk, byte[] Png, byte[] Dib)?> PictureToCopyAsync() {
        if (!ShowsPicture || _shownPicture is not { } shown) {
            return null;
        }
        var (path, entry, picture) = shown;

        bool onDisk = !Containers.Inside(entry) && !DevicePath.Is(entry);
        var ready = !_fullPending ? ZoomSource as BitmapSource : null;
        if (ready is { IsFrozen: false }) {
            ready = ready.Clone();
            ready.Freeze();
        }

        try {
            return await Task.Run(() => {
                using var measure = PerfLog.Measure("bg.copy-picture");
                // The fitted one only when it is the whole frame: a smaller
                // copy said to be the picture would be a silent wrong answer.
                var frame = ready ?? PictureLoader.Whole(path, picture)
                    ?? (picture.Downscaled ? throw new IOException("the whole frame could not be decoded") : picture.Fit);
                var png = new PngBitmapEncoder();
                png.Frames.Add(BitmapFrame.Create(frame));
                using var stream = new MemoryStream();
                png.Save(stream);

                return (onDisk ? path : entry, onDisk, stream.ToArray(), DibFile.FromBgra(ReviewOverlay.Working(frame, int.MaxValue)));
            });
        } catch (Exception ex) {
            // A file gone or a frame no encoder takes: nothing copied, said so.
            Log.Warn($"Preview: the picture {path} could not be copied - {ex.Message}");

            return null;
        }
    }


    /// <summary>
    /// The pictures around the one on show, decoded into the cache while
    /// the user looks - the next arrow key finds its
    /// picture ready. One at a time, the likelier first, and stopped with
    /// the load that started it: the selection moved, and the neighbours
    /// are someone else's now - but one finished by then is kept, the
    /// selection may have moved onto it. One that would not fit in what the
    /// frames' share has left (<see cref="PictureMemory"/>) is not decoded.
    /// </summary>
    private async Task DecodeNeighborsAsync(CancellationToken ct) {
        if (Listing is null || _primary is not { } current) {
            return;
        }

        var neighbors = PreviewNeighbors.Of(Listing(), current, _previousPrimaryPath);
        double boxWidth = _boxWidth;
        double boxHeight = _boxHeight;
        // What stays while they come in: the picture on show and all of
        // them - dropped to make room for one another, they would be
        // decoded twice.
        _pictures.Keep(neighbors.Select(n => PictureCache.KeyOf(n, boxWidth, boxHeight))
            .Append(PictureCache.KeyOf(current, boxWidth, boxHeight)));
        try {
            foreach (var neighbor in neighbors) {
                string key = PictureCache.KeyOf(neighbor, boxWidth, boxHeight);
                if (_pictures.Contains(key)) {
                    continue;
                }

                long bytes = await Task.Run(
                    () => PictureLoader.DecodedBytes(neighbor.FullPath, _metadataReader, boxWidth, boxHeight), ct);
                if (!_pictures.Fits(bytes)) {
                    continue;
                }

                var decoded = await Task.Run(() => {
                    using var measure = PerfLog.Measure("bg.preview-ahead");

                    return PictureLoader.Decode(neighbor.FullPath, _metadataReader, boxWidth, boxHeight, ct);
                }, ct);
                // Kept even when the selection has moved on: it may have
                // moved onto this very picture, which then waits for no decode.
                if (decoded is not null && _isVisible) {
                    _pictures.Put(key, decoded);
                }
                if (ct.IsCancellationRequested) {
                    return;
                }
            }
        } catch (OperationCanceledException) {
            // The selection moved on.
        } catch (Exception ex) {
            // A neighbour that cannot be read is found out when it is shown.
            Log.Info($"Preview: decoding ahead failed - {ex.Message}");
        }
    }


    /// <summary>
    /// The second half of a picture: the whole frame, for the 1:1 zoom
    /// (<see cref="ZoomSource"/>) - the fitted one is decoded to the pane,
    /// and a CR3's quick preview is 1620 px of a 6000-px
    /// frame. The fitted picture stays on screen: put in its place, the same
    /// picture resampled from four times the pixels was a visible twitch a
    /// quarter of a second after every arrow key. The exception is a CR3 in
    /// a pane wider than its quick preview: then the fitted one is too small,
    /// and a copy of the big JPEG fitted to the pane takes its place.
    ///
    /// <para>
    /// Not awaited by the load - the pane is loaded once the fitted one is
    /// up - and only after the selection has stood still for a moment: a
    /// held arrow key must not start a 24-megapixel decode, a hundred
    /// megabytes of bitmap, for every frame it passes. A decode cannot be
    /// stopped half-way, only not started.
    /// </para>
    /// </summary>
    /// <param name="bigger">A CR3: its biggest JPEG is another one than the quick one it was fitted from.</param>
    private async Task LoadFullSizeAsync(string path, DecodedPicture picture, bool bigger, CancellationToken ct) {
        var fit = picture.Fit;
        try {
            await Task.Delay(FullSizeDwellMs, ct);

            double boxWidth = _boxWidth;
            double boxHeight = _boxHeight;
            var (full, refit) = await Task.Run(() => {
                ct.ThrowIfCancellationRequested();
                using var measure = PerfLog.Measure("bg.preview-whole");
                int? orientation = picture.Meta?.Orientation;
                // The same bytes again: the file carries one JPEG.
                if (bigger && ImageDecoder.RawPreviewBytes(path, fullSize: true) is { } jpeg
                    && jpeg.Length != picture.Embedded?.Length
                    && ImageDecoder.Stream(jpeg) is { } raw) {
                    var whole = ImageDecoder.ApplyOrientation(raw, orientation);
                    var sharper = PictureFit.TooSmall(
                        fit.PixelWidth, fit.PixelHeight, whole.PixelWidth, whole.PixelHeight, boxWidth, boxHeight)
                        ? PictureLoader.Refit(jpeg, orientation, boxWidth, boxHeight)
                        : null;

                    return (whole, sharper);
                }

                return (PictureLoader.Whole(path, picture), (BitmapSource?)null);
            }, ct);

            if (!ct.IsCancellationRequested && ReferenceEquals(_image, fit) && full is not null) {
                _zoomImage = full;
                if (refit is not null) {
                    ImageCapWidth = full.PixelWidth;
                    ImageCapHeight = full.PixelHeight;
                    fit = refit;
                    Image = refit;
                }
                Raise(nameof(ZoomSource));
                Raise(nameof(ZoomDisplay));
            }
        } catch (OperationCanceledException) {
            // The selection moved on.
        }

        // The wait is over, a bigger picture or none: the helpers measure
        // on what there is.
        if (!ct.IsCancellationRequested && ReferenceEquals(_image, fit)) {
            _fullPending = false;
            ScheduleHelpers();
        }
    }


    /// <summary>
    /// The sensor decode of a RAW, with the RAW switch on
    /// (<see cref="ShowRawDecode"/>). The quick preview is up at once, as
    /// with the switch off, and the real frame takes its place about a
    /// second later - it used to be the other way round: a second of veil
    /// over nothing on every file, and a spinner over the middle of the
    /// picture once there was one (2026-09-22).
    ///
    /// <para>
    /// Not started for a selection passing through (the same dwell as
    /// <see cref="LoadFullSizeAsync"/>), and one at a time: a decode cannot
    /// be stopped half-way, and one queued per frame passed would keep the
    /// disk and a core busy long after the arrow key was let go. One
    /// cancelled while it waits leaves before it starts.
    /// </para>
    /// </summary>
    private async Task LoadRawDecodeAsync(string path, int? orientation, BitmapSource quick, CancellationToken ct) {
        bool gated = false;
        try {
            await Task.Delay(FullSizeDwellMs, ct);
            IsRawDecoding = true;
            await _rawDecodeGate.WaitAsync(ct);
            gated = true;

            var decoded = await Task.Run(() => {
                ct.ThrowIfCancellationRequested();

                return ImageDecoder.File(path) is { } raw ? ImageDecoder.ApplyOrientation(raw, orientation) : null;
            }, ct);
            if (ct.IsCancellationRequested || !ReferenceEquals(_image, quick)) {
                return;
            }

            _fullPending = false;
            if (decoded is not null) {
                _zoomImage = null;
                ImageCapWidth = decoded.PixelWidth;
                ImageCapHeight = decoded.PixelHeight;
                Image = decoded;
            }
            ScheduleHelpers();
        } catch (OperationCanceledException) {
            // The selection moved on; its own load owns the spinner now.
        } finally {
            if (gated) {
                _rawDecodeGate.Release();
            }
            if (!ct.IsCancellationRequested) {
                IsRawDecoding = false;
            }
        }
    }


    private async Task LoadTextAsync(string path, CancellationToken ct) {
        if (await ReadForPreviewAsync(path, ct) is not { } file) {
            return;
        }

        NoteRest(file, path, prefix: 0);
        Text = PreviewText.Clip(file);
        Kind = PreviewKind.Text;
    }

    /// <summary>
    /// What of <paramref name="file"/> the pane leaves out, for the find to
    /// count (<see cref="CountPastShownAsync"/>): past the read budget the
    /// file is read again, past the pane's characters only the rest in
    /// memory is. <paramref name="prefix"/> is the note put in front of the
    /// text, which the find's offsets count too.
    /// </summary>
    private void NoteRest(PreviewTextFile file, string? path, int prefix) {
        bool goesOn = PreviewText.GoesOn(file);
        int shown = PreviewText.ShownChars(file);
        _restPath = goesOn && file.Clipped ? path : null;
        _restText = goesOn && !file.Clipped ? file.Text[shown..] : null;
        _restSkip = shown;
        ShownTextLength = goesOn ? prefix + shown : null;
        Raise(nameof(TextGoesOn));
    }


    /// <summary>
    /// A program or a library: a card of what it says about itself
    /// instead of "no preview". Nothing is run - the header is a few
    /// hundred bytes, the version resource and the signature are read by
    /// Windows without loading the file as code. The version, the header
    /// and the icon come at once, the signature after them: its check reads
    /// the whole file. A program the selection stands on for a moment is
    /// checked then, one at a time; a big one only when asked.
    /// </summary>
    private async Task LoadExecutableAsync(string path, CancellationToken ct) {
        if (ServiceLocator.TryGet<IExecutableInfoReader>() is not { } reader) {
            Kind = PreviewKind.Unsupported;

            return;
        }

        var (info, icon, size, written) = await Task.Run(
            () => (reader.Read(path), LoadIcon(path, IconSize.Large), SizeOf(path), File.GetLastWriteTimeUtc(path)), ct);
        if (ct.IsCancellationRequested) {
            return;
        }
        if (info is null) {
            Kind = PreviewKind.Unsupported;

            return;
        }

        _signatureKey = $"{path}|{size}|{written.Ticks}";
        bool known = _signatures.TryGetValue(_signatureKey, out var signature);
        bool byItself = size <= SignatureByItselfBytes;
        _executablePath = path;
        _executableInfo = info;
        ExecutableIcon = icon;
        ExecutableTitle = info.Description ?? Path.GetFileName(path);
        ExecutableFacts = ExecutableCard.Facts(info, known ? ExecutableCard.Signature(signature!)
            : byItself ? Strings.PreviewExeSignatureChecking
            : string.Format(Strings.PreviewExeSignatureNotChecked, SizeFormatter.Format(size)));
        CanCheckSignature = !known && !byItself;
        Kind = PreviewKind.Executable;
        if (!known && byItself) {
            CheckSignatureAsync(reader, path, info, dwell: true, ct).Forget(Log.Current, "CheckSignature");
        }
    }

    /// <summary>The button on a big program's card: its signature, now.</summary>
    private void CheckSignatureNow() {
        if (!CanCheckSignature || _executablePath is not { } path || _executableInfo is not { } info
            || ServiceLocator.TryGet<IExecutableInfoReader>() is not { } reader) {
            return;
        }

        CanCheckSignature = false;
        ExecutableFacts = ExecutableCard.Facts(info, Strings.PreviewExeSignatureChecking);
        CheckSignatureAsync(reader, path, info, dwell: false, _epoch.Current).Forget(Log.Current, "CheckSignature");
    }

    /// <summary>
    /// The signature, onto the card's line. Waits for the check before it -
    /// one at a time - and for the selection to stand still first when
    /// <paramref name="dwell"/>; a selection that moves on meanwhile takes
    /// the check with it. Started, it runs to the end: nothing stops
    /// <c>WinVerifyTrust</c> half-way, and the answer about a file no
    /// longer on the card is dropped.
    /// </summary>
    private async Task CheckSignatureAsync(
        IExecutableInfoReader reader, string path, ExecutableInfo info, bool dwell, CancellationToken ct) {
        bool gated = false;
        string? key = _signatureKey;
        try {
            if (dwell) {
                await Task.Delay(FullSizeDwellMs, ct);
            }
            await _signatureGate.WaitAsync(ct);
            gated = true;

            var signature = await Task.Run(() => reader.ReadSignature(path));
            if (key is not null) {
                if (_signatures.Count >= MaxSignaturesKept) {
                    _signatures.Clear();
                }
                _signatures[key] = signature;
            }
            if (!ct.IsCancellationRequested && ReferenceEquals(_executableInfo, info)) {
                ExecutableFacts = ExecutableCard.Facts(info, ExecutableCard.Signature(signature));
            }
        } catch (OperationCanceledException) {
            // The selection moved on before the check began.
        } finally {
            if (gated) {
                _signatureGate.Release();
            }
        }
    }


    /// <summary>
    /// A Word, Office, OpenDocument or EPUB file, as its text -
    /// read the way the content search reads it, and cached with it: a
    /// document searched a minute ago shows at once. The note on top says
    /// what is missing, so a table read as a column of words is not taken
    /// for the document.
    /// </summary>
    private async Task LoadDocumentTextAsync(string path, CancellationToken ct) {
        if (ServiceLocator.TryGet<ContentSearchService>() is not { } search) {
            Kind = PreviewKind.Unsupported;

            return;
        }

        // The row, when the file is the one selected; a shortcut's target
        // or an archive entry's copy is stamped here, off this thread.
        var primary = _primary;
        (string? Text, long Size) read;
        try {
            read = await Task.Run(() => {
                var entry = primary is { } p && string.Equals(p.FullPath, path, StringComparison.OrdinalIgnoreCase)
                    ? p
                    : new FileSystemEntry(Path.GetFileName(path), path, EntryKind.File, SizeOf(path),
                        File.GetLastWriteTimeUtc(path), false, false, false, false);
                long size = entry.Size ?? 0;

                return size > PreviewText.BookMaxFileSize ? (null, size) : (search.DocumentText(entry, ct), size);
            }, ct);
        } catch (OperationCanceledException) {
            return;
        }
        if (ct.IsCancellationRequested) {
            return;
        }
        if (string.IsNullOrWhiteSpace(read.Text)) {
            // A "read me.doc" of an old archive is plain text under a Word
            // name; the filter turned it down - it is shown as what it is.
            if (await Task.Run(() => LooksLikeTextAsync(path, ct), ct)) {
                await LoadTextAsync(path, ct);
            } else {
                _epoch.Enter(ct);
                Kind = PreviewKind.Unsupported;
            }

            return;
        }

        TextWrap = System.Windows.TextWrapping.Wrap;
        string note = Strings.PreviewDocumentTextNote + "\n\n";
        var document = new PreviewTextFile(read.Text, false, read.Size);
        NoteRest(document, null, note.Length);
        Text = note + PreviewText.Clip(document);
        Kind = PreviewKind.Text;
    }


    /// <summary>
    /// An SVG: the picture it draws, in the web view - or its
    /// markup, with <see cref="ShowSvgSource"/>. The picture goes in as an
    /// image with the file's bytes in a data URI: an image runs no script of
    /// its own and fetches nothing, which a page opened straight from the
    /// file would. Past <see cref="MaxSvgPictureBytes"/> the page would not
    /// fit the string the web view takes, and the markup is shown.
    /// </summary>
    private async Task LoadSvgAsync(string path, string ext, CancellationToken ct) {
        IsSvg = true;
        if (!_showSvgSource) {
            byte[]? svg = await Task.Run(() => ReadUpTo(path, MaxSvgPictureBytes), ct);
            if (ct.IsCancellationRequested) {
                return;
            }
            if (svg is not null) {
                WebHtml = PreviewText.SvgPage(svg, CssColor(_contentPalette.Background));
                Kind = PreviewKind.Web;

                return;
            }
        }

        await LoadCodeAsync(path, ext, ct);
    }

    /// <summary>
    /// A table: its sheets as a grid in the web view (<see cref="SheetReader"/>,
    /// <see cref="PreviewText.SheetPage"/>). A CSV or TSV is text too, and
    /// <see cref="ShowTableSource"/> shows it so; a file that does not read
    /// as a table is shown the way it was before tables - text, or a
    /// workbook's text as the content search reads it.
    /// </summary>
    private async Task LoadTableAsync(string path, CancellationToken ct) {
        bool isText = SheetReader.IsText(path);
        IsTableText = isText;
        if (isText && _showTableSource) {
            await LoadTextAsync(path, ct);

            return;
        }

        string? page = await Task.Run(() => SheetReader.Read(path) is { Count: > 0 } sheets ? PreviewText.SheetPage(sheets) : null, ct);
        if (ct.IsCancellationRequested) {
            return;
        }
        if (page is null) {
            if (isText) {
                await LoadTextAsync(path, ct);
            } else {
                await LoadDocumentTextAsync(path, ct);
            }

            return;
        }

        WebHtml = page;
        Kind = PreviewKind.Web;
    }

    /// <summary>
    /// A font: its names and its face at several sizes
    /// (<see cref="FontCard"/>). Read from a copy in the scratch folder -
    /// WPF keeps a font file it has read open for the life of the process,
    /// and the user's own file must stay free to move, rename and delete.
    /// One copy per reading of the file (path, time, size): a changed font
    /// is a new copy, the held one waits for the sweep.
    /// </summary>
    private async Task LoadFontAsync(string path, CancellationToken ct) {
        string? copy = await Task.Run(() => FontCopy(path), ct);
        if (ct.IsCancellationRequested) {
            return;
        }

        // Off the UI thread: a CJK font walks tens of thousands of glyphs,
        // and nothing the card holds is a DispatcherObject.
        var face = copy is null ? null : await Task.Run(() => FontCard.Read(copy), ct);
        if (ct.IsCancellationRequested) {
            return;
        }

        if (face is null) {
            Kind = PreviewKind.Unsupported;

            return;
        }

        Font = face;
        Kind = PreviewKind.Font;
    }

    /// <summary>
    /// The copy of a font file WPF reads instead of it, alone in its scratch
    /// folder (<see cref="LoadFontAsync"/>); null when it cannot be made.
    /// Pool thread.
    /// </summary>
    private static string? FontCopy(string path) {
        try {
            var info = new FileInfo(path);
            string folder = TempFiles.FolderFor($"{path}|{info.LastWriteTimeUtc.Ticks}|{info.Length}");
            string target = Path.Combine(folder, info.Name);
            if (!File.Exists(target)) {
                // Under another name first: a copy a cancelled reading left
                // half written must not pass for the font.
                Directory.CreateDirectory(folder);
                string part = target + "." + Guid.NewGuid().ToString("N") + ".part";
                File.Copy(path, part);
                try {
                    File.Move(part, target);
                } catch (IOException) when (File.Exists(target)) {
                    // Another reading got there first: its copy is whole.
                    File.Delete(part);
                }
            }

            return target;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    /// <summary>
    /// Several fonts as a list (<see cref="PreviewKind.Fonts"/>): a row a
    /// face - a collection's faces each - up to <see cref="FontStack.MaxFonts"/>,
    /// rows at once under the files' names, then each face read on the pool
    /// in turn (copy, as <see cref="LoadFontAsync"/>) and its row filled.
    /// A newer selection cancels the reading. The same files again keep the
    /// rows; a face WPF does not read is tried again then - it costs a look
    /// at a copy already made.
    /// </summary>
    private async Task ShowFontsAsync(IReadOnlyList<FileSystemEntry> files, int others, CancellationToken ct) {
        FontsOthers = others > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.PreviewFontsOthers, others) : "";
        Kind = PreviewKind.Fonts;
        var paths = files.Select(f => f.FullPath).ToList();
        // A font replaced in place is a new face: the time and the size are in the key.
        var keys = files.Select(f => $"{f.FullPath}|{f.ModifiedUtc.Ticks}|{f.Size}").ToList();
        var rows = _fontRows;
        if (!keys.SequenceEqual(_fontRowsOf, StringComparer.OrdinalIgnoreCase)) {
            FontRows = Array.Empty<FontRow>();
            FontsMore = "";
            _fontRowsOf = Array.Empty<string>();
            IReadOnlyList<(int File, int Face)> faces;
            int rest;
            try {
                (faces, rest) = await Task.Run(() => FontStack.Faces(paths.Count, i => FontCard.CollectionSize(paths[i])), ct);
            } catch (OperationCanceledException) {
                return;
            }
            if (ct.IsCancellationRequested) {
                return;
            }

            rows = faces.Select(f => new FontRow(paths[f.File], files[f.File].Name, f.Face)).ToList();
            FontRows = rows;
            _fontRowsOf = keys;
            FontsMore = rest > 0 ? string.Format(CultureInfo.CurrentCulture, Strings.PreviewFontsMore, rest) : "";
        }
        // The same files again read only what a cancelled reading left.
        foreach (var row in rows.Where(r => r.Face is null).ToList()) {
            FontFace? face;
            try {
                face = await Task.Run(() => FontCopy(row.FullPath) is { } copy ? FontCard.Read(copy, row.FaceIndex) : null, ct);
            } catch (OperationCanceledException) {
                return;
            }
            if (ct.IsCancellationRequested) {
                return;
            }
            row.Face = face;
            row.Runs = face is null ? Array.Empty<FontRun>() : FontCard.Line(face, _fontSampleText);
        }
    }

    /// <summary>The whole file, or null when it is bigger than <paramref name="limit"/> or cannot be read.</summary>
    private static byte[]? ReadUpTo(string path, long limit) {
        try {
            using var file = SharedRead.Open(path);
            if (file.Length > limit) {
                return null;
            }

            var bytes = new byte[file.Length];
            file.ReadExactly(bytes);

            return bytes;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    private static string CssColor(Brush brush) {
        var color = brush is SolidColorBrush solid ? solid.Color : Colors.White;

        return $"#{color.R:X2}{color.G:X2}{color.B:X2}";
    }


    private async Task LoadCodeAsync(string path, string ext, CancellationToken ct) {
        if (await ReadForPreviewAsync(path, ct) is not { } file) {
            return;
        }

        NoteRest(file, path, prefix: 0);
        CodeText = PreviewText.Clip(file, "// ");
        CodeExtension = ext;
        Kind = PreviewKind.Code;
    }


    private async Task LoadMarkdownAsync(string path, CancellationToken ct) {
        if (await ReadForPreviewAsync(path, ct) is not { } file) {
            return;
        }

        string html = await Task.Run(() => PreviewText.MarkdownToHtml(file), ct);
        _epoch.Enter(ct);
        WebHtml = PreviewText.WrapHtml(html);
        Kind = PreviewKind.Web;
    }


    /// <summary>
    /// The read every text-shaped loader starts with, and the two answers
    /// that end the load right there: a cancelled read (a newer selection
    /// owns the pane now) and a file that cannot be read at all. Null means
    /// the caller has nothing left to do.
    /// </summary>
    private async Task<PreviewTextFile?> ReadForPreviewAsync(string path, CancellationToken ct) {
        PreviewTextFile? read;
        try {
            // Opening the file is synchronous however the stream is read
            // afterwards; on the pool so a sleeping disk waits there.
            read = await Task.Run(() => PreviewText.ReadAsync(path, ct), ct);
        } catch (OperationCanceledException) {
            return null;
        }

        if (!_epoch.IsCurrent(ct)) {
            return null;
        }
        if (read is null) {
            Kind = PreviewKind.Unsupported;

            return null;
        }

        return read;
    }


    /// <summary>
    /// FictionBook. Parsed in Core into an HTML fragment and shown through
    /// the same WebView2 the PDF and Markdown previews use — the format is
    /// XML, so there is nothing to install and nothing to shell out to.
    /// </summary>
    private async Task LoadBookAsync(string path, CancellationToken ct) {
        long size;
        try {
            size = await Task.Run(() => new FileInfo(path).Length);
        } catch {
            _epoch.Enter(ct);
            Kind = PreviewKind.Unsupported;

            return;
        }
        _epoch.Enter(ct);
        if (size > PreviewText.BookMaxFileSize) {
            Kind = PreviewKind.Unsupported;

            return;
        }

        Fb2Preview? book;
        try {
            book = await Task.Run(() => {
                using var file = SharedRead.Open(path);

                return Fb2Document.Read(file);
            }, ct);
        } catch (OperationCanceledException) {
            return;
        } catch {
            _epoch.Enter(ct);
            Kind = PreviewKind.Unsupported;

            return;
        }

        if (ct.IsCancellationRequested) {
            return;
        }
        if (book is null) {
            Kind = PreviewKind.Unsupported;

            return;
        }

        string body = book.Truncated
            ? book.BodyHtml + $"<p class='fb2-cut'>{Strings.PreviewBookTruncated}</p>"
            : book.BodyHtml;

        WebHtml = PreviewText.WrapHtml(body, PreviewText.BookCss);
        Kind = PreviewKind.Web;
    }



    /// <param name="keepImage">Leave the picture up - the next thing to show is a picture too (<see cref="UpdatePreviewAsync"/>).</param>
    private void ClearPreviewContent(bool keepImage = false) {
        // A sensor decode of the file before is cancelled with its load.
        IsRawDecoding = false;
        _restPath = null;
        _restText = null;
        ShownTextLength = null;
        Raise(nameof(TextGoesOn));
        Text = null;
        TextWrap = System.Windows.TextWrapping.NoWrap;
        if (!keepImage) {
            _zoomImage = null;
            Image = null;
            ImageCapWidth = double.PositiveInfinity;
            ImageCapHeight = double.PositiveInfinity;
            ImageMetadata = null;
            IsRawImage = false;
            _pictureOf = null;
            Raise(nameof(PictureName));
        }
        CodeText = null;
        CodeExtension = null;
        HexFile = null;
        _hexOffered = false;
        WebUri = null;
        WebHtml = null;
        GifUri = null;
        MediaUri = null;
        _media = null;
        _mediaOf = null;
        _mediaProblem = null;
        Audio = null;
        AudioCover = null;
        ExecutableIcon = null;
        ExecutableTitle = "";
        ExecutableFacts = Array.Empty<PreviewFact>();
        // A signature check still running is about the program that went.
        _executablePath = null;
        _executableInfo = null;
        _signatureKey = null;
        CanCheckSignature = false;
        ModelParts = Array.Empty<ModelPart>();
        ModelWire = null;
        _modelPath = null;
        Font = null;
        ClearSfz();
        ModelDetail = "";
        DocumentPath = null;
        LinkTarget = null;
        _linkBroken = false;
        _linkOnNetwork = false;
        _archiveEntryTooBig = false;
        _lockedBy = null;
        if (_missingCodec != MissingCodec.None) {
            _missingCodec = MissingCodec.None;
            Raise(nameof(HasStoreHint));
            OpenStoreCommand.RaiseCanExecuteChanged();
        }
        // Two files in a row can land on Unsupported for different reasons
        // (a broken shortcut, an entry too big to unpack), and the Kind
        // setter then never fires. The placeholder is re-read here, when
        // the reasons are cleared, and again wherever one is set.
        Raise(nameof(PlaceholderText));
        ArchiveEntries.Clear();
        ArchiveHeadline = "";
        ArchiveMore = "";
        SetVolume(null);
    }


    /// <summary>
    /// Takes the user to the file the previewed shortcut points at. The
    /// pane can already show it; this is for when looking is not enough and
    /// they want to be standing next to it.
    /// </summary>
    private void GoToLinkTarget() {
        if (_linkTarget is { } target) {
            RevealRequested?.Invoke(this, target);
        }
    }


    // --- Companion pipeline --------------------------------------------

    private void ScheduleCompanionUpdate() {
        _companionCts?.Cancel();
        _companionCts = new CancellationTokenSource();
        UpdateCompanionsAsync(_companionCts.Token).Forget(Log.Current, "UpdateCompanions");
    }

    private async Task UpdateCompanionsAsync(CancellationToken ct) {
        if (!_isVisible || _companionMetadata is null || _primary is null) {
            ClearCompanionInfo();

            return;
        }

        var companions = _primary.Companions ?? Array.Empty<string>();
        if (companions.Count == 0 && !EmbeddedRating.Reads(_primary.Name)) {
            ClearCompanionInfo();
            // Nothing beside the file — but if it is a photograph, the stars
            // still appear, because "rate this raw" should not mean "go and
            // make it a sidecar first in another program".
            OfferRating(_primary);
            _companionsOf = _primary.FullPath;
            NoteRatingShown(_primary.FullPath);

            return;
        }

        // Sidecars are tiny, but they still live on the same disk that can
        // be a sleeping spindle or a network share — off the UI thread like
        // every other read here. So is the photo's own rating, a header read
        // the folder's rating pass has usually cached already.
        var primary = _primary;
        var loaded = await Task.Run(() => Load(primary, companions), ct);
        if (ct.IsCancellationRequested) {
            return;
        }

        // Cleared here, in the same breath as it is filled, not before the
        // read: a block that folds for the few milliseconds of the read and
        // unfolds again changes the footer's height twice per file, and the
        // picture above it - a portrait one is fitted by height - twitches
        // on every arrow key through a folder of photographs with sidecars.
        ClearCompanionInfo();
        UnityGuid = loaded.Meta?.Guid;
        UnityDetail = DescribeMeta(loaded.Meta);
        ShowRating(loaded.RatingSidecars, loaded.Rating);

        // A photo can have companions and still no place for a rating — a
        // Unity .meta next to a PNG is the everyday case.
        if (loaded.RatingSidecars.Count == 0) {
            OfferRating(_primary);
        }
        _companionsOf = _primary.FullPath;
        NoteRatingShown(_primary.FullPath);
    }

    private (UnityMetaInfo? Meta, IReadOnlyList<string> RatingSidecars, SidecarRating? Rating) Load(
        FileSystemEntry primary, IReadOnlyList<string> companions) {
        UnityMetaInfo? meta = null;
        foreach (string path in companions) {
            if (meta is null && Path.GetExtension(path).Equals(".meta", StringComparison.OrdinalIgnoreCase)) {
                meta = _companionMetadata!.ReadUnityMeta(path);
            }
        }

        var sidecars = _companionMetadata!.RatingSidecars(primary.Name, companions);
        var fromSidecars = _companionMetadata.ReadRating(sidecars);

        return (meta, sidecars, EmbeddedRating.Merge(fromSidecars, _companionMetadata.PhotoRating(primary)));
    }

    /// <summary>
    /// Offers the rating row for a picture that has no sidecar yet. Only
    /// pictures: a rating on a spreadsheet is a file nobody asked for, and
    /// the sidecar formats Wander writes are photo formats. And only where
    /// a sidecar can be written: next to a <c>$R</c> file in the Recycle
    /// Bin it is litter, inside an archive it is impossible.
    /// </summary>
    private void OfferRating(FileSystemEntry entry) {
        if (RatingRequested is null || entry.IsFolderLike || !ImageFormats.IsImage(entry.Name)) {
            return;
        }
        if (entry.OriginalLocation is not null || Archives.Of(entry.FullPath) is not null || DevicePath.Is(entry.FullPath)) {
            return;
        }

        _ratingTarget = entry.FullPath;
        Raise(nameof(HasRating));
        Raise(nameof(IsRatingUnsaved));
        SetRankCommand.RaiseCanExecuteChanged();
        SetColorLabelCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Points the rating row at its sidecars (or at none) and refreshes what it shows.</summary>
    private void ShowRating(IReadOnlyList<string> sidecars, SidecarRating? rating) {
        _ratingSidecars = sidecars;
        _ratingInPhoto = rating?.InPhoto == true;
        _colorLabel = rating?.ColorLabel ?? 0;
        Rank = rating?.Rank ?? 0;

        // A label an XMP spells its own way ("Client approved") maps to no
        // swatch, so say it in words instead of dropping it on the floor.
        CustomColorLabel = _colorLabel == 0 && !string.IsNullOrEmpty(rating?.ColorLabelName)
            ? rating.ColorLabelName
            : "";

        foreach (var choice in ColorLabelChoices) {
            choice.IsSelected = choice.Index == _colorLabel;
        }

        Raise(nameof(HasRating));
        Raise(nameof(IsRatingUnsaved));
        Raise(nameof(RatingTip));
        SetRankCommand.RaiseCanExecuteChanged();
        SetColorLabelCommand.RaiseCanExecuteChanged();
        CopyGuidCommand.RaiseCanExecuteChanged();
    }

    private static string? DescribeMeta(UnityMetaInfo? meta) {
        if (meta is null) {
            return null;
        }

        var parts = new List<string>();
        if (meta.IsFolderAsset) {
            parts.Add("folder asset");
        }
        if (!string.IsNullOrEmpty(meta.Importer)) {
            parts.Add(meta.Importer!);
        }

        return parts.Count > 0 ? string.Join(SummaryText.Gap, parts) : null;
    }

    private void SetRating(RatingField field, object? parameter, int current) {
        if (RatingRequested is not { } write || _primary is null || !TryReadIndex(parameter, out int clicked)) {
            return;
        }
        // The stars on show are still the previous file's: its sidecar is
        // being read. "current" would be theirs, and a click meant as "set
        // three" could clear this file's rating instead.
        if (!IsCompanionBlockFor(_primary)) {
            return;
        }

        // Whether the click sets or clears is the host's call: clicking
        // what is already set clears it, but "already set" is a question
        // about every file the click is for, and only the host knows how
        // many that is. The pane hands over what it shows and lets go.
        var request = new RatingRequestedEventArgs(_primary, field, clicked, current);
        try {
            write(this, request);
            CompanionStatus = "";
        } catch (Exception ex) {
            // Includes the deliberate refusals: a sidecar that vanished
            // underneath us, or an XMP packet we won't add a property to.
            CompanionStatus = ex.Message;

            return;
        }

        if (request.Rating is null) {
            // Declined, or there was nowhere to write. Either is an answer
            // and not an error, and the row is unchanged.
            return;
        }

        // The write went through the host, which updates the row in the
        // listing; that comes back here as a new primary and re-reads the
        // sidecar. Showing the value we were handed keeps the stars from
        // lagging a frame behind the click in the meantime.
        _ratingTarget = null;
        ShowRating(_ratingSidecars.Count > 0 ? _ratingSidecars : new[] { "" }, request.Rating);
        NoteRatingShown(request.Entry.FullPath);
    }


    private static bool TryReadIndex(object? parameter, out int index) {
        index = 0;

        return parameter switch {
            int i => Set(i, out index),
            string s when int.TryParse(s, out int parsed) => Set(parsed, out index),
            _ => false,
        };

        static bool Set(int value, out int index) {
            index = value;

            return value is > 0 and <= 5;
        }
    }

    private void CopyGuid() {
        if (string.IsNullOrEmpty(_unityGuid) || _primary is null || !IsCompanionBlockFor(_primary)) {
            return;
        }
        try {
            System.Windows.Clipboard.SetText(_unityGuid);
            CompanionStatus = "GUID copied";
        } catch (Exception ex) {
            // The clipboard is a shared, lockable OS resource — another app
            // holding it is not a bug in ours.
            CompanionStatus = string.Format(Strings.StatusClipboardBusy, ex.Message);
        }
    }

    private bool IsCompanionBlockFor(FileSystemEntry entry) {
        return string.Equals(_companionsOf, entry.FullPath, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// The stars and the swatch now on show are <paramref name="path"/>'s.
    /// The same file with another rating than a moment ago is
    /// <see cref="RatingChanged"/>; another file is only remembered.
    /// </summary>
    private void NoteRatingShown(string path) {
        bool changed = string.Equals(_ratedFile, path, StringComparison.OrdinalIgnoreCase)
            && (_ratedRank != _rank || _ratedColor != _colorLabel);
        _ratedFile = path;
        _ratedRank = _rank;
        _ratedColor = _colorLabel;
        if (changed) {
            RatingChanged?.Invoke(this, EventArgs.Empty);
        }
    }

    private void ClearCompanionInfo() {
        _companionsOf = null;
        UnityGuid = null;
        UnityDetail = null;
        CompanionStatus = "";
        _ratingTarget = null;
        ShowRating(Array.Empty<string>(), null);
    }


    // --- Footer summary -----------------------------------------------

    /// <summary>
    /// The name to describe a folder by when it is not its own - a chosen
    /// bookmark's; null for the folder's. Asked with the census.
    /// </summary>
    public Func<string, string?>? FolderLabel { get; set; }

    /// <summary>What <see cref="FolderLabel"/> answers changed: the folder on show takes the new name, nothing is counted again.</summary>
    public void RefreshFolderLabel() {
        if (Kind == PreviewKind.Folder && _censusFolder is { } folder) {
            FolderTitle = CensusTitle(folder);
        }
    }

    private string CensusTitle(string folder) {
        if (FolderLabel?.Invoke(folder) is { } label) {
            return label;
        }

        string name = Path.GetFileName(folder.TrimEnd(Path.DirectorySeparatorChar));

        return name.Length == 0 ? folder : name;
    }

    private async Task ShowFolderCensusAsync(string folder, CancellationToken ct) {
        var volume = await DescribeVolumeAsync(folder, ct);
        ct.ThrowIfCancellationRequested();
        _censusFolder = folder;
        FolderTitle = CensusTitle(folder);
        // Blank rather than "counting": the spinner below says that, and
        // the numbers themselves start arriving within the first fraction
        // of a second, growing until the walk is done.
        FolderHeadline = "";
        FolderNote = "";
        ClearCensusRows();
        SetVolume(volume);
        Kind = PreviewKind.Folder;
        // A subfolder selected and then nothing: the kind is the same, the switches are not.
        Raise(nameof(ShowsHelperSwitches));
        // A drive's root: its block says how full it is, and the pane shows
        // nothing else - a census there walked the whole disk, anew on every
        // arrow over the drives.
        if (_volume is not null) {
            IsCensusLoading = false;

            return;
        }
        IsCensusLoading = true;

        // Built here, on the UI thread, so Progress<T> captures this
        // dispatcher and marshals the walk's reports back to it by itself.
        var progress = new Progress<FolderProgress>(p => {
            // A report posted before the walk was superseded can still be
            // waiting in the queue; it must not write the old folder's
            // numbers over the new one's.
            if (ct.IsCancellationRequested || !IsCensusLoading) {
                return;
            }
            FolderHeadline = FormatHeadline(p.Files, p.Folders, p.TotalSize);
        });

        FolderStats stats;
        try {
            var fs = ServiceLocator.Get<IFileSystem>();
            stats = await Task.Run(() => FolderStatistics.Collect(fs, folder, progress: progress, ct: ct), ct);
        } catch (OperationCanceledException) {
            // Superseded by a newer selection, which owns the spinner now —
            // clearing it here would blink the pane between the two.
            return;
        } catch {
            stats = FolderStats.Empty;
        }

        if (ct.IsCancellationRequested) {
            return;
        }

        ShowCensus(stats, FormatHeadline(stats.Files, stats.Folders, stats.TotalSize), folder, typesFilter: true);
    }


    /// <summary>
    /// The search's rows came or went with nothing selected: the summary of
    /// them is counted again in place, or the pane goes back to the folder.
    /// </summary>
    public void RefreshResults() {
        if (!_isVisible || _primary is not null) {
            return;
        }
        if (_showingResults && ResultsRoot?.Invoke() is { } root) {
            ShowResultsCensus(root);

            return;
        }
        if (_showingResults || ResultsRoot?.Invoke() is not null) {
            SchedulePreviewUpdate();
        }
    }

    /// <summary>The census of the search's results (<see cref="ResultsCensus"/>): in memory, at most a few thousand rows.</summary>
    private void ShowResultsCensus(string root) {
        var stats = ResultsCensus.Of(Listing?.Invoke() ?? Array.Empty<FileSystemEntry>(), root);
        _censusFolder = null;
        _showingResults = true;
        FolderTitle = string.Format(Strings.PreviewResultsTitle, CensusTitle(root));
        FolderEmptyText = Strings.PreviewResultsEmpty;
        FolderNote = "";
        ClearCensusRows();
        SetVolume(null);
        Kind = PreviewKind.Folder;
        Raise(nameof(ShowsHelperSwitches));
        ShowCensus(stats, FormatHeadline(stats.Files, stats.Folders, stats.TotalSize), root, typesFilter: false);
    }

    // --- A folder by what it holds (FolderInside) ------------------------

    /// <summary>True while the pane shows a selected folder's inside under the folder's head (decision 2026-11-27).</summary>
    public bool IsInsideShown {
        get => _insideShown;
        private set {
            if (SetField(ref _insideShown, value)) {
                Raise(nameof(FooterShown));
            }
        }
    }

    /// <summary>The footer, unless the folder's head says it all: name, count, weight, time.</summary>
    public bool FooterShown => ShowFooter && !_insideShown;

    /// <summary>The folder whose inside is shown: its icon in the head.</summary>
    public string? InsideFolderPath {
        get => _insideFolderPath;
        private set => SetField(ref _insideFolderPath, value);
    }

    public string InsideTitle {
        get => _insideTitle;
        private set => SetField(ref _insideTitle, NameShown.Of(value));
    }

    /// <summary>"36 files - 214 MB".</summary>
    public string InsideHeadline {
        get => _insideHeadline;
        private set => SetField(ref _insideHeadline, value);
    }

    public string InsideDate {
        get => _insideDate;
        private set => SetField(ref _insideDate, value);
    }

    /// <summary>The tiles wait for the ratings their best are chosen by.</summary>
    public bool IsInsideLoading {
        get => _isInsideLoading;
        private set => SetField(ref _isInsideLoading, value);
    }

    /// <summary>Every tile, in name order: shown when all of them fit (<see cref="InsideTiles.Lay"/>).</summary>
    public IReadOnlyList<string> InsideTilesAll { get; private set; } = Array.Empty<string>();

    /// <summary>The best rated, for when they do not all fit; "..." follows them.</summary>
    public IReadOnlyList<string> InsideTilesBest { get; private set; } = Array.Empty<string>();

    /// <summary>What "..." says under the mouse: how many of how many are shown.</summary>
    public string InsideMoreHint {
        get => _insideMoreHint;
        private set => SetField(ref _insideMoreHint, value);
    }

    /// <summary>A tile clicked: into the folder, with its file under the caret.</summary>
    public void ChooseInsideTile(string path) {
        RevealRequested?.Invoke(this, path);
    }

    /// <summary>
    /// The folder's first level, companions folded into their files, and
    /// what it amounts to; null for the census - a drive's root, a folder on
    /// a device, one that cannot be read.
    /// </summary>
    private static async Task<FolderInside?> ReadInsideAsync(string folder, CancellationToken ct) {
        if (Containers.Inside(folder) || ServiceLocator.Get<IVolumeInfoProvider>().IsVolumeRoot(folder)) {
            return null;
        }

        try {
            var inside = await Task.Run(() => {
                var children = ServiceLocator.Get<IFileSystem>().Enumerate(folder, ct: ct);
                if (ServiceLocator.TryGet<CompanionResolver>() is { } companions) {
                    children = companions.Collapse(children);
                }

                return FolderInside.Of(children);
            }, ct);

            return inside.Kind == FolderInsideKind.None ? null : inside;
        } catch (OperationCanceledException) {
            return null;
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            return null;
        }
    }

    private void ShowInsideHead(string folder, FolderInside inside) {
        InsideFolderPath = folder;
        InsideTitle = CensusTitle(folder);
        long size = inside.Files.Sum(f => f.Size ?? 0);
        InsideHeadline = inside.Files.Count == 1
            ? string.Format(Strings.PreviewInsideHeadlineOne, SizeFormatter.Format(size))
            : string.Format(inside.Kind == FolderInsideKind.Fonts ? Strings.PreviewFontsHeadline : Strings.PreviewInsideHeadline,
                inside.Files.Count, SizeFormatter.Format(size));
        InsideDate = _primary is { } shown ? TimeFormat.FromUtc(shown.ModifiedUtc) : "";
        IsInsideShown = true;
    }

    /// <summary>The folder's sounds as a stack, the way selected ones are (<see cref="SetSounds"/>); null takes a stack of a folder's away.</summary>
    private void StackInsideSounds(IReadOnlyList<FileSystemEntry>? sounds) {
        if (sounds is null) {
            if (_insideSounds) {
                _insideSounds = false;
                SetSounds(null);
            }

            return;
        }

        _insideSounds = false;
        SetSounds(sounds);
        _insideSounds = true;
    }

    /// <summary>Nothing of a folder's inside on show: its head, its sounds and its tiles go.</summary>
    private void ResetInside() {
        StackInsideSounds(null);
        IsInsideShown = false;
        IsInsideLoading = false;
        if (InsideTilesAll.Count > 0 || InsideTilesBest.Count > 0) {
            InsideTilesAll = Array.Empty<string>();
            InsideTilesBest = Array.Empty<string>();
            Raise(nameof(InsideTilesAll));
            Raise(nameof(InsideTilesBest));
        }
    }

    /// <summary>
    /// A folder of pictures, clips or models as tiles. When there are more
    /// than the best places, the best are chosen by their stars, read on the
    /// pool first; the tiles come up once, with them (no reshuffle).
    /// </summary>
    private async Task ShowInsideTilesAsync(string folder, FolderInside inside, CancellationToken ct) {
        StackInsideSounds(null);
        ShowInsideHead(folder, inside);
        Kind = PreviewKind.Tiles;
        var files = inside.Files;
        var best = files;
        if (files.Count >= FolderInside.BestSlots) {
            // Not the last folder's tiles under the spinner.
            InsideTilesAll = Array.Empty<string>();
            InsideTilesBest = Array.Empty<string>();
            Raise(nameof(InsideTilesAll));
            Raise(nameof(InsideTilesBest));
            IsInsideLoading = true;
            var metadata = _companionMetadata;
            try {
                var ranks = await Task.Run(() => files.Take(FolderInside.MaxRated).Select(f => {
                    ct.ThrowIfCancellationRequested();

                    return metadata?.ReadRatingFor(f)?.Rank;
                }).ToArray(), ct);
                best = FolderInside.Best(files, ranks);
            } catch (OperationCanceledException) {
                return;
            }
            if (ct.IsCancellationRequested) {
                return;
            }
            IsInsideLoading = false;
        }

        InsideMoreHint = string.Format(Strings.PreviewInsideMore, best.Count, files.Count);
        InsideTilesAll = files.Select(f => f.FullPath).ToArray();
        InsideTilesBest = best.Select(f => f.FullPath).ToArray();
        Raise(nameof(InsideTilesAll));
        Raise(nameof(InsideTilesBest));
    }


    private void ClearCensusRows() {
        FolderTypes.Clear();
        FolderSubfolders.Clear();
        FolderSubfoldersMore = "";
    }

    /// <summary>The census's final numbers - a folder's on disk or a zip's (<see cref="ShowZipCensusAsync"/>).</summary>
    /// <param name="root">The place counted: what a line's click is about.</param>
    /// <param name="typesFilter">A click on a type filters the list by it.</param>
    private void ShowCensus(FolderStats stats, string headline, string root, bool typesFilter) {
        // Cleared before the final numbers land, so a late progress report
        // finds the walk finished and stands aside.
        IsCensusLoading = false;

        FolderHeadline = headline;
        // The only thing that stops a default walk now is the depth guard,
        // and that means a reparse-point loop rather than a big folder.
        FolderNote = stats.Truncated ? Strings.PreviewFolderTruncated : "";

        // Bars are relative to the biggest bucket, not to the total: with a
        // long tail every bar would otherwise be a hairline.
        long biggestType = stats.Types.Count > 0 ? Math.Max(1, stats.Types[0].Size) : 1;
        foreach (var type in stats.Types) {
            bool filters = typesFilter && type.Extension != FolderStatistics.NoExtension;
            FolderTypes.Add(new CensusRow(
                type.Extension,
                string.Format(Strings.PreviewFolderTypeCount, type.Count),
                SizeFormatter.Format(type.Size),
                (double)type.Size / biggestType,
                filters ? new RelayCommand(_ => CensusTypeChosen?.Invoke(root, type.Extension)) : null));
        }

        long biggestFolder = stats.Subfolders.Count > 0 ? Math.Max(1, stats.Subfolders[0].Size) : 1;
        foreach (var folder in stats.Subfolders) {
            FolderSubfolders.Add(new CensusRow(
                NameShown.Of(folder.Name),
                string.Format(Strings.PreviewFolderTypeCount, folder.Files),
                SizeFormatter.Format(folder.Size),
                (double)folder.Size / biggestFolder,
                new RelayCommand(_ => CensusFolderChosen?.Invoke(Path.Combine(root, folder.Name)))));
        }
        FolderSubfoldersMore = stats.SubfoldersLeftOut > 0 ? string.Format(Strings.PreviewArchiveMore, stats.SubfoldersLeftOut) : "";
    }


    private static string FormatHeadline(int files, int folders, long totalSize) {
        return string.Format(
            Strings.PreviewFolderHeadline,
            files,
            folders,
            SizeFormatter.Format(totalSize));
    }


    /// <summary>
    /// The volume behind a folder, but only when the folder <em>is</em> the
    /// volume. A drive's capacity above the census of C:\Users would be
    /// answering about the disk while showing numbers about a folder.
    /// Whether it is one is a comparison of strings and stays on this
    /// thread - an ordinary folder waits for nothing; what the volume is
    /// asks the drive (an empty DVD, a dropped network letter: seconds) and
    /// is asked on the pool (audit 2026-11-18, P5).
    /// </summary>
    private static Task<VolumeInfo?> DescribeVolumeAsync(string folder, CancellationToken ct) {
        var volumes = ServiceLocator.Get<IVolumeInfoProvider>();
        if (!volumes.IsVolumeRoot(folder)) {
            return Task.FromResult<VolumeInfo?>(null);
        }

        return Task.Run(() => volumes.Describe(folder), ct);
    }

    private void SetVolume(VolumeInfo? volume) {
        if (_volume == volume) {
            return;
        }

        _volume = volume;
        Raise(nameof(HasVolume));
        Raise(nameof(VolumeLabel));
        Raise(nameof(VolumeDetail));
        Raise(nameof(VolumeUsage));
        Raise(nameof(VolumeFree));
        Raise(nameof(VolumeUsedPercent));
        Raise(nameof(VolumeBarColor));
    }

    private static string DescribeKind(VolumeKind kind) {
        return kind switch {
            VolumeKind.Fixed => Strings.VolumeKindFixed,
            VolumeKind.Removable => Strings.VolumeKindRemovable,
            VolumeKind.Network => Strings.VolumeKindNetwork,
            VolumeKind.Optical => Strings.VolumeKindOptical,
            VolumeKind.Ram => Strings.VolumeKindRam,
            _ => Strings.VolumeKindUnknown,
        };
    }


    /// <summary>What one read of an archive came back with.</summary>
    /// <param name="Hidden">Entries past <see cref="ArchiveRowLimit"/>.</param>
    private sealed record ArchiveListing(
        IReadOnlyList<ArchiveEntryRow> Rows, int Files, int Folders, int Hidden);


    /// <summary>A zip's directory, and the length and time of the file it was read from.</summary>
    private sealed record ZipSnapshot(string Path, long Length, DateTime Modified, ZipCatalog Catalog);


    private void ScheduleSummaryUpdate() {
        _summaryCts?.Cancel();
        _summaryCts = new CancellationTokenSource();
        UpdateSummaryAsync(_summaryCts.Token).Forget(Log.Current, "UpdateSummary");
    }

    /// <summary>
    /// Between two photographs the picture on screen is still the previous
    /// file's (<see cref="UpdatePreviewAsync"/>), and the footer stays with
    /// it: the name, the size and the EXIF change once, together with the
    /// picture, instead of the EXIF going and coming back under it. The
    /// load's end schedules the summary again, whatever it ended on.
    ///
    /// <para>
    /// Only while the footer is about that picture: coming from several
    /// files selected, it said "3 selected" and would go on saying it under
    /// the next photograph until it decoded.
    /// </para>
    /// </summary>
    private bool FooterWaitsForPicture(FileSystemEntry selected) {
        return _image is not null && _pictureOf is { } shown
            && string.Equals(_summaryOf, shown, StringComparison.OrdinalIgnoreCase)
            && !string.Equals(shown, selected.FullPath, StringComparison.OrdinalIgnoreCase)
            && PreviewRouter.Route(selected.FullPath) is PreviewRoute.Image;
    }

    /// <summary>A row's name in the footer: its path from the folder searched among results (<see cref="ResultsRoot"/>), its name elsewhere.</summary>
    private string ShownName(FileSystemEntry entry) {
        return ResultsRoot?.Invoke() is { } root ? ResultPath.Relative(root, entry.FullPath) : entry.Name;
    }

    private void ShowMediaRows(MediaInfo? media) {
        MediaRows = media is null ? Array.Empty<MediaRow>() : Preview.MediaRows.For(media);
        MediaSubtitles = media is null ? "" : Preview.MediaRows.Subtitles(media);
    }

    private async Task UpdateSummaryAsync(CancellationToken ct) {
        if (!_isVisible) {
            Summary = "";
            SummaryNote = "";
            _summaryOf = null;
            ShowMediaRows(null);

            return;
        }

        // 1. Single file selected — its details, plus EXIF if the metadata
        //    reader had something to say about it. EXIF still kept with
        //    another file's picture is not this file's (a footer not held
        //    for it, see FooterWaitsForPicture) - the load's end brings its own.
        if (_selection.Count == 1 && _selection[0].Kind == EntryKind.File) {
            if (!FooterWaitsForPicture(_selection[0])) {
                bool othersFacts = _pictureFactsStale
                    && !string.Equals(_pictureOf, _selection[0].FullPath, StringComparison.OrdinalIgnoreCase);
                var media = _mediaOf is { } of
                    && (string.Equals(of, _selection[0].FullPath, StringComparison.OrdinalIgnoreCase)
                        || string.Equals(of, _linkTarget, StringComparison.OrdinalIgnoreCase))
                    ? _media
                    : null;
                Summary = SummaryText.ForFile(_selection[0], othersFacts ? null : _imageMetadata, media, ShownName(_selection[0]));
                SummaryNote = CompanionLabel.For(_selection[0].Name, _selection[0].Companions);
                _summaryOf = _selection[0].FullPath;
                ShowMediaRows(media);
            }

            return;
        }

        SummaryNote = "";
        _summaryOf = null;
        ShowMediaRows(null);

        // 2. Single folder selected. Counts and sizes are the census
        //    panel's job now (it walks the tree once); repeating them here
        //    meant walking it twice and printing the same numbers twice.
        if (_selection.Count == 1 && _selection[0].Kind == EntryKind.Directory) {
            Summary = SummaryText.ForFolder(_selection[0], ShownName(_selection[0]));

            return;
        }

        // 3. Multiple items selected. No census panel for a mixed
        //    selection, so the aggregate stays here.
        if (_selection.Count > 1) {
            // Inside an archive the walk has nothing to walk: the rows are
            // the whole listing there, so they are added up as they stand.
            // Folders inside contribute nothing - the shell reports no size
            // for them, and guessing one would be worse than leaving it out.
            bool hasFolders = _selection.Any(en => en.Kind == EntryKind.Directory);
            if (Containers.Inside(_selection[0].FullPath)) {
                var files = _selection.Where(en => en.Kind == EntryKind.File).ToList();
                Summary = SummaryText.ForSelection(
                    _selection.Count, [], hasFolders, files.Count, files.Sum(en => en.Size ?? 0), null, 0);

                return;
            }

            Summary = string.Format(Strings.SummarySelectedCounting, _selection.Count);
            // Sidecars folded into a row are files the selection carries:
            // copied, moved and deleted with it, so counted and weighed too.
            var companions = _selection.SelectMany(en => en.Companions ?? []).ToArray();
            var paths = _selection.Select(en => en.FullPath).Concat(companions).ToArray();
            // Pictures among the selection: what they have in common goes
            // under the count. Read on the same worker, after the sizes,
            // so a selection of two thousand RAW files still gets its
            // byte count while the headers are being read.
            var pictures = _selection
                .Where(en => en.Kind == EntryKind.File && ImageFormats.IsImage(en.Name))
                .Select(en => en.FullPath)
                .ToArray();
            var (count, size, shots, read) = await Task.Run(() => {
                var totals = SummaryText.CountAndSum(paths, ct);
                var (summary, opened) = SummariseShots(pictures, ct);

                return (totals.Count, totals.Size, summary, opened);
            }, ct);
            if (ct.IsCancellationRequested) {
                return;
            }
            Summary = SummaryText.ForSelection(_selection.Count, companions, hasFolders, count, size, shots, read);

            return;
        }

        // 4. Nothing selected — the census panel above describes the folder
        //    we are standing in, so the footer only names it.
        Summary = string.IsNullOrEmpty(_currentFolderPath)
            ? ""
            : SummaryText.ForCurrentFolder(_currentFolderPath!, _currentFolderName);
    }

    /// <summary>
    /// Opens the first <see cref="ShotSummarySample"/> pictures for their
    /// EXIF and folds them into one summary. Null when there are no
    /// pictures, or nothing to read them with. A file the reader cannot
    /// make sense of simply does not take part.
    /// </summary>
    private (ShotSummary? Summary, int Read) SummariseShots(string[] pictures, CancellationToken ct) {
        if (pictures.Length == 0 || _metadataReader is null) {
            return (null, 0);
        }

        var shots = new List<ImageMetadata>();
        int read = 0;
        foreach (string path in pictures.Take(ShotSummarySample)) {
            if (ct.IsCancellationRequested) {
                break;
            }
            read++;
            try {
                if (_metadataReader.Read(path) is { } meta) {
                    shots.Add(meta);
                }
            } catch {
                // Unreadable or not a picture after all: no vote.
            }
        }

        var summary = ShotSummary.Aggregate(shots);

        return (summary with { Shots = pictures.Length }, read);
    }
}
