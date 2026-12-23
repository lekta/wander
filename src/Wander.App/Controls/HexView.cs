using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Wander.Core.Logging;
using Wander.Core.Preview;

namespace Wander.App.Controls;

/// <summary>
/// A file's bytes: offset, hex, text (docs/prototypes/hex/). Draws only the
/// rows on screen; their bytes come from <see cref="HexWindow"/>, a page
/// at a time, read on the pool and dropped when the file changes - a file
/// of any size scrolls in the memory of a few pages. A row holds 8 to 32
/// bytes, as many as the width takes (<see cref="HexLayout.PerRow"/>).
/// Read-only: a caret and a selection, for the numbers under the bytes
/// and for the clipboard.
/// </summary>
[SuppressMessage("Design", "CA1001",
    Justification = "Open() cancels the reads when the file changes; managed only, nothing to release - and WPF never disposes a control.")]
public sealed class HexView : FrameworkElement {
    private const double RowHeight = 14;
    private const double FontSize = 11;
    private const int WheelRows = 3;
    private static readonly Thickness _pad = new(8, 4, 4, 4);
    private static readonly Typeface _face = new("Consolas");

    public static readonly DependencyProperty SourceProperty =
        DependencyProperty.Register(
            nameof(Source), typeof(HexFile), typeof(HexView),
            new PropertyMetadata(null, (d, _) => ((HexView)d).Open()));

    public static readonly DependencyProperty TextBrushProperty = Brush(nameof(TextBrush));
    public static readonly DependencyProperty DimBrushProperty = Brush(nameof(DimBrush));
    public static readonly DependencyProperty ZeroBrushProperty = Brush(nameof(ZeroBrush));
    public static readonly DependencyProperty PrintableBrushProperty = Brush(nameof(PrintableBrush));
    public static readonly DependencyProperty SelectionBrushProperty = Brush(nameof(SelectionBrush));
    public static readonly DependencyProperty CaretBrushProperty = Brush(nameof(CaretBrush));

    private readonly ScrollBar _bar = new() { Orientation = Orientation.Vertical, SmallChange = 1 };
    private readonly HashSet<long> _loading = [];
    private HexWindow _window = new(0);
    private CancellationTokenSource? _reads;
    private double _charWidth;
    private int _digits = 4;
    private int _perRow = 16;
    private long _top;
    private long _anchor;
    private long _caret;
    private bool _dragging;


    public HexView() {
        Focusable = true;
        FocusVisualStyle = null;
        ClipToBounds = true;
        // The palette's, by reference, so a switch of the theme repaints it.
        SetResourceReference(TextBrushProperty, "TextPrimary");
        SetResourceReference(DimBrushProperty, "TextDim");
        SetResourceReference(ZeroBrushProperty, "HexZero");
        SetResourceReference(PrintableBrushProperty, "HexPrintable");
        SetResourceReference(SelectionBrushProperty, "RowSelected");
        SetResourceReference(CaretBrushProperty, "AccentStroke");
        AddVisualChild(_bar);
        _bar.ValueChanged += (_, e) => {
            long top = (long)Math.Round(e.NewValue);
            if (top != _top) {
                _top = top;
                InvalidateVisual();
            }
        };
    }


    /// <summary>The caret or the selection moved.</summary>
    public event EventHandler? SelectionChanged;

    /// <summary><c>Ctrl+G</c> over the bytes: the pane puts the keyboard in its offset field.</summary>
    public event EventHandler? GoToRequested;

    public HexFile? Source {
        get => (HexFile?)GetValue(SourceProperty);
        set => SetValue(SourceProperty, value);
    }

    public Brush? TextBrush { get => (Brush?)GetValue(TextBrushProperty); set => SetValue(TextBrushProperty, value); }
    public Brush? DimBrush { get => (Brush?)GetValue(DimBrushProperty); set => SetValue(DimBrushProperty, value); }
    public Brush? ZeroBrush { get => (Brush?)GetValue(ZeroBrushProperty); set => SetValue(ZeroBrushProperty, value); }
    public Brush? PrintableBrush { get => (Brush?)GetValue(PrintableBrushProperty); set => SetValue(PrintableBrushProperty, value); }
    public Brush? SelectionBrush { get => (Brush?)GetValue(SelectionBrushProperty); set => SetValue(SelectionBrushProperty, value); }
    public Brush? CaretBrush { get => (Brush?)GetValue(CaretBrushProperty); set => SetValue(CaretBrushProperty, value); }

    public long Caret => _caret;

    public long SelectionStart => Math.Min(_anchor, _caret);

    public long SelectionLength => Source is not { Length: > 0 } ? 0 : Math.Abs(_caret - _anchor) + 1;

    public int OffsetDigits => _digits;

    protected override int VisualChildrenCount => 1;


    protected override Visual GetVisualChild(int index) {
        return _bar;
    }

    /// <summary>The numbers at the start of the selection; bytes not read yet count as zeros.</summary>
    public HexNumbers Numbers() {
        Span<byte> four = stackalloc byte[4];
        four.Clear();
        long at = SelectionStart;
        for (int i = 0; i < 4; i++) {
            if (_window.TryGet(at + i, out byte b)) {
                four[i] = b;
            }
        }

        return HexLayout.Inspect(four);
    }

    /// <summary>
    /// The selected bytes, up to <see cref="HexSource.MaxCopy"/>: from the
    /// pages held, or read off disk when the selection runs past them.
    /// Null when there is nothing to give or the file would not be read.
    /// </summary>
    public byte[]? SelectedBytes() {
        if (Source is not { } file || SelectionLength > HexSource.MaxCopy) {
            return null;
        }

        long start = SelectionStart;
        var bytes = new byte[SelectionLength];
        for (int i = 0; i < bytes.Length; i++) {
            if (!_window.TryGet(start + i, out bytes[i])) {
                try {
                    return HexSource.ReadRange(file.Path, start, bytes.Length);
                } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
                    return null;
                }
            }
        }

        return bytes;
    }

    /// <summary>Puts the caret on <paramref name="offset"/>, three rows from the top; false past the end.</summary>
    public bool GoTo(long offset) {
        if (Source is not { } file || offset < 0 || offset >= file.Length) {
            return false;
        }

        _anchor = _caret = offset;
        ScrollTo(offset / _perRow - 3);
        Moved();

        return true;
    }


    protected override Size MeasureOverride(Size availableSize) {
        _bar.Measure(availableSize);

        return new Size(0, 0);
    }

    protected override Size ArrangeOverride(Size finalSize) {
        double w = _bar.DesiredSize.Width;
        _bar.Arrange(new Rect(Math.Max(0, finalSize.Width - w), 0, w, finalSize.Height));
        Lay(finalSize);

        return finalSize;
    }

    protected override void OnRender(DrawingContext dc) {
        dc.DrawRectangle(Brushes.Transparent, null, new Rect(RenderSize));
        if (Source is null || _charWidth <= 0) {
            return;
        }

        double dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        int visible = VisibleRows();
        long firstByte = _top * _perRow;
        long count = (long)visible * _perRow;
        _window.Use(firstByte, count);
        foreach (long page in _window.Missing(firstByte, count)) {
            Load(page);
        }

        long lo = SelectionStart;
        long hi = Math.Max(_anchor, _caret);
        var row = new byte[_perRow];
        var classes = new HexClass[_perRow];
        long rows = HexLayout.RowCount(_window.Length, _perRow);
        for (int r = 0; r < visible && _top + r < rows; r++) {
            long offset = (_top + r) * _perRow;
            double y = _pad.Top + r * RowHeight;
            int have = 0;
            while (have < _perRow && _window.TryGet(offset + have, out row[have])) {
                classes[have] = HexLayout.Class(row[have]);
                have++;
            }

            // Selection under the text, caret round its byte.
            if (hi >= offset && lo < offset + _perRow) {
                int k1 = (int)Math.Max(0, lo - offset);
                int k2 = (int)Math.Min(_perRow - 1, hi - offset);
                Cell(dc, SelectionBrush, null, y, HexLayout.HexColumn(k1, _digits), HexLayout.HexColumn(k2, _digits) + 2);
                Cell(dc, SelectionBrush, null, y, HexLayout.AsciiColumn(k1, _perRow, _digits), HexLayout.AsciiColumn(k2, _perRow, _digits) + 1);
            }
            if (_caret >= offset && _caret < offset + _perRow) {
                int k = (int)(_caret - offset);
                var pen = new Pen(CaretBrush, 1);
                Cell(dc, null, pen, y, HexLayout.HexColumn(k, _digits), HexLayout.HexColumn(k, _digits) + 2);
                Cell(dc, null, pen, y, HexLayout.AsciiColumn(k, _perRow, _digits), HexLayout.AsciiColumn(k, _perRow, _digits) + 1);
            }

            // A row whose page is still on its way shows its offset alone.
            string line = HexLayout.Row(row.AsSpan(0, have), offset, _perRow, _digits);
            var text = new FormattedText(line, CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _face, FontSize, TextBrush, dip);
            text.SetForegroundBrush(DimBrush, 0, _digits);
            for (int k = 0; k < have; k++) {
                Brush? brush = classes[k] switch {
                    HexClass.Zero => ZeroBrush,
                    HexClass.Printable => PrintableBrush,
                    _ => null,
                };
                if (brush is not null) {
                    text.SetForegroundBrush(brush, HexLayout.HexColumn(k, _digits), 2);
                    text.SetForegroundBrush(brush, HexLayout.AsciiColumn(k, _perRow, _digits), 1);
                }
            }
            dc.DrawText(text, new Point(_pad.Left, y));
        }
    }

    protected override void OnMouseDown(MouseButtonEventArgs e) {
        base.OnMouseDown(e);
        Focus();
        if (e.ChangedButton != MouseButton.Left || ByteAt(e.GetPosition(this), clamp: false) is not { } at) {
            return;
        }

        _caret = at;
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) {
            _anchor = at;
        }
        _dragging = CaptureMouse();
        Moved();
        e.Handled = true;
    }

    protected override void OnMouseMove(MouseEventArgs e) {
        base.OnMouseMove(e);
        if (!_dragging) {
            return;
        }

        var point = e.GetPosition(this);
        if (point.Y < _pad.Top) {
            ScrollTo(_top - 1);
        } else if (point.Y > ActualHeight - _pad.Bottom) {
            ScrollTo(_top + 1);
        }
        if (ByteAt(point, clamp: true) is { } at && at != _caret) {
            _caret = at;
            Moved();
        }
    }

    protected override void OnMouseUp(MouseButtonEventArgs e) {
        base.OnMouseUp(e);
        if (_dragging) {
            _dragging = false;
            ReleaseMouseCapture();
        }
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e) {
        base.OnMouseWheel(e);
        ScrollTo(_top - Math.Sign(e.Delta) * WheelRows);
        e.Handled = true;
    }

    protected override void OnKeyDown(KeyEventArgs e) {
        base.OnKeyDown(e);
        if (Source is not { } file || e.Handled) {
            return;
        }

        bool ctrl = Keyboard.Modifiers.HasFlag(ModifierKeys.Control);
        if (ctrl && e.Key == Key.G) {
            GoToRequested?.Invoke(this, EventArgs.Empty);
            e.Handled = true;

            return;
        }

        long page = (long)Math.Max(1, VisibleRows() - 1) * _perRow;
        long rowStart = _caret - _caret % _perRow;
        long? to = e.Key switch {
            Key.Left => _caret - 1,
            Key.Right => _caret + 1,
            Key.Up => _caret - _perRow,
            Key.Down => _caret + _perRow,
            Key.PageUp => _caret - page,
            Key.PageDown => _caret + page,
            Key.Home => ctrl ? 0 : rowStart,
            Key.End => ctrl ? file.Length - 1 : rowStart + _perRow - 1,
            _ => null,
        };
        if (to is not { } target) {
            return;
        }

        _caret = Math.Clamp(target, 0, Math.Max(0, file.Length - 1));
        if (!Keyboard.Modifiers.HasFlag(ModifierKeys.Shift)) {
            _anchor = _caret;
        }
        Reveal();
        Moved();
        e.Handled = true;
    }


    private static DependencyProperty Brush(string name) {
        return DependencyProperty.Register(
            name, typeof(Brush), typeof(HexView),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));
    }

    /// <summary>A new file: the old one's reads cancelled, its pages dropped, the first page held.</summary>
    private void Open() {
        _reads?.Cancel();
        _reads = null;
        _loading.Clear();
        _top = _anchor = _caret = 0;
        if (_dragging) {
            _dragging = false;
            ReleaseMouseCapture();
        }
        if (Source is { } file) {
            _reads = new CancellationTokenSource();
            _window = new HexWindow(file.Length);
            _window.Put(0, file.Head);
            _digits = HexLayout.OffsetDigits(file.Length);
        } else {
            _window = new HexWindow(0);
        }

        Lay(RenderSize);
        _bar.Value = 0;
        Moved();
    }

    /// <summary>Bytes per row by the width, and the scroll bar to the rows.</summary>
    private void Lay(Size size) {
        if (_charWidth <= 0) {
            var probe = new FormattedText("0", CultureInfo.InvariantCulture, FlowDirection.LeftToRight, _face, FontSize, Brushes.Black,
                VisualTreeHelper.GetDpi(this).PixelsPerDip);
            _charWidth = probe.WidthIncludingTrailingWhitespace;
        }

        double width = size.Width - _pad.Left - _pad.Right - _bar.DesiredSize.Width;
        int perRow = HexLayout.PerRow((int)Math.Floor(width / _charWidth), _digits);
        if (perRow != _perRow) {
            // The caret's row stays where it was on screen.
            long caretRow = _caret / _perRow;
            long onScreen = caretRow - _top;
            _perRow = perRow;
            _top = Math.Max(0, _caret / _perRow - onScreen);
        }

        int visible = VisibleRows(size.Height);
        long rows = HexLayout.RowCount(_window.Length, _perRow);
        _bar.ViewportSize = visible;
        _bar.LargeChange = Math.Max(1, visible - 1);
        _bar.Maximum = Math.Max(0, rows - visible);
        _bar.Visibility = rows > visible ? Visibility.Visible : Visibility.Hidden;
        ScrollTo(_top);
        InvalidateVisual();
    }

    private int VisibleRows(double? height = null) {
        return Math.Max(1, (int)((height ?? ActualHeight) - _pad.Top - _pad.Bottom) / (int)RowHeight);
    }

    private void ScrollTo(long top) {
        long max = (long)_bar.Maximum;
        _top = Math.Clamp(top, 0, Math.Max(0, max));
        _bar.Value = _top;
        InvalidateVisual();
    }

    /// <summary>Scrolls just enough to have the caret's row on screen.</summary>
    private void Reveal() {
        long row = _caret / _perRow;
        int visible = VisibleRows();
        if (row < _top) {
            ScrollTo(row);
        } else if (row >= _top + visible) {
            ScrollTo(row - visible + 1);
        }
    }

    private void Moved() {
        InvalidateVisual();
        SelectionChanged?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>The byte under <paramref name="point"/>; with <paramref name="clamp"/> the nearest one in the file.</summary>
    private long? ByteAt(Point point, bool clamp) {
        if (Source is not { } file || _charWidth <= 0 || file.Length == 0) {
            return null;
        }

        long row = _top + (long)Math.Floor((point.Y - _pad.Top) / RowHeight);
        double column = (point.X - _pad.Left) / _charWidth;
        int? k = HexLayout.ByteAt(column, _perRow, _digits);
        if (k is null && clamp) {
            k = column < HexLayout.HexColumn(0, _digits) ? 0 : _perRow - 1;
        }
        if (k is null) {
            return null;
        }

        long at = row * _perRow + k.Value;
        if (clamp) {
            return Math.Clamp(at, 0, file.Length - 1);
        }

        return row >= 0 && at < file.Length ? at : null;
    }

    private void Cell(DrawingContext dc, Brush? fill, Pen? pen, double y, int from, int to) {
        dc.DrawRectangle(fill, pen, new Rect(_pad.Left + from * _charWidth - 1, y, (to - from) * _charWidth + 2, RowHeight));
    }

    private async void Load(long page) {
        if (Source is not { } file || _reads is not { } reads || !_loading.Add(page)) {
            return;
        }

        try {
            byte[] bytes = await Task.Run(() => HexSource.ReadPage(file.Path, page), reads.Token);
            if (reads.IsCancellationRequested) {
                return;
            }

            _loading.Remove(page);
            // A page asked for on the way past - a dragged scroll bar - is
            // not kept: held as the freshest, it would push out one on screen.
            long first = _top * _perRow;
            if (page < HexWindow.PageOf(first) || page > HexWindow.PageOf(first + (long)VisibleRows() * _perRow)) {
                return;
            }

            _window.Put(page, bytes);
            InvalidateVisual();
            SelectionChanged?.Invoke(this, EventArgs.Empty);
        } catch (OperationCanceledException) {
            // another file, or none
        } catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) {
            // Left in _loading: a page that would not read is not asked for
            // on every frame. The rows show their offsets alone.
            Log.Warn($"Hex: page {page} of {file.Path} not read - {ex.Message}");
        }
    }
}
