using Wander.Core.Sfz;

namespace Wander.Core.Tests;

public class SfzPathTests {

    [Theory]
    [InlineData(@"D:\a\..\b\.\c", "D:/b/c")]
    [InlineData(@"D:\..\a", "D:/a")]
    [InlineData(@"\\srv\share\..\x", "//srv/share/x")]
    [InlineData("a/../../b", "../b")]
    [InlineData("a//b/", "a/b")]
    public void Norm(string path, string expected) {
        Assert.Equal(expected, SfzPath.Norm(path));
    }


    [Theory]
    [InlineData("D:/lib/smp/a.wav", "D:/lib/x", "/", "../smp/a.wav")]
    [InlineData("D:/lib/smp/a.wav", "D:/lib/x", @"w\", @"..\smp\a.wav")]
    [InlineData("D:/Lib/smp", "D:/lib", "", "smp")]
    [InlineData("D:/lib", "D:/lib/a/b", "", "../..")]
    public void Relative(string target, string folder, string like, string expected) {
        Assert.Equal(expected, SfzPath.Relative(target, folder, like));
    }


    [Fact]
    public void Relative_AcrossDrives_IsNull() {
        Assert.Null(SfzPath.Relative("E:/smp/a.wav", "D:/lib", ""));
    }


    [Fact]
    public void Target_GluesDefaultPathAsAString() {
        Assert.Equal("D:/lib/smp/a.wav", SfzPath.Target("D:/lib", @"smp\", "a.wav"));
        Assert.Equal("E:/x/a.wav", SfzPath.Target("D:/lib", @"E:\x\", "a.wav"));
        Assert.True(SfzPath.IsAbsolute(@"\\srv\a"));
        Assert.False(SfzPath.IsAbsolute("smp/a.wav"));
    }


    [Fact]
    public void Relative_AcrossShares_IsNull() {
        Assert.Null(SfzPath.Relative("//nas/lib/smp/a.wav", "//other/s", ""));
        Assert.Null(SfzPath.Relative("//nas/lib/smp/a.wav", "//nas/music", ""));
        Assert.Equal("../smp/a.wav", SfzPath.Relative("//nas/lib/smp/a.wav", "//nas/lib/x", ""));
    }
}
