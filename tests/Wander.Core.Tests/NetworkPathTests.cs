using Wander.Core.FileSystem;

namespace Wander.Core.Tests;

/// <summary>Audit 2026-11-18, V2 and V3: what is the network, and whose.</summary>
public class NetworkPathTests {
    private static VolumeKind Kinds(string root) => root.StartsWith("Z:", StringComparison.OrdinalIgnoreCase) ? VolumeKind.Network : VolumeKind.Fixed;

    [Theory]
    [InlineData(@"\\nas\photos\a.jpg", true)]
    [InlineData(@"\\?\UNC\nas\photos\a.jpg", true)]
    [InlineData(@"Z:\work\a.txt", true)]
    [InlineData(@"C:\work\a.txt", false)]
    [InlineData(@"\\?\C:\work\a.txt", false)]
    [InlineData(@"\\.\PhysicalDrive0", false)]
    [InlineData(@"\\.\UNC\nas\photos\a.jpg", true)]
    [InlineData(@"\\?\Global\UNC\nas\photos\a.jpg", true)]
    [InlineData(@"\\?\Global\C:\work\a.txt", false)]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\nas\photos\a.jpg", true)]   // the object manager's own name of a share
    [InlineData(@"\\.\globalroot\Device\LanmanRedirector\nas\photos\a.jpg", true)]
    [InlineData(@"\\?\GLOBALROOT\Device\HarddiskVolume3\work\a.txt", true)]  // not told from a share: not looked at
    [InlineData("", false)]
    public void Is_TheNetwork(string path, bool network) {
        Assert.Equal(network, NetworkPath.Is(path, Kinds));
    }

    [Theory]
    [InlineData(@"\\nas\photos\a.jpg", @"E:\links\a.lnk", true)]      // a flash drive's shortcut to a share
    [InlineData(@"\\nas\photos\a.jpg", @"\\nas\docs\a.lnk", false)]   // the same host
    [InlineData(@"\\NAS\photos\a.jpg", @"\\nas\docs\a.lnk", false)]   // names without case
    [InlineData(@"\\other\x\a.jpg", @"\\nas\docs\a.lnk", true)]       // another host
    [InlineData(@"Z:\a.jpg", @"Z:\links\a.lnk", false)]                // the same network drive
    [InlineData(@"Z:\a.jpg", @"C:\links\a.lnk", true)]
    [InlineData(@"C:\a.jpg", @"E:\links\a.lnk", false)]                // not the network at all
    [InlineData(@"\\?\UNC\nas\x\a.jpg", @"\\nas\docs\a.lnk", false)]
    [InlineData(@"\\nas\x\a.jpg", null, true)]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\nas\x\a.jpg", @"\\nas\docs\a.lnk", false)]
    [InlineData(@"\\?\GLOBALROOT\Device\Mup\other\x\a.jpg", @"E:\links\a.lnk", true)]
    public void IsForeign_ForAFileLyingHere(string target, string? here, bool foreign) {
        Assert.Equal(foreign, NetworkPath.IsForeign(target, here, Kinds));
    }

    [Theory]
    [InlineData("file://198.51.100.7/s/p.png", "file:///C:/pages/a.html", true)]
    [InlineData("file://127.0.0.1/c$/Windows/win.ini", null, true)]   // a page from a string has no host
    [InlineData("file://srv/share/b.png", "file://srv/share/a.pdf", false)] // a share the user came to
    [InlineData("file://SRV/share/b.png", "file://srv/share/a.pdf", false)]
    [InlineData("file://other/share/b.png", "file://srv/share/a.pdf", true)]
    [InlineData("file:///C:/pages/b.png", "file:///C:/pages/a.html", false)]
    [InlineData("file:///C:/pages/b.png", null, false)]
    [InlineData("https://example.com/x.png", null, false)]             // the scheme lists' to judge
    [InlineData("data:image/png;base64,AAAA", null, false)]
    public void IsForeignAddress_ForThePageShown(string address, string? page, bool foreign) {
        Assert.Equal(foreign, NetworkPath.IsForeignAddress(address, page));
    }
}
