using System.Globalization;
using Wander.App.Preview;
using Wander.App.Resources;
using Wander.App.ViewModels;
using Wander.Core.Sfz;

namespace Wander.App.Controllers;

/// <summary>
/// An SFZ instrument in the pane (docs/prototypes/sfz/, variant A): its
/// keys, played through <see cref="SfzVoices"/>, the facts under them, its
/// text a switch away. The keyboard says which key and how loud; which
/// regions sound and the line about them are decided here.
/// </summary>
public sealed partial class PreviewController {
    private SfzCard? _sfz;
    private bool _isSfz;
    private bool _showSfzSource;
    private int? _sfzSwitch;
    private IReadOnlyList<SfzSwitchChip> _sfzChips = Array.Empty<SfzSwitchChip>();
    private int? _sfzDown;
    private IReadOnlyList<SfzRegion> _sfzSounding = Array.Empty<SfzRegion>();
    private int _sfzHandle;
    private string _sfzNote = "";
    private string _sfzStatus = "";
    private bool _sfzStatusMissing;
    private string _sfzDetail = "";


    /// <summary>The instrument on screen (<see cref="PreviewKind.Instrument"/>); null for anything else.</summary>
    public SfzCard? Sfz {
        get => _sfz;
        private set => SetField(ref _sfz, value);
    }

    /// <summary>The file on screen is an SFZ instrument - keys or text; it shows the switch between the two.</summary>
    public bool IsSfz {
        get => _isSfz;
        private set => SetField(ref _isSfz, value);
    }

    /// <summary>An instrument is shown as its text rather than its keys; a mode, as <see cref="ShowSvgSource"/> is.</summary>
    public bool ShowSfzSource {
        get => _showSfzSource;
        set {
            if (SetField(ref _showSfzSource, value) && _isSfz) {
                SchedulePreviewUpdate();
            }
        }
    }

    /// <summary>The key switch down: the regions under it play.</summary>
    public int? SfzSwitch {
        get => _sfzSwitch;
        private set {
            if (SetField(ref _sfzSwitch, value)) {
                SfzChips = _sfz?.Chips(value) ?? Array.Empty<SfzSwitchChip>();
            }
        }
    }

    public IReadOnlyList<SfzSwitchChip> SfzChips {
        get => _sfzChips;
        private set {
            if (SetField(ref _sfzChips, value)) {
                Raise(nameof(HasSfzChips));
            }
        }
    }

    public bool HasSfzChips => _sfzChips.Count > 0;

    /// <summary>The key held down, painted pressed.</summary>
    public int? SfzDown {
        get => _sfzDown;
        private set => SetField(ref _sfzDown, value);
    }

    /// <summary>The regions the key held sounds, painted in the layer strip.</summary>
    public IReadOnlyList<SfzRegion> SfzSounding {
        get => _sfzSounding;
        private set => SetField(ref _sfzSounding, value);
    }

    /// <summary>The line under the keys: the note last pressed, bold.</summary>
    public string SfzNote {
        get => _sfzNote;
        private set => SetField(ref _sfzNote, value);
    }

    /// <summary>The line under the keys: its sample, or why nothing sounds.</summary>
    public string SfzStatus {
        get => _sfzStatus;
        private set => SetField(ref _sfzStatus, value);
    }

    /// <summary>The note's sample is not there - the status is red.</summary>
    public bool SfzStatusMissing {
        get => _sfzStatusMissing;
        private set => SetField(ref _sfzStatusMissing, value);
    }

    /// <summary>The line under the keys, dimmed: velocity and transposition.</summary>
    public string SfzDetail {
        get => _sfzDetail;
        private set => SetField(ref _sfzDetail, value);
    }


    /// <summary>A key of the instrument is pressed: a switch goes down, or the regions of the note sound.</summary>
    public void SfzNoteDown(int note, int velocity) {
        if (_sfz is not { } card) {
            return;
        }
        var inst = card.Instrument;
        SfzDown = note;
        SfzNote = SfzNotes.KeyName(note);
        SfzStatusMissing = false;
        if (card.Switches.Contains(note)) {
            SfzSwitch = note;
            SfzSounding = Array.Empty<SfzRegion>();
            string label = inst.Switches.FirstOrDefault(s => s.Key == note).Label ?? "";
            SfzStatus = string.Format(CultureInfo.CurrentCulture, Strings.PreviewSfzSwitch, label).TrimEnd();
            SfzDetail = "";

            return;
        }

        var regions = SfzKeyboard.Pick(inst, note, velocity, _sfzSwitch);
        SfzSounding = regions;
        SfzDetail = string.Format(CultureInfo.CurrentCulture, Strings.PreviewSfzVelocity, velocity);
        var first = regions.FirstOrDefault(r => r.Sample is not null);
        if (first is null) {
            SfzStatus = Strings.PreviewSfzNoSample;

            return;
        }
        if (!first.SampleExists) {
            SfzStatus = string.Format(CultureInfo.CurrentCulture, Strings.PreviewSfzFileMissing, card.Relative(first.Sample!));
            SfzStatusMissing = true;
        } else {
            SfzStatus = card.Relative(first.Sample!);
        }
        int shift = note - first.PitchKeycenter + first.Transpose;
        string pitch = shift == 0 ? Strings.PreviewSfzOwnPitch
            : string.Format(CultureInfo.CurrentCulture, Strings.PreviewSfzTranspose, (shift > 0 ? "+" : "\u2212") + Math.Abs(shift).ToString(CultureInfo.CurrentCulture));
        SfzDetail += "   " + pitch;

        _sfzHandle = SfzVoices.NoteOn(regions, note, SfzKeyboard.Gain(velocity) * _mediaVolume);
    }


    /// <summary>The key held is let go: its voices fade out.</summary>
    public void SfzNoteUp() {
        SfzDown = null;
        SfzSounding = Array.Empty<SfzRegion>();
        if (_sfzHandle != 0) {
            SfzVoices.NoteOff(_sfzHandle);
            _sfzHandle = 0;
        }
    }


    /// <summary>A switch chip under the keys: that switch goes down, nothing sounds.</summary>
    public void PickSfzSwitch(int note) {
        SfzSwitch = note;
    }


    /// <summary>
    /// An instrument: its keys and facts (<see cref="SfzCard"/>), read on the
    /// pool; or its text, with <see cref="ShowSfzSource"/>. Its samples are
    /// decoded ahead behind any note (<see cref="SfzVoices.Preload"/>).
    /// </summary>
    private async Task LoadSfzAsync(string path, CancellationToken ct) {
        IsSfz = true;
        if (_showSfzSource) {
            await LoadTextAsync(path, ct);

            return;
        }

        var card = await Task.Run(() => SfzCard.Read(path), ct);
        if (ct.IsCancellationRequested) {
            return;
        }
        if (card is null) {
            await LoadTextAsync(path, ct);

            return;
        }

        Sfz = card;
        _sfzSwitch = null;
        SfzSwitch = SfzKeyboard.FirstSwitch(card.Instrument);
        SfzChips = card.Chips(_sfzSwitch);
        SfzNote = Strings.PreviewSfzPrompt;
        SfzStatus = "";
        SfzDetail = "";
        SfzStatusMissing = false;
        Kind = PreviewKind.Instrument;
        SfzVoices.Preload(card.Instrument.Regions
            .Where(r => r.Sample is not null && r.SampleExists)
            .Select(r => r.Sample!)
            .Distinct(StringComparer.OrdinalIgnoreCase));
    }


    /// <summary>The instrument leaves the pane: its notes stop, its preloads are dropped.</summary>
    private void ClearSfz() {
        if (_sfz is null) {
            return;
        }
        Sfz = null;
        _sfzHandle = 0;
        SfzDown = null;
        SfzSounding = Array.Empty<SfzRegion>();
        SfzChips = Array.Empty<SfzSwitchChip>();
        SfzVoices.StopAll();
    }
}
