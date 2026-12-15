using Wander.Core.Pins;

namespace Wander.Core.Tests;

public class PinTreeTests {

    private static string Draw(params (string Folder, int Count)[] folders) {
        return string.Join("|", PinTree.Build(folders)
            .Select(n => new string('.', n.Depth) + n.Name + (n.IsGroup ? "" : ":" + n.Count)));
    }


    [Fact]
    public void LoneFolder_IsOneLineWithItsName_AndTheFullPath() {
        var lines = PinTree.Build(new[] { (@"C:\Photo\Trip 2026", 3) });

        var line = Assert.Single(lines);
        Assert.Equal("Trip 2026", line.Name);
        Assert.Equal(@"C:\Photo\Trip 2026", line.Path);
        Assert.Equal(0, line.Depth);
        Assert.False(line.IsGroup);
    }

    [Fact]
    public void TwoBranches_PartUnderAGreyGroup() {
        Assert.Equal("Photo|.Mountains:1|.Sea:2",
            Draw((@"C:\Photo\Sea", 2), (@"C:\Photo\Mountains", 1)));
    }

    [Fact]
    public void FolderWithPins_HoldsTheOnesBelowIt() {
        Assert.Equal("Trip:1|.Day 2:4",
            Draw((@"D:\Photo\Trip", 1), (@"D:\Photo\Trip\a\Day 2", 4)));
    }

    [Fact]
    public void EmptyFoldersInBetween_AreSkipped() {
        Assert.Equal(@"Photo|.Sea:1|.Work:1",
            Draw((@"C:\Users\me\Photo\2026\Sea", 1), (@"C:\Users\me\Photo\Work", 1)));
    }

    [Fact]
    public void TwoDrives_PartAtTheRoot_WithoutAGroup() {
        Assert.Equal("A:1|B:2", Draw((@"C:\x\A", 1), (@"D:\y\B", 2)));
    }

    [Fact]
    public void DriveRoot_HoldingPins_IsNamedByTheRoot() {
        var line = Assert.Single(PinTree.Build(new[] { (@"E:\", 2) }));

        Assert.Equal(@"E:\", line.Name);
        Assert.Equal(@"E:\", line.Path);
    }

    [Fact]
    public void CaseOfThePath_DoesNotSplitAFolder() {
        Assert.Equal("Photo|.A:1|.B:1", Draw((@"C:\Photo\A", 1), (@"c:\photo\B", 1)));
    }

    [Fact]
    public void NoPins_NoLines() {
        Assert.Empty(PinTree.Build(new[] { (@"C:\a", 0) }));
    }
}
