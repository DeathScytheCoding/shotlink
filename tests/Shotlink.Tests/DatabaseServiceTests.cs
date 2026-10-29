using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Database;
using Shotlink.Core.Entities;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

public class DatabaseServiceTests
{
    [Fact]
    public void GetDatabasePath_ReturnsPathUnderApplicationData_Shotlink()
    {
        // Act
        var path = DatabaseService.GetDatabasePath();

        // Assert: the path lives under the user's ApplicationData/Shotlink folder with the expected file name.
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        Assert.StartsWith(appData, path, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(Path.Combine("Shotlink", "shotlink.db"), path, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task InitializeAsync_CreatesSchemaAndSeedsDefaultProject()
    {
        // Arrange: exercise the DatabaseService.InitializeAsync core directly against a temp
        // database (startup no longer calls this; it now runs lazily via ProjectService).
        using var db = new TestDatabase();

        // Act: first call creates the schema and seeds exactly one default shot.
        await DatabaseService.InitializeAsync(db.Options);

        // Assert: the schema was created and exactly one default shot was seeded.
        await using var context = new ProductionContext(db.Options);
        var defaultProject = await context.Shots.FirstOrDefaultAsync(s => s.Name == "Default Project");
        Assert.NotNull(defaultProject);
        Assert.Equal(ShotStatus.Missing, defaultProject.Status);
        Assert.Equal(1, await context.Shots.CountAsync());

        // Act: a second call must not create a second default shot.
        await DatabaseService.InitializeAsync(db.Options);

        // Assert: idempotent seeding.
        Assert.Equal(1, await context.Shots.CountAsync());
    }
}
