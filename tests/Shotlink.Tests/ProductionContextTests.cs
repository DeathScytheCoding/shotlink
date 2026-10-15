using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

public class ProductionContextTests
{
    [Fact]
    public async Task DeletingShot_CascadesToShotClips_ButPreservesFileEntry()
    {
        // Arrange: a shot linked to a clip.
        using var db = new TestDatabase();

        Guid shotId, clipId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(shot);
            context.FileEntries.Add(clip);
            await context.SaveChangesAsync();

            context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = clip.Id, Order = 0 });
            await context.SaveChangesAsync();

            shotId = shot.Id;
            clipId = clip.Id;
        }

        // Act: delete the shot.
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = await context.Shots.Include(s => s.Clips).SingleAsync(s => s.Id == shotId);
            context.Shots.Remove(shot);
            await context.SaveChangesAsync();
        }

        // Assert: the link is gone (cascade), but the file entry survives.
        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(0, await verify.Shots.CountAsync());
        Assert.Equal(0, await verify.ShotClips.CountAsync());
        Assert.Equal(1, await verify.FileEntries.CountAsync());

        var surviving = await verify.FileEntries.SingleAsync();
        Assert.Equal(clipId, surviving.Id);
    }

    [Fact]
    public async Task DeletingFileEntry_WithLinkedShotClip_Throws_AndPreservesData()
    {
        // Arrange: a file entry that is linked to a shot.
        using var db = new TestDatabase();

        Guid clipId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(shot);
            context.FileEntries.Add(clip);
            await context.SaveChangesAsync();

            context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = clip.Id, Order = 0 });
            await context.SaveChangesAsync();

            clipId = clip.Id;
        }

        // Act: attempt to delete the linked file entry.
        await using (var context = new ProductionContext(db.Options))
        {
            var clip = await context.FileEntries.SingleAsync(fe => fe.Id == clipId);
            context.FileEntries.Remove(clip);

            // Assert: the restrict delete behavior throws.
            await Assert.ThrowsAsync<DbUpdateException>(() => context.SaveChangesAsync());
        }

        // Assert: nothing was deleted.
        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(1, await verify.FileEntries.CountAsync());
        Assert.Equal(1, await verify.ShotClips.CountAsync());
        Assert.Equal(1, await verify.Shots.CountAsync());
    }
}
