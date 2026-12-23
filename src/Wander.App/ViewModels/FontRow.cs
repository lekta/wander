using System.Windows;
using System.Windows.Media;
using Wander.App.Preview;
using Wander.Core.Preview;

namespace Wander.App.ViewModels;

/// <summary>
/// A row of the preview pane's list of fonts (<see cref="FontStack"/>): a
/// face of a file, named by its family and style once it is read (the
/// file's name until then), and the sample text set in it.
/// </summary>
public sealed class FontRow : ObservableObject {
    private FontFace? _face;
    private IReadOnlyList<FontRun> _runs = Array.Empty<FontRun>();


    public FontRow(string fullPath, string fileName, int face) {
        FullPath = fullPath;
        FileName = fileName;
        FaceIndex = face;
    }


    public string FullPath { get; }

    /// <summary>The file's name: the row's tooltip (a font's file name is how it is looked for).</summary>
    public string FileName { get; }

    /// <summary>Which face of a collection; 0 for a single font.</summary>
    public int FaceIndex { get; }

    /// <summary>The face once read; null before, and for a file WPF does not read.</summary>
    public FontFace? Face {
        get => _face;
        set {
            if (SetField(ref _face, value)) {
                Raise(nameof(Title));
                Raise(nameof(Family));
                Raise(nameof(Style));
                Raise(nameof(Weight));
                Raise(nameof(Stretch));
            }
        }
    }

    /// <summary>Family and style; the file's name while the face is not read.</summary>
    public string Title => _face?.Title ?? FileName;

    /// <summary>The face to set the text in; the interface's until read - the row has no text then.</summary>
    public FontFamily Family => _face?.Family ?? SystemFonts.MessageFontFamily;

    public FontStyle Style => _face?.Style ?? FontStyles.Normal;

    public FontWeight Weight => _face?.Weight ?? FontWeights.Normal;

    public FontStretch Stretch => _face?.Stretch ?? FontStretches.Normal;

    /// <summary>The sample text in pieces: the font's own, and boxes for what it lacks.</summary>
    public IReadOnlyList<FontRun> Runs {
        get => _runs;
        set => SetField(ref _runs, value);
    }
}
