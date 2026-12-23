using System.Globalization;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using Wander.App.Preview;
using Wander.App.Util;
using Wander.Core.Sfz;

namespace Wander.App.Controls;

/// <summary>
/// The keys of an SFZ instrument (docs/prototypes/sfz/, variant A): the
/// layer strip - its regions by key and velocity - over the octaves the
/// instrument touches; keys it covers in blue, key switches in violet, a
/// sample's own note with a dot, a missing sample's notes with a red bar
/// under them. A click and a drag play (<see cref="NoteDown"/>,
/// <see cref="NoteUp"/>); which key and how loud is
/// <see cref="SfzKeyboard.HitTest"/>'s, what sounds - the pane's.
/// </summary>
public sealed class SfzKeyboardView : FrameworkElement {
    private const double StripHeight = 14;
    private const double Gap = 6;
    private const double KeysHeight = 60;
    private static readonly Typeface _face = new("Segoe UI");

    public static readonly DependencyProperty CardProperty = Register(nameof(Card), typeof(SfzCard));
    public static readonly DependencyProperty ActiveSwitchProperty = Register(nameof(ActiveSwitch), typeof(int?));
    public static readonly DependencyProperty DownNoteProperty = Register(nameof(DownNote), typeof(int?));
    public static readonly DependencyProperty SoundingProperty = Register(nameof(Sounding), typeof(IReadOnlyList<SfzRegion>));

    private IReadOnlyList<SfzKey> _keys = Array.Empty<SfzKey>();
    private (int Lo, int Hi) _laidFor = (-1, -1);
    private int? _held;


    public SfzKeyboardView() {
        Height = StripHeight + Gap + KeysHeight;
        Loaded += (_, _) => {
            InterfaceTheme.Changed -= InvalidateVisual;
            InterfaceTheme.Changed += InvalidateVisual;
        };
        Unloaded += (_, _) => InterfaceTheme.Changed -= InvalidateVisual;
    }


    /// <summary>A key is pressed, or the drag reached another: its note and velocity.</summary>
    public event Action<int, int>? NoteDown;

    /// <summary>The key held is let go - the button up, the drag off the keys, the capture lost.</summary>
    public event Action? NoteUp;

    public SfzCard? Card { get => (SfzCard?)GetValue(CardProperty); set => SetValue(CardProperty, value); }

    public int? ActiveSwitch { get => (int?)GetValue(ActiveSwitchProperty); set => SetValue(ActiveSwitchProperty, value); }

    /// <summary>The key down, painted as pressed.</summary>
    public int? DownNote { get => (int?)GetValue(DownNoteProperty); set => SetValue(DownNoteProperty, value); }

    /// <summary>The regions the note down sounds, painted in the strip.</summary>
    public IReadOnlyList<SfzRegion>? Sounding { get => (IReadOnlyList<SfzRegion>?)GetValue(SoundingProperty); set => SetValue(SoundingProperty, value); }


    protected override void OnRender(DrawingContext dc) {
        if (Card is not { } card || ActualWidth < 1) {
            return;
        }
        var keys = Keys(card);
        double w = ActualWidth;
        double keysTop = StripHeight + Gap;
        var inst = card.Instrument;
        int? sw = ActiveSwitch;
        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        double white = keys.Count == 0 ? 0 : w * keys.First(k => !k.Black).Width;

        // The layer strip: each live region at its keys, its velocities from the bottom up.
        dc.DrawRectangle(Paint("SfzLayerStrip"), null, new Rect(0, 0, w, StripHeight));
        var soft = ((SolidColorBrush)Paint("SfzLayerSoft")).Color;
        var loud = ((SolidColorBrush)Paint("SfzLayerLoud")).Color;
        var sounding = Sounding ?? Array.Empty<SfzRegion>();
        var missingPen = new Pen(Paint("SfzMissing"), 1) { DashStyle = DashStyles.Dash };
        // Each region framed in the strip's own colour, as the mockup: neighbours stay apart.
        var apart = new Pen(Paint("SfzLayerStrip"), 1);
        foreach (var r in SfzKeyboard.Live(inst, sw)) {
            if (Extent(keys, r.LoKey, r.HiKey) is not { } x) {
                continue;
            }
            double top = (127 - r.HiVel) / 127.0 * StripHeight;
            double height = (r.HiVel - r.LoVel + 1) / 127.0 * StripHeight;
            var box = new Rect(x.Left * w, top, Math.Max(1, x.Width * w), Math.Max(1, height));
            bool missing = r.Sample is not null && !r.SampleExists;
            Brush fill = sounding.Contains(r) ? Paint("SfzKeyDown")
                : missing ? Paint("SfzLayerMissing")
                : new SolidColorBrush(Blend(soft, loud, (r.LoVel + r.HiVel) / 254.0));
            dc.DrawRectangle(fill, missing ? missingPen : apart, box);
        }

        var line = new Pen(Paint("SfzKeyLine"), 1);
        var blackEdge = new Pen(Paint("SfzKeyBlack"), 1);
        foreach (bool blacks in new[] { false, true }) {
            foreach (var k in keys.Where(k => k.Black == blacks)) {
                double h = k.Black ? KeysHeight * SfzKeyboard.BlackShare : KeysHeight;
                var box = new Rect(k.Left * w + 0.5, keysTop + 0.5, Math.Max(1, k.Width * w - 1), h - 1);
                bool isSwitch = card.Switches.Contains(k.Note);
                string fill = k.Note == DownNote ? "SfzKeyDown"
                    : isSwitch ? (k.Black ? "SfzKeySwitchBlack" : "SfzKeySwitch")
                    : SfzKeyboard.Covered(inst, k.Note, sw) ? (k.Black ? "SfzKeyCoveredBlack" : "SfzKeyCovered")
                    : k.Black ? "SfzKeyBlack" : "SfzKeyWhite";
                dc.DrawRectangle(Paint(fill), k.Black ? blackEdge : line, box);

                bool dot = isSwitch ? k.Note == sw : SfzKeyboard.IsCenter(inst, k.Note, sw);
                if (dot && white >= 7) {
                    Brush dotPaint = k.Black ? Brushes.White : Paint(isSwitch ? "SfzKeySwitchBlack" : "SfzKeyDot");
                    double cy = box.Bottom - (k.Black ? 5 : 15);
                    dc.DrawEllipse(dotPaint, null, new Point(box.Left + box.Width / 2, cy), 2, 2);
                }
                if (SfzKeyboard.Missing(inst, k.Note, sw)) {
                    dc.DrawRectangle(Paint("SfzMissing"), null, new Rect(box.Left, box.Bottom - 3, box.Width, 3));
                }
                if (!k.Black && k.Note % 12 == 0 && white >= 11) {
                    var text = new FormattedText(SfzNotes.KeyName(k.Note), CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
                        _face, 9, Paint("SfzKeyLabel"), dip);
                    dc.DrawText(text, new Point(box.Left + (box.Width - text.Width) / 2, box.Bottom - 13));
                }
            }
        }
    }


    protected override void OnMouseLeftButtonDown(MouseButtonEventArgs e) {
        base.OnMouseLeftButtonDown(e);
        if (Card is null) {
            return;
        }
        CaptureMouse();
        Track(e.GetPosition(this));
        e.Handled = true;
    }


    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if (IsMouseCaptured) {
            Track(e.GetPosition(this));
        }
    }


    protected override void OnMouseLeftButtonUp(MouseButtonEventArgs e) {
        base.OnMouseLeftButtonUp(e);
        if (IsMouseCaptured) {
            ReleaseMouseCapture();   // LostMouseCapture lets the note go
            e.Handled = true;
        }
    }


    protected override void OnLostMouseCapture(MouseEventArgs e) {
        base.OnLostMouseCapture(e);
        LetGo();
    }


    /// <summary>The pointer at <paramref name="p"/> with the button down: a new key plays, the old one is let go; off the keys - silence.</summary>
    private void Track(Point p) {
        if (Card is not { } card || ActualWidth < 1) {
            return;
        }
        double top = StripHeight + Gap;
        var hit = SfzKeyboard.HitTest(Keys(card), p.X / ActualWidth, (p.Y - top) / KeysHeight);
        if (hit?.Note == _held) {
            return;
        }
        LetGo();
        if (hit is { } h) {
            _held = h.Note;
            NoteDown?.Invoke(h.Note, h.Velocity);
        }
    }


    private void LetGo() {
        if (_held is null) {
            return;
        }
        _held = null;
        NoteUp?.Invoke();
    }


    private IReadOnlyList<SfzKey> Keys(SfzCard card) {
        if (_laidFor != (card.Lo, card.Hi)) {
            _keys = SfzKeyboard.Keys(card.Lo, card.Hi);
            _laidFor = (card.Lo, card.Hi);
        }

        return _keys;
    }


    /// <summary>From the left edge of the first key to the right edge of the last, clipped to the keyboard; null when none is on it.</summary>
    private static (double Left, double Width)? Extent(IReadOnlyList<SfzKey> keys, int lo, int hi) {
        var inside = keys.Where(k => k.Note >= lo && k.Note <= hi).ToList();
        if (inside.Count == 0) {
            return null;
        }
        double left = inside.Min(k => k.Left);
        double right = inside.Max(k => k.Left + k.Width);

        return (left, right - left);
    }


    private Brush Paint(string key) => TryFindResource(key) as Brush ?? Brushes.Transparent;


    private static Color Blend(Color a, Color b, double t) {
        t = Math.Clamp(t, 0, 1);

        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }


    private static DependencyProperty Register(string name, Type type) {
        return DependencyProperty.Register(name, type, typeof(SfzKeyboardView),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    }
}
