using System.Windows;
using System.Windows.Controls;
using System.Windows.Documents;
using System.Windows.Media;
using Wander.Core.Preview;

namespace Wander.App.Controls;

/// <summary>
/// A sample line of a font set into a <see cref="TextBlock"/> from its
/// pieces (<see cref="FontText.Runs"/>): the font's own characters in the
/// block's font, a box for each it lacks in the interface's font and dimmed
/// (<see cref="MissingBrushProperty"/>) - no glyph of another font passes
/// for the font's. Inlines are no binding target, hence the attached property.
/// </summary>
public static class FontRunsText {
    public static readonly DependencyProperty RunsProperty = DependencyProperty.RegisterAttached(
        "Runs", typeof(IReadOnlyList<FontRun>), typeof(FontRunsText), new PropertyMetadata(null, OnChanged));

    public static readonly DependencyProperty MissingBrushProperty = DependencyProperty.RegisterAttached(
        "MissingBrush", typeof(Brush), typeof(FontRunsText), new PropertyMetadata(null, OnChanged));


    public static IReadOnlyList<FontRun>? GetRuns(DependencyObject d) {
        return (IReadOnlyList<FontRun>?)d.GetValue(RunsProperty);
    }

    public static void SetRuns(DependencyObject d, IReadOnlyList<FontRun>? value) {
        d.SetValue(RunsProperty, value);
    }

    public static Brush? GetMissingBrush(DependencyObject d) {
        return (Brush?)d.GetValue(MissingBrushProperty);
    }

    public static void SetMissingBrush(DependencyObject d, Brush? value) {
        d.SetValue(MissingBrushProperty, value);
    }


    private static void OnChanged(DependencyObject d, DependencyPropertyChangedEventArgs e) {
        if (d is not TextBlock block) {
            return;
        }

        block.Inlines.Clear();
        var brush = GetMissingBrush(block);
        foreach (var piece in GetRuns(block) ?? []) {
            var run = new Run(piece.Text);
            if (piece.Missing) {
                run.FontFamily = SystemFonts.MessageFontFamily;
                run.FontStyle = FontStyles.Normal;
                run.FontWeight = FontWeights.Normal;
                run.FontStretch = FontStretches.Normal;
                if (brush is not null) {
                    run.Foreground = brush;
                }
            }
            block.Inlines.Add(run);
        }
    }
}
