using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;

namespace Shotlink.Tests.Helpers;

/// <summary>
/// Provides an isolated, temp-file backed SQLite database for tests.
/// Uses <c>Pooling=False</c> so connections are released when contexts are disposed,
/// avoiding file-lock issues when the temp database is deleted on Windows.
/// </summary>
internal sealed class TestDatabase : IDisposable
{
    private readonly string _dbPath;
    private readonly string _tempDir;

    /// <summary>
    /// Gets the <see cref="DbContextOptions{ProductionContext}"/> configured for this test database.
    /// </summary>
    public DbContextOptions<ProductionContext> Options { get; }

    public string DatabasePath => _dbPath;

    /// <summary>
    /// Creates a new temp database and applies the schema through the migration pipeline.
    ///
    /// The migration pipeline is used instead of <see cref="Database.EnsureCreated"/> so the
    /// temp database carries migration history. <see cref="Database.EnsureCreated"/> records no
    /// history, so mixing it with <see cref="Database.MigrateAsync"/> (used by
    /// <see cref="DatabaseService.InitializeAsync"/> on a fresh DB) raises
    /// "table already exists". A brand-new temp DB has no prior history, so <see cref="Migrate"/>
    /// is safe here.
    /// </summary>
    public TestDatabase()
    {
        _tempDir = Directory.CreateTempSubdirectory().FullName;
        _dbPath = Path.Combine(_tempDir, "test.db");

        var builder = new DbContextOptionsBuilder<ProductionContext>();
        builder.UseSqlite($"Data Source={_dbPath};Pooling=False");
        Options = builder.Options;

        using var context = new ProductionContext(Options);
        context.Database.Migrate();
    }

    /// <summary>
    /// Deletes the temp database. Failures are ignored so cleanup never fails a test.
    /// </summary>
    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup; the OS temp folder will reclaim it.
        }
    }
}
