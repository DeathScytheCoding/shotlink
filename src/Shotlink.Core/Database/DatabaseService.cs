using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;

namespace Shotlink.Core.Database;

/// <summary>
/// Provides database initialization and seeding for the production database.
/// </summary>
public static class DatabaseService
{
    private const string DatabaseFileName = "shotlink.db";

    /// <summary>
    /// Gets the path to the SQLite database file.
    /// Stored in the user's ApplicationData directory for a deterministic, writable location.
    /// </summary>
    public static string GetDatabasePath()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        var shotlinkDir = Path.Combine(appData, "Shotlink");
        Directory.CreateDirectory(shotlinkDir);
        return Path.Combine(shotlinkDir, DatabaseFileName);
    }

    /// <summary>
    /// Creates a DbContextOptions configured for the SQLite database at the determined path.
    /// </summary>
    public static DbContextOptions<ProductionContext> CreateDbContextOptions()
    {
        var dbPath = GetDatabasePath();
        var optionsBuilder = new DbContextOptionsBuilder<ProductionContext>();
        optionsBuilder.UseSqlite($"Data Source={dbPath}");
        return optionsBuilder.Options;
    }

    /// <summary>
    /// Ensures the database exists, applies the schema, and seeds default data.
    /// </summary>
    public static async Task InitializeAsync()
    {
        var options = CreateDbContextOptions();
        await InitializeAsync(options);
    }

    /// <summary>
    /// Ensures the database exists, applies the schema via the migration pipeline, and seeds
    /// default data using the provided context options. This is the reusable core of
    /// <see cref="InitializeAsync()"/>.
    /// </summary>
    internal static async Task InitializeAsync(DbContextOptions<ProductionContext> options)
    {
        using var context = new ProductionContext(options);

        // Apply the schema through the migration pipeline. Migrate() is idempotent: it creates
        // the database and applies all pending migrations on first run, then is a no-op on
        // subsequent runs. This records migration history so the schema can evolve safely later.
        await context.Database.MigrateAsync();

        // Seed default data: create a default Shot if none exist
        if (!await context.Shots.AnyAsync())
        {
            await context.Shots.AddAsync(new Shot
            {
                Name = "Default Project",
                Status = ShotStatus.Missing,
                Notes = "Auto-created default shot"
            });
            await context.SaveChangesAsync();
        }
    }
}
