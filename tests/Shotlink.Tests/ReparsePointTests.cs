using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Exercises real directory links rather than simulated attributes. Creating a link on Windows needs
/// Developer Mode or elevation, which CI has; without it these tests do nothing locally.
/// </summary>
public sealed class ReparsePointTests
{
    private static bool TryLink(string link, string target)
    {
        try
        {
            Directory.CreateSymbolicLink(link, target);
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException
                                   && Environment.GetEnvironmentVariable("CI") is null)
        {
            return false;
        }
    }

    private static async Task<(TestDatabase Database, string Media)> SeedAsync(string mediaPath)
    {
        await File.WriteAllTextAsync(mediaPath, "media");
        var database = new TestDatabase();
        await using var context = new ProductionContext(database.Options);
        var shot = new Shot { Name = "Shot" };
        var entry = new FileEntry { FileName = Path.GetFileName(mediaPath), FilePath = mediaPath };
        context.AddRange(shot, entry);
        context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = entry.Id });
        await context.SaveChangesAsync();
        return (database, mediaPath);
    }

    [Theory]
    [InlineData("")]
    [InlineData("nested")]
    public async Task CopyToFolders_RefusesADestinationThroughALink(string below)
    {
        using var folder = new TempFolder();
        var target = Directory.CreateDirectory(Path.Combine(folder.Path, "elsewhere")).FullName;
        var link = Path.Combine(folder.Path, "link");
        if (!TryLink(link, target)) return;
        var (database, _) = await SeedAsync(Path.Combine(folder.Path, "clip.mp4"));
        using var _db = database;

        await Assert.ThrowsAsync<InvalidDataException>(() =>
            new ClipFolderExporter(null, new PathResolver(new MediaPathAccessPolicy()))
                .ExportAsync(database.Options, Path.Combine(link, below), "Delivery"));

        Assert.Empty(Directory.EnumerateFileSystemEntries(target));
    }

    [Fact]
    public async Task CopyToFolders_DoesNotReadMediaThroughALinkInsideAnApprovedFolder()
    {
        using var folder = new TempFolder();
        var outside = Directory.CreateDirectory(Path.Combine(folder.Path, "outside")).FullName;
        var approved = Directory.CreateDirectory(Path.Combine(folder.Path, "approved")).FullName;
        var link = Path.Combine(approved, "link");
        if (!TryLink(link, outside)) return;
        var (database, media) = await SeedAsync(Path.Combine(link, "private.mp4"));
        using var _db = database;
        await using var context = new ProductionContext(database.Options);
        var root = Path.GetDirectoryName(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder(
            context.Database.GetConnectionString()).DataSource);
        var policy = new MediaPathAccessPolicy();
        policy.ApproveRoot(approved, root);
        policy.ApproveRoot(approved);
        var output = Path.Combine(folder.Path, "output");

        var result = await new ClipFolderExporter(null, new PathResolver(policy))
            .ExportAsync(database.Options, output, "Delivery");

        Assert.Equal(0, result.CopiedCount);
        Assert.Equal(1, result.ErrorsCount);
        Assert.Empty(Directory.GetFiles(output, "*", SearchOption.AllDirectories));
        Assert.True(File.Exists(media));
    }

    [Fact]
    public async Task Relink_RefusesASearchFolderThatIsALink()
    {
        using var folder = new TempFolder();
        using var database = new TestDatabase();
        var target = Directory.CreateDirectory(Path.Combine(folder.Path, "elsewhere")).FullName;
        var link = Path.Combine(folder.Path, "link");
        if (!TryLink(link, target)) return;

        await Assert.ThrowsAsync<UnauthorizedAccessException>(() =>
            new RelinkService(new PathResolver(new MediaPathAccessPolicy())).PreviewAsync(database.Options, folder.Path, link));
    }
}
