using Microsoft.EntityFrameworkCore;

namespace Shotlink.Core.Entities;

/// <summary>
/// EF Core database context for the production shot tracking database.
/// </summary>
public class ProductionContext : DbContext
{
    /// <summary>
    /// Gets or sets the shots in the database.
    /// </summary>
    public DbSet<Shot> Shots { get; set; } = null!;

    /// <summary>
    /// Gets or sets the file entries in the database.
    /// </summary>
    public DbSet<FileEntry> FileEntries { get; set; } = null!;

    /// <summary>
    /// Gets or sets the Shotlink project manifest (one row per project file).
    /// </summary>
    public DbSet<ShotlinkProjectManifest> ProjectManifests { get; set; } = null!;

    /// <summary>
    /// Gets or sets the shot-clip relationships in the database.
    /// </summary>
    public DbSet<ShotClip> ShotClips { get; set; } = null!;

    /// <summary>
    /// Initializes the context with the given options.
    /// </summary>
    /// <param name="options">EF Core context options.</param>
    public ProductionContext(DbContextOptions<ProductionContext> options)
        : base(options)
    {
    }

    /// <summary>
    /// Configures the model and relationships for all entities.
    /// </summary>
    protected override void OnModelCreating(ModelBuilder modelBuilder)
    {
        base.OnModelCreating(modelBuilder);

        // Shot -> ShotClip (one-to-many): deleting a Shot cascades to its ShotClips
        modelBuilder.Entity<Shot>()
            .HasMany(s => s.Clips)
            .WithOne(sc => sc.Shot)
            .HasForeignKey(sc => sc.ShotId)
            .OnDelete(DeleteBehavior.Cascade);

        // FileEntry -> ShotClip (one-to-many): deleting a FileEntry does NOT cascade
        // (unrelated clips should be preserved)
        modelBuilder.Entity<FileEntry>()
            .HasMany(fe => fe.Clips)
            .WithOne(sc => sc.FileEntry)
            .HasForeignKey(sc => sc.ClipId)
            .OnDelete(DeleteBehavior.Restrict);

        // Composite key for ShotClip
        modelBuilder.Entity<ShotClip>()
            .HasKey(sc => new { sc.ShotId, sc.ClipId });

        // Project manifest: exactly one row per project file, keyed by ProjectId (the same Guid
        // that identifies the root Shot).
        modelBuilder.Entity<ShotlinkProjectManifest>()
            .HasKey(m => m.ProjectId);

        modelBuilder.Entity<ShotlinkProjectManifest>()
            .Property(m => m.Name)
            .IsRequired();

        modelBuilder.Entity<ShotlinkProjectManifest>()
            .Property(m => m.SourcePathHint)
            .IsRequired(false);

        modelBuilder.Entity<ShotlinkProjectManifest>()
            .Property(m => m.RelativeRootHint)
            .IsRequired(false);
    }
}
