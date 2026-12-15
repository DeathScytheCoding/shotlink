using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Database;
using Shotlink.Core.Entities;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

public class DatabaseServiceTests
{
    [Fact]
    public void GetDatabasePath_DoesNotCreateOrAccessProfileDirectory()
    {
        using var folder = new TempFolder();
        var blockedProfile = Path.Combine(folder.Path, "profile");
        File.WriteAllText(blockedProfile, "existing file");

        var path = DatabaseService.GetDatabasePath(blockedProfile);

        Assert.Equal(Path.Combine(blockedProfile, "Shotlink", "shotlink.db"), path);
        Assert.Equal("existing file", File.ReadAllText(blockedProfile));
        var missingProfile = Path.Combine(folder.Path, "missing");
        _ = DatabaseService.GetDatabasePath(missingProfile);
        Assert.False(Directory.Exists(missingProfile));
    }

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
    public async Task InitializeAsync_CreatesSchemaViaMigration_NoSeeding()
    {
        // Arrange: exercise the DatabaseService.InitializeAsync core directly against a temp
        // database (startup no longer calls this; it now runs lazily via ProjectService).
        using var db = new TestDatabase();

        // Act: first call applies the schema via the migration pipeline.
        await DatabaseService.InitializeAsync(db.Options);

        // Assert: the schema exists and no default data is seeded (seeding was removed).
        await using var context = new ProductionContext(db.Options);
        Assert.Equal(0, await context.Shots.CountAsync()); // no seeded default rows

        // Verify the "Shots" table exists by inspecting the SQLite schema directly against the
        // temp database file (avoids relying on a provider-agnostic connection-string form).
        using var conn = new SqliteConnection($"Data Source={db.DatabasePath}");
        conn.Open();
        using var cmd = conn.CreateCommand();
        cmd.CommandText =
            "SELECT COUNT(*) FROM sqlite_master WHERE type = 'table' AND name = 'Shots'";
        var tableExists = Convert.ToInt32(cmd.ExecuteScalar()) > 0;
        Assert.True(tableExists); // schema present (shots table exists)

        // Act: a second call must be a no-op (idempotent migrations).
        await DatabaseService.InitializeAsync(db.Options);

        // Assert: still no seeded rows.
        Assert.Equal(0, await context.Shots.CountAsync());
    }
}
