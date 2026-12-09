using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>V1-27: shots must be visible in FilteredShots after create/import/delete without touching a filter.</summary>
public partial class ShotListViewModelTests
{
    [Fact]
    public async Task CreateShot_OnEmptyList_AppearsInFilteredShots()
    {
        var (_, vm) = Create();
        await vm.LoadShotsAsync();
        await vm.CreateShotAsync("A", null, null);
        Assert.Single(vm.FilteredShots);
        Assert.False(vm.HasShotsAndNoMatches);
    }

    [Fact]
    public async Task CreateShot_OnPopulatedList_AppendsAtEnd()
    {
        var (_, vm) = Create();
        await vm.CreateShotAsync("A", null, null);
        await vm.CreateShotAsync("B", null, null);
        Assert.Equal(new[] { "A", "B" }, vm.FilteredShots.Select(s => s.Name));
    }

    [Fact]
    public async Task CreateShot_WithStatusFilterActive_ShownOnlyIfMatches()
    {
        var (_, vm) = Create();
        vm.ShowComplete = true;
        await vm.CreateShotAsync("A", null, null); // Missing -> hidden
        Assert.Empty(vm.FilteredShots);
        vm.ShowMissing = true;
        Assert.Single(vm.FilteredShots);
    }

    [Fact]
    public async Task ImportCsv_ShotsAppearWithoutTouchingFilter()
    {
        var (_, vm) = Create();
        var path = Path.GetTempFileName();
        try
        {
            await File.WriteAllTextAsync(path, "name,notes,minimum\nOne,,\nTwo,,\n");
            var (ok, msg) = await vm.ImportShotsFromCsvAsync(path);
            Assert.True(ok, msg);
            Assert.Equal(2, vm.FilteredShots.Count);
        }
        finally { File.Delete(path); }
    }

    [Fact]
    public async Task DeleteShot_RemovesFromFilteredShots()
    {
        var (_, vm) = Create();
        await vm.CreateShotAsync("A", null, null);
        await vm.CreateShotAsync("B", null, null);
        await vm.DeleteShotAsync(vm.Shots[0].ShotId);
        Assert.Single(vm.FilteredShots);
        Assert.Equal("B", vm.FilteredShots[0].Name);
    }
}
