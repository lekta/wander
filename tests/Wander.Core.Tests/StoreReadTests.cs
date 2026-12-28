using System.Text.Json;
using Wander.Core.Persistence;

namespace Wander.Core.Tests;

/// <summary>
/// What a data file's store does with how its read went (audit 2026-11-18,
/// P6/V14/L8): a file that did not read is never written over as it is.
/// </summary>
public class StoreReadTests {

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void NoFile_StartsFromDefaults_AndWrites(bool firstRead) {
        Assert.Equal(
            new StoreReadPlan(UseDefaults: true, MayWrite: true, MoveAsideFirst: false),
            StoreRead.Plan(StoreReadOutcome.Missing, firstRead));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFileThatRead_IsUsed_AndWritten(bool firstRead) {
        Assert.Equal(
            new StoreReadPlan(UseDefaults: false, MayWrite: true, MoveAsideFirst: false),
            StoreRead.Plan(StoreReadOutcome.Read, firstRead));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void ABrokenFile_StartsFromDefaults_AndIsMovedAsideBeforeTheFirstWrite(bool firstRead) {
        Assert.Equal(
            new StoreReadPlan(UseDefaults: true, MayWrite: true, MoveAsideFirst: true),
            StoreRead.Plan(StoreReadOutcome.Broken, firstRead));
    }

    [Fact]
    public void AFileThatCouldNotBeOpenedAtTheFirstRead_ClosesWritingForTheSession() {
        // The model was built from the defaults: a write from it once the
        // file opens again would put them in place of the bookmarks.
        Assert.Equal(
            new StoreReadPlan(UseDefaults: true, MayWrite: false, MoveAsideFirst: false, ClosedForSession: true),
            StoreRead.Plan(StoreReadOutcome.Unavailable, firstRead: true));
    }

    [Fact]
    public void AFileThatCouldNotBeOpenedLater_ClosesWritingUntilAReadGetsThrough() {
        Assert.Equal(
            new StoreReadPlan(UseDefaults: true, MayWrite: false, MoveAsideFirst: false, ClosedForSession: false),
            StoreRead.Plan(StoreReadOutcome.Unavailable, firstRead: false));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void AFileOfANewerShape_IsReadAsItGoes_AndNeitherWrittenNorMoved(bool firstRead) {
        Assert.Equal(
            new StoreReadPlan(UseDefaults: false, MayWrite: false, MoveAsideFirst: false),
            StoreRead.Plan(StoreReadOutcome.Newer, firstRead));
    }


    // --- A file that reads, of another shape (review 2026-12-28, P1-13) ---

    private static AppState State(string json) => JsonSerializer.Deserialize<AppState>(json)!;

    [Fact]
    public void ANullBlock_TakesItsDefault() {
        var state = State("{\"Settings\":null,\"Session\":null,\"Favorites\":null,\"LastRunVersion\":null}");

        Assert.Equal(4, StoreRead.FillHoles(state));

        Assert.Equal(new AppSettings().Language, state.Settings.Language);
        Assert.Empty(state.Session.RecentPaths);
        Assert.Empty(state.Favorites);
        Assert.Equal("", state.LastRunVersion);
    }

    [Fact]
    public void ANullInsideABlock_TakesItsDefault_AndTheRestIsKept() {
        var state = State("{\"Favorites\":[\"D:\\\\a\"],\"Session\":{\"PreviewWidth\":300,\"RecentPaths\":null,\"DetailsColumns\":null}}");

        Assert.Equal(2, StoreRead.FillHoles(state));

        Assert.Equal(new[] { @"D:\a" }, state.Favorites);
        Assert.Equal(300, state.Session.PreviewWidth);
        Assert.Empty(state.Session.RecentPaths);
        Assert.NotNull(state.Session.DetailsColumns);
    }

    [Fact]
    public void ANullInAList_IsDropped_AndARecordInAListIsFilled() {
        var state = State("{\"Favorites\":[null,\"D:\\\\a\",null],\"Session\":{\"FolderPlaces\":[null,{\"Folder\":null,\"Place\":{\"StoodAmong\":null}}]}}");

        Assert.Equal(5, StoreRead.FillHoles(state));

        Assert.Equal(new[] { @"D:\a" }, state.Favorites);
        var place = Assert.Single(state.Session.FolderPlaces);
        Assert.Equal("", place.Folder);
        Assert.Empty(place.Place!.StoodAmong);
    }

    [Fact]
    public void WhatMayBeNull_StaysNull_AndAWholeFileIsNotTouched() {
        var state = State("{\"Window\":null,\"Session\":{\"LastPath\":null}}");

        Assert.Equal(0, StoreRead.FillHoles(state));
        Assert.Equal(0, StoreRead.FillHoles(new AppState()));

        Assert.Null(state.Window);
        Assert.Null(state.Session.LastPath);
    }
}
