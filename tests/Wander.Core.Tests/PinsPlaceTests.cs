using Wander.Core.Pins;
using Wander.Core.Shell;

namespace Wander.Core.Tests;

public class PinsPlaceTests {

    [Fact]
    public void AllPins_AndOneFolders_AreBothThePlace() {
        Assert.Equal(ShellPaths.Pins, PinsPlace.Of(null));
        Assert.True(PinsPlace.Is(ShellPaths.Pins));
        Assert.True(PinsPlace.Is(PinsPlace.Of(@"C:\Photo\Trip")));
        Assert.False(PinsPlace.Is(@"C:\Photo"));
        Assert.False(PinsPlace.Is(ShellPaths.Bookmarks));
        Assert.False(PinsPlace.Is("shell:WanderPinsX"));
    }

    [Fact]
    public void FolderOf_ComesBackFromOf() {
        Assert.Equal(@"C:\Photo\Trip", PinsPlace.FolderOf(PinsPlace.Of(@"C:\Photo\Trip")));
        Assert.Equal(@"E:\", PinsPlace.FolderOf(PinsPlace.Of(@"E:\")));
        Assert.Null(PinsPlace.FolderOf(ShellPaths.Pins));
        Assert.Null(PinsPlace.FolderOf(@"C:\Photo"));
    }

    [Fact]
    public void Crumbs_AllPins_IsOne() {
        var crumb = Assert.Single(PinsPlace.Crumbs(ShellPaths.Pins, "Pins"));

        Assert.Equal("Pins", crumb.Label);
        Assert.Equal(ShellPaths.Pins, crumb.Path);
    }

    [Fact]
    public void Crumbs_AFolder_IsTwo_TheFirstLeadsToAll() {
        string place = PinsPlace.Of(@"C:\Photo\Trip 2026");

        var crumbs = PinsPlace.Crumbs(place, "Pins");

        Assert.Equal(2, crumbs.Count);
        Assert.Equal(ShellPaths.Pins, crumbs[0].Path);
        Assert.Equal("Trip 2026", crumbs[1].Label);
        Assert.Equal(place, crumbs[1].Path);
    }

    [Fact]
    public void NameOf_ARoot_IsTheRoot() {
        Assert.Equal(@"E:\", PinsPlace.NameOf(@"E:\"));
        Assert.Equal("Trip", PinsPlace.NameOf(@"C:\Photo\Trip"));
    }
}
