using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Tests for the in-memory shot-list search added by V1-01. Search filters the loaded
/// <see cref="ShotListViewModel.Shots"/> collection case-insensitively over Name or Notes
/// without touching the database or the stored (CreatedAt) order.
/// </summary>
public partial class ShotListViewModelTests
{
    [Fact]
    public async Task SearchShots_MatchesName_CaseInsensitive_ReturnsSingleShot()
    {
        // Arrange: two shots whose names differ in case from the query.
        var (db, vm) = ShotListViewModelTests.Create();

        Guid aerialId, interiorId;
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Aerial Intro" });
            context.Shots.Add(new Shot { Name = "Interior Dialogue" });
            await context.SaveChangesAsync();
            aerialId = context.Shots.Single(s => s.Name == "Aerial Intro").Id;
            interiorId = context.Shots.Single(s => s.Name == "Interior Dialogue").Id;
        }

        // Act
        await vm.LoadShotsAsync();
        vm.SearchQuery = "aerial";

        // Assert
        Assert.Single(vm.FilteredShots);
        Assert.Equal(aerialId, vm.FilteredShots.Single().ShotId);
        Assert.Equal(interiorId, vm.Shots.Single(s => s.Name == "Interior Dialogue").ShotId);
    }

    [Fact]
    public async Task SearchShots_MatchesNotes_ReturnsShot()
    {
        // Arrange: a shot whose Notes match but whose Name does not.
        var (db, vm) = ShotListViewModelTests.Create();

        Guid shotId;
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Pickup", Notes = "Contains the aerial drone sequence" });
            await context.SaveChangesAsync();
            shotId = context.Shots.Single().Id;
        }

        // Act
        await vm.LoadShotsAsync();
        vm.SearchQuery = "drone";

        // Assert
        Assert.Single(vm.FilteredShots);
        Assert.Equal(shotId, vm.FilteredShots.Single().ShotId);
    }

    [Fact]
    public async Task SearchShots_MatchesEitherNameOrNotes_ReturnsShot()
    {
        // Arrange: two shots, one matched by name, one matched only by notes.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Establishing Shot", Notes = "irrelevant" });
            context.Shots.Add(new Shot { Name = "Pickup", Notes = "night scene" });
            await context.SaveChangesAsync();
        }

        // Act
        await vm.LoadShotsAsync();
        vm.SearchQuery = "scene";

        // Assert: only the notes-matched shot survives.
        Assert.Single(vm.FilteredShots);
        Assert.Equal("Pickup", vm.FilteredShots.Single().Name);
    }

    [Fact]
    public async Task SearchShots_ClearingQuery_RestoresFullListAndOrder()
    {
        // Arrange: three shots.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Alpha" });
            context.Shots.Add(new Shot { Name = "Beta" });
            context.Shots.Add(new Shot { Name = "Gamma" });
            await context.SaveChangesAsync();
        }

        // Act: filter, then clear.
        await vm.LoadShotsAsync();
        vm.SearchQuery = "beta";
        vm.SearchQuery = string.Empty;

        // Assert
        Assert.Equal(3, vm.FilteredShots.Count);
        Assert.Equal(new[] { "Alpha", "Beta", "Gamma" }, vm.FilteredShots.Select(s => s.Name));
    }

    [Fact]
    public async Task SearchShots_PreservesStoredOrder_DespiteQueryOrder()
    {
        // Arrange: shots inserted out of alphabetical order.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Gamma" });
            context.Shots.Add(new Shot { Name = "Alpha" });
            context.Shots.Add(new Shot { Name = "Delta" });
            context.Shots.Add(new Shot { Name = "Beta" });
            await context.SaveChangesAsync();
        }

        // Act: query that matches multiple shots.
        await vm.LoadShotsAsync();
        vm.SearchQuery = "a";

        // Assert: order follows stored (CreatedAt) order, not query match order.
        Assert.Equal(new[] { "Gamma", "Alpha", "Delta", "Beta" }, vm.FilteredShots.Select(s => s.Name));
    }

    [Fact]
    public async Task SearchShots_NoMatches_SetsHasShotsAndNoMatches_KeepsHasShots()
    {
        // Arrange: one shot exists.
        var (db, vm) = ShotListViewModelTests.Create();

        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Alpha" });
            await context.SaveChangesAsync();
        }

        // Act
        await vm.LoadShotsAsync();
        vm.SearchQuery = "zzzz";

        // Assert
        Assert.Empty(vm.FilteredShots);
        Assert.True(vm.HasShotsAndNoMatches);
        Assert.True(vm.HasShots);
        Assert.False(vm.HasFilteredShots);
    }

    [Fact]
    public async Task SearchShots_EmptyList_ReturnsFalse_HasShotsAndNoMatches()
    {
        // Arrange: no shots loaded.
        var (db, vm) = ShotListViewModelTests.Create();

        await vm.LoadShotsAsync();

        // Act
        vm.SearchQuery = "anything";

        // Assert
        Assert.False(vm.HasShotsAndNoMatches);
        Assert.False(vm.HasShots);
        Assert.Empty(vm.FilteredShots);
    }
}
