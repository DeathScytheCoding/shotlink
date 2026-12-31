using Microsoft.EntityFrameworkCore;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests.Projects;

public class RelinkServiceTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "relink-" + Guid.NewGuid());
    private readonly TestDatabase _db = new();

    public RelinkServiceTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        _db.Dispose();
        if (Directory.Exists(_root)) Directory.Delete(_root, true);
    }

    private string Touch(string rel, string content = "x")
    {
        var p = Path.Combine(_root, rel);
        Directory.CreateDirectory(Path.GetDirectoryName(p)!);
        File.WriteAllText(p, content);
        return p;
    }

    private async Task<(Guid matched, Guid ambiguous, Guid unmatched, Guid shotId)> SeedAsync()
    {
        await using var context = new ProductionContext(_db.Options);
        var gone = Path.Combine(_root, "old-location");
        var a = new FileEntry { FileName = "a.mp4", FilePath = Path.Combine(gone, "a.mp4") };
        var b = new FileEntry { FileName = "b.mp4", FilePath = Path.Combine(gone, "b.mp4") };
        var c = new FileEntry { FileName = "c.mp4", FilePath = Path.Combine(gone, "c.mp4") };
        var shot = new Shot { Name = "S" };
        context.AddRange(a, b, c, shot);
        await context.SaveChangesAsync();
        context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = a.Id });
        await context.SaveChangesAsync();
        return (a.Id, b.Id, c.Id, shot.Id);
    }

    [Fact]
    public async Task Preview_ClassifiesMatchedAmbiguousUnmatched_WithoutChangingAnything()
    {
        var (a, b, c, _) = await SeedAsync();
        Touch("new/a.mp4"); Touch("new/b.mp4"); Touch("new/sub/b.mp4");

        var proposals = await new RelinkService().PreviewAsync(_db.Options, null, Path.Combine(_root, "new"));

        Assert.Equal(RelinkMatchKind.Matched, proposals.Single(p => p.FileId == a).Kind);
        Assert.Equal(RelinkMatchKind.Ambiguous, proposals.Single(p => p.FileId == b).Kind);
        Assert.Equal(RelinkMatchKind.Unmatched, proposals.Single(p => p.FileId == c).Kind);

        await using var verify = new ProductionContext(_db.Options);
        Assert.Contains("old-location", (await verify.FileEntries.FindAsync(a))!.FilePath);
    }

    [Fact]
    public async Task Preview_DoesNotGrantAccessToSearchFolder()
    {
        var (id, _, _, _) = await SeedAsync();
        var target = Touch("new/a.mp4");
        var resolver = new PathResolver(new MediaPathAccessPolicy());
        var searchFolder = Path.GetDirectoryName(target)!;
        var service = new RelinkService(resolver);

        var proposals = await service.PreviewAsync(_db.Options, _root, searchFolder);

        Assert.Contains(Path.GetFullPath(target), proposals.Single(proposal => proposal.FileId == id).Candidates);
        Assert.False(resolver.AccessPolicy.IsApproved(target, _root));
    }

    [Fact]
    public async Task Apply_UpdatesPath_PreservesIdentityAndShotLinks()
    {
        var (a, _, _, shotId) = await SeedAsync();
        var target = Touch("new/a.mp4", "12345");

        var applied = await new RelinkService().ApplyAsync(_db.Options, _root, new Dictionary<Guid, string> { [a] = target });

        Assert.Equal(new[] { a }, applied);
        await using var verify = new ProductionContext(_db.Options);
        var entry = await verify.FileEntries.SingleAsync(e => e.Id == a);
        Assert.Equal(Path.GetFullPath(target), entry.FilePath);
        Assert.Equal(5, entry.FileSize);
        Assert.Equal("new/a.mp4", entry.RelativePathHint);
        Assert.False(entry.IsMissing(_root));
        Assert.Single(verify.ShotClips.Where(sc => sc.ShotId == shotId && sc.ClipId == a));
    }

    [Fact]
    public async Task Apply_CaseOnlyTargetVariantsRequireUniqueAssignment()
    {
        var (a, b, _, _) = await SeedAsync();
        var target = Touch("new/clip.mp4");
        var variant = Path.Combine(Path.GetDirectoryName(target)!, "CLIP.MP4");
        var applied = await new RelinkService().ApplyAsync(_db.Options, _root,
            new Dictionary<Guid, string> { [a] = target, [b] = variant });

        Assert.Empty(applied);
        await using var verify = new ProductionContext(_db.Options);
        Assert.NotEqual(target, (await verify.FileEntries.FindAsync(a))!.FilePath);
        Assert.NotEqual(variant, (await verify.FileEntries.FindAsync(b))!.FilePath);
    }

    [Fact]
    public async Task Apply_SkipsMissingTargets()
    {
        var (a, _, _, _) = await SeedAsync();
        var applied = await new RelinkService().ApplyAsync(_db.Options, null,
            new Dictionary<Guid, string> { [a] = Path.Combine(_root, "nope.mp4") });
        Assert.Empty(applied);
    }

    [Fact]
    public async Task SharedReplacement_RequiresAnExplicitUniqueAssignment()
    {
        var (a, b, _, _) = await SeedAsync();
        var competing = new FileEntry
        {
            FileName = "A.mp4",
            FilePath = Path.Combine(_root, "other-location", "A.mp4"),
        };
        await using (var seed = new ProductionContext(_db.Options))
        {
            seed.FileEntries.Add(competing);
            await seed.SaveChangesAsync();
        }

        var target = Path.GetFullPath(Touch("new/a.mp4"));
        var independent = Touch("new/b.mp4");
        var service = new RelinkService();
        var proposals = await service.PreviewAsync(_db.Options, _root, Path.Combine(_root, "new"));
        foreach (var id in new[] { a, competing.Id })
        {
            var proposal = proposals.Single(p => p.FileId == id);
            Assert.Equal(RelinkMatchKind.Ambiguous, proposal.Kind);
            Assert.Equal(target, Assert.Single(proposal.Candidates));
        }

        var applied = await service.ApplyAsync(_db.Options, _root, new Dictionary<Guid, string>
        {
            [a] = target,
            [competing.Id] = Path.Combine(Path.GetDirectoryName(target)!, ".", Path.GetFileName(target)),
            [b] = independent,
        });
        Assert.Equal(new[] { b }, applied);

        var chosen = await service.ApplyAsync(_db.Options, _root, new Dictionary<Guid, string> { [competing.Id] = target });
        Assert.Equal(new[] { competing.Id }, chosen);
        var later = await service.PreviewAsync(_db.Options, _root, Path.Combine(_root, "new"));
        Assert.Equal(RelinkMatchKind.Unmatched, later.Single(p => p.FileId == a).Kind);

        await using var verify = new ProductionContext(_db.Options);
        Assert.True((await verify.FileEntries.FindAsync(a))!.IsMissing(_root));
        Assert.Equal(target, (await verify.FileEntries.FindAsync(competing.Id))!.FilePath);
    }
}
