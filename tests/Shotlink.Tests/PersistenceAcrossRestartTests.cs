using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Regression test for the "data not retained across restarts" defect.
/// Proves that data committed by one short-lived <see cref="ProductionContext"/> is
/// visible through a brand-new <see cref="ProductionContext"/> on the same file,
/// which is the storage-layer guarantee required for persistence across restarts.
/// </summary>
public class PersistenceAcrossRestartTests
{
    [Fact]
    public async Task Shot_CommittedByOneContext_IsVisibleFromNewContextOnSameFile()
    {
        using var db = new TestDatabase();

        // Act: seed a shot through one short-lived context, then dispose it (simulating a process exit).
        Guid shotId = Guid.Empty;
        await using (var writer = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Saved Project", Notes = "Notes" };
            writer.Shots.Add(shot);
            shotId = shot.Id;
            await writer.SaveChangesAsync();
        }

        // Act: open a fresh context on the same file and read the shot back.
        await using var reader = new ProductionContext(db.Options);
        var loaded = await reader.Shots.FirstOrDefaultAsync(s => s.Id == shotId);

        // Assert: the shot survived the "restart".
        Assert.NotNull(loaded);
        Assert.Equal("Saved Project", loaded!.Name);
        Assert.Equal(ShotStatus.Missing, loaded.Status);
    }

    [Fact]
    public async Task FileEntry_CommittedByOneContext_IsVisibleFromNewContextOnSameFile()
    {
        using var db = new TestDatabase();

        // Act: seed a file entry through one short-lived context, then dispose it.
        var fileEntry = new FileEntry
        {
            FileName = "clip.mp4",
            FilePath = @"C:\media\clip.mp4",
            Duration = TimeSpan.FromSeconds(30),
            Width = 1920,
            Height = 1080,
            Codec = "h264",
            FileSize = 1024,
            LastModifiedUtc = DateTime.UtcNow
        };

        await using (var writer = new ProductionContext(db.Options))
        {
            writer.FileEntries.Add(fileEntry);
            await writer.SaveChangesAsync();
        }

        // Act: open a fresh context on the same file and read the file entry back.
        await using var reader = new ProductionContext(db.Options);
        var loaded = await reader.FileEntries.FirstOrDefaultAsync(f => f.Id == fileEntry.Id);

        // Assert: the file entry survived the "restart".
        Assert.NotNull(loaded);
        Assert.Equal("clip.mp4", loaded!.FileName);
        Assert.Equal(@"C:\media\clip.mp4", loaded.FilePath);
    }
}
