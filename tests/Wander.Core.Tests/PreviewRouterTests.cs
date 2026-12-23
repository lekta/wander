using Wander.Core.Preview;

namespace Wander.Core.Tests;

/// <summary>
/// The routing table of the preview pane. Almost every test here is about
/// an extension that belongs to two lists at once — those are the only
/// cases where the answer depends on the order of the rules rather than on
/// a single list, and they are exactly what a reordering would break
/// silently.
/// </summary>
public class PreviewRouterTests {
    [Theory]
    [InlineData(".png", PreviewRoute.Image)]
    [InlineData(".jpeg", PreviewRoute.Image)]
    [InlineData(".jfif", PreviewRoute.Image)]
    [InlineData(".jpe", PreviewRoute.Image)]
    [InlineData(".cr3", PreviewRoute.Image)]
    [InlineData(".mp4", PreviewRoute.Video)]
    [InlineData(".ogv", PreviewRoute.Video)]
    [InlineData(".mpg", PreviewRoute.Video)]
    [InlineData(".3gp", PreviewRoute.Video)]
    [InlineData(".flac", PreviewRoute.Audio)]
    [InlineData(".aiff", PreviewRoute.Audio)]
    [InlineData(".mka", PreviewRoute.Audio)]
    // TypeScript, not an MPEG transport stream.
    [InlineData(".ts", PreviewRoute.Code)]
    [InlineData(".obj", PreviewRoute.Model)]
    [InlineData(".pdf", PreviewRoute.Web)]
    [InlineData(".fb2", PreviewRoute.Book)]
    [InlineData(".rtf", PreviewRoute.Document)]
    [InlineData(".md", PreviewRoute.Markdown)]
    [InlineData(".markdown", PreviewRoute.Markdown)]
    [InlineData(".cs", PreviewRoute.Code)]
    [InlineData(".prefab", PreviewRoute.MaybeText)]
    [InlineData(".txt", PreviewRoute.Text)]
    [InlineData(".lnk", PreviewRoute.Shortcut)]
    [InlineData(".exe", PreviewRoute.Executable)]
    [InlineData(".dll", PreviewRoute.Executable)]
    [InlineData(".doc", PreviewRoute.DocumentText)]
    [InlineData(".docx", PreviewRoute.DocumentText)]
    [InlineData(".xlsx", PreviewRoute.Table)]
    [InlineData(".ods", PreviewRoute.Table)]
    [InlineData(".srt", PreviewRoute.Text)]
    [InlineData(".cue", PreviewRoute.Text)]
    [InlineData(".gd", PreviewRoute.Code)]
    [InlineData(".bin", PreviewRoute.Unsupported)]
    [InlineData(".zip", PreviewRoute.Unsupported)]
    public void Extension_DecidesTheRoute(string extension, PreviewRoute expected) {
        Assert.Equal(expected, PreviewRouter.ForExtension(extension));
    }


    /// <summary>
    /// Both are pictures by <c>ImageFormats</c> — the gallery counts them —
    /// and both are multi-frame containers. A GIF goes to the compositor, or
    /// an animated one shows its first frame and stops; a WebP is a still far
    /// more often and goes as a picture - the loupe, the compare - and the
    /// pane plays it only when its header says it is animated.
    /// </summary>
    [Fact]
    public void Gif_GoesToTheCompositor_WebpIsAPicture() {
        Assert.Equal(PreviewRoute.Animation, PreviewRouter.ForExtension(".gif"));
        Assert.Equal(PreviewRoute.Image, PreviewRouter.ForExtension(".webp"));
    }


    /// <summary>
    /// An SVG is drawn in the pane, its markup a switch away (PLAN B8,
    /// decision of 2026-09-24; it used to be shown as code only). Not a
    /// picture to the listing - no raster, no gallery - and still text to
    /// the actions for text and code, which work on the markup.
    /// </summary>
    [Fact]
    public void Svg_IsDrawn_AndStaysText() {
        Assert.Equal(PreviewRoute.Svg, PreviewRouter.ForExtension(".svg"));
        Assert.DoesNotContain(".svg", (IEnumerable<string>)Wander.Core.Icons.ImageFormats.All);
        Assert.Contains(".svg", (IEnumerable<string>)PreviewRouter.TextLike);
    }


    /// <summary>
    /// An SFZ instrument shows its keys, its text a switch away, and stays
    /// text to the actions; a header (.sfzh) is a part with no root to count
    /// its samples from - plain text.
    /// </summary>
    [Fact]
    public void Sfz_IsAnInstrument_HeaderIsText() {
        Assert.Equal(PreviewRoute.Sfz, PreviewRouter.ForExtension(".SFZ"));
        Assert.Equal(PreviewRoute.Text, PreviewRouter.ForExtension(".sfzh"));
        Assert.Contains(".sfz", (IEnumerable<string>)PreviewRouter.TextLike);
        Assert.Contains(".sfzh", (IEnumerable<string>)PreviewRouter.TextLike);
    }


    /// <summary>
    /// A CSV is drawn as a table in the pane, its text a switch away, and
    /// stays text to the actions for text files - as an SVG does.
    /// </summary>
    [Theory]
    [InlineData(".csv")]
    [InlineData(".tsv")]
    public void TextTables_AreTables_AndStayText(string extension) {
        Assert.Equal(PreviewRoute.Table, PreviewRouter.ForExtension(extension));
        Assert.Contains(extension, (IEnumerable<string>)PreviewRouter.TextLike);
    }


    /// <summary>
    /// A <c>.mtl</c> sits beside a model and names its materials — text,
    /// not geometry, and the mesh reader has no rule for it.
    /// </summary>
    [Fact]
    public void MaterialLibrary_IsText_NotModel() {
        Assert.Equal(PreviewRoute.Text, PreviewRouter.ForExtension(".mtl"));
    }


    /// <summary>
    /// A file with no extension is read rather than refused: READMEs and
    /// LICENSEs are the common case.
    /// </summary>
    [Fact]
    public void NoExtension_IsText() {
        Assert.Equal(PreviewRoute.Text, PreviewRouter.ForExtension(""));
        Assert.Equal(PreviewRoute.Text, PreviewRouter.Route(@"C:\src\LICENSE"));
    }


    [Fact]
    public void Extension_IsMatchedRegardlessOfCase() {
        Assert.Equal(PreviewRoute.Image, PreviewRouter.ForExtension(".JPG"));
        Assert.Equal(PreviewRoute.Shortcut, PreviewRouter.Route(@"C:\Users\me\Desktop\App.LNK"));
    }


    [Fact]
    public void Route_TakesTheExtensionOffThePath() {
        Assert.Equal(PreviewRoute.Code, PreviewRouter.Route(@"D:\Dev\Wander\src\App.xaml"));
        Assert.Equal(PreviewRoute.Unsupported, PreviewRouter.Route(@"D:\Downloads\archive.7z"));
    }


    /// <summary>
    /// Whether a file opens as a folder is not something an extension can
    /// answer - a .7z whose association went to 7-Zip does not - so the
    /// caller brings the answer and the table takes it as a fact.
    /// </summary>
    [Fact]
    public void Archive_IsRoutedByTheCallersAnswer_NotByExtension() {
        Assert.Equal(PreviewRoute.Archive, PreviewRouter.Route(@"D:\Downloads\pack.7z", isArchive: true));
        Assert.Equal(PreviewRoute.Unsupported, PreviewRouter.Route(@"D:\Downloads\pack.7z"));
    }

    [Fact]
    public void Archive_WinsOverAnyExtension() {
        // An archive whose name says nothing about it: .nupkg is a zip, and
        // a file with no extension at all can be one too.
        Assert.Equal(PreviewRoute.Archive, PreviewRouter.Route(@"D:\pkg\lib.nupkg", isArchive: true));
        Assert.Equal(PreviewRoute.Archive, PreviewRouter.Route(@"D:\pkg\dump", isArchive: true));
    }
}
