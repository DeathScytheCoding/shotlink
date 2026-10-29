using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;
using Shotlink.Core.Entities;

namespace Shotlink.Core.Database;

/// <summary>
/// Provides a <see cref="ProductionContext"/> for design-time tooling such as the
/// EF Core migrations CLI. It constructs its own SQLite options so the tool does not
/// depend on a DI container existing at design time.
/// </summary>
public class ProductionContextFactory : IDesignTimeDbContextFactory<ProductionContext>
{
    /// <summary>
    /// Creates a new <see cref="ProductionContext"/> using a design-time database file
    /// next to the assembly. This file is only used by tooling and is never opened by the app.
    /// </summary>
    public ProductionContext CreateDbContext(string[]? args)
    {
        var dbPath = Path.Combine(AppContext.BaseDirectory, "design-time.db");
        var builder = new DbContextOptionsBuilder<ProductionContext>();
        builder.UseSqlite($"Data Source={dbPath}");
        return new ProductionContext(builder.Options);
    }
}
