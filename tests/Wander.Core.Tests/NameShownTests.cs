using Wander.Core.FileSystem;

namespace Wander.Core.Tests;

public class NameShownTests {
    [Fact]
    public void RightToLeftOverride_IsShown_SoTheExtensionIsTheRealOne() {
        Assert.Equal("invoice[U+202E]fdp.exe", NameShown.Of("invoice\u202Efdp.exe"));
    }

    [Theory]
    [InlineData('\u202A')]
    [InlineData('\u202B')]
    [InlineData('\u202C')]
    [InlineData('\u202D')]
    [InlineData('\u2066')]
    [InlineData('\u2067')]
    [InlineData('\u2068')]
    [InlineData('\u2069')]
    [InlineData('\u200E')]
    [InlineData('\u200F')]
    public void EveryDirectionMark_IsShown(char mark) {
        Assert.Equal($"a[U+{(int)mark:X4}]b", NameShown.Of($"a{mark}b"));
    }

    [Theory]
    [InlineData("report.pdf")]
    [InlineData("Отчёт за квартал.docx")]
    [InlineData("שלום.txt")]
    [InlineData("")]
    public void AnOrdinaryName_IsTheSameString(string name) {
        Assert.Same(name, NameShown.Of(name));
    }

    [Fact]
    public void APath_HasEveryMarkShown() {
        Assert.Equal(@"C:\a[U+2066]\b[U+200F].txt", NameShown.Of("C:\\a\u2066\\b\u200F.txt"));
    }
}
