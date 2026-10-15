using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using NSubstitute;
using Shotlink.Core.Entities;
using Shotlink.Core.Services;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

public class MainWindowViewModelTests
{
    [Fact]
    public async Task InitializeAsync_LoadsShots_IntoShotList()
    {
        // Arrange
        using var db = new TestDatabase();

        // Seed a shot so LoadShotsAsync has data to load.
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Seeded Shot" });
            await context.SaveChangesAsync();
        }

        var scanner = Substitute.For<IFileScannerService>();
        var vm = new MainWindowViewModel(
            db.Options,
            scanner,
            NullLogger<ShotListViewModel>.Instance,
            NullLogger<FolderBrowserViewModel>.Instance);

        // Act
        await vm.InitializeAsync();

        // Assert: both panels are wired and the shot list is populated from the DB.
        Assert.NotNull(vm.ShotList);
        Assert.NotNull(vm.FolderBrowser);
        Assert.True(vm.ShotList.HasShots);
        Assert.Single(vm.ShotList.Shots);
        Assert.Equal("Seeded Shot", vm.ShotList.Shots[0].Name);
    }
}
