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
        return GetDatabasePath(appData);
    }

    // Constructing options at startup must not require a writable profile directory.
    internal static string GetDatabasePath(string appData) => Path.Combine(appData, "Shotlink", DatabaseFileName);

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
/// Ensures the database exists and applies the schema via the migration pipeline using the
/// provided context options. Migrate() is idempotent: it creates the database and applies all
/// pending migrations on first run, then is a no-op on subsequent runs. This records migration
/// history so the schema can evolve safely later.
/// </summary>
internal static async Task InitializeAsync(DbContextOptions<ProductionContext> options)
{
    using var context = new ProductionContext(options);
    await context.Database.MigrateAsync();
}
}
