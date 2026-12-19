using System.Data.Common;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.Import;
using Shotlink.Core.Projects;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using NSubstitute;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Integration-style unit tests for <see cref="ShotListViewModel"/>. Each test uses an isolated
/// temp SQLite database via <see cref="TestDatabase"/> and asserts on both the in-memory view models
/// and the persisted state, so that status derivation via <see cref="ShotStatusCalculator"/> is
/// verified end-to-end.
/// </summary>
public partial class ShotListViewModelTests
{
    [Fact]
    public async Task CancelledCsvImportDoesNotPersistOrDisplayShots()
    {
        using var database = new TestDatabase();
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "shots.csv");
        await File.WriteAllTextAsync(path, "First,,1\nSecond,,2\n");
        var vm = new ShotListViewModel(database.Options, NullLogger<ShotListViewModel>.Instance);
        using var cancellation = new CancellationTokenSource();
        cancellation.Cancel();

        var result = await vm.ImportShotsFromCsvAsync(path, cancellation.Token);

        Assert.False(result.Success);
        Assert.Contains("cancelled", result.Message);
        Assert.Empty(vm.Shots);
        await using var context = new ProductionContext(database.Options);
        Assert.False(await context.Shots.AnyAsync());
    }

    internal static (TestDatabase db, ShotListViewModel vm) Create()
    {
        var db = new TestDatabase();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);
        return (db, vm);
    }

    [Fact]
    public async Task LinkClipToShotAsync_ReturnsFalse_WhenShotNotFound()
    {
        // Arrange
        var (db, vm) = Create();

        var missingShotId = Guid.NewGuid();
        var clipId = Guid.NewGuid();

        // Act
        var (success, message) = await vm.LinkClipToShotAsync(missingShotId, clipId);

        // Assert
        Assert.False(success);
        Assert.Equal("Shot not found.", message);

        await using var context = new ProductionContext(db.Options);
        Assert.Equal(0, await context.ShotClips.CountAsync());
    }

    [Fact]
    public async Task LinkClipToShotAsync_ReturnsFalse_WhenFileEntryNotFound()
    {
        // Arrange
        var (db, vm) = Create();

        Guid shotId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            context.Shots.Add(shot);
            await context.SaveChangesAsync();
            shotId = shot.Id;
        }

        var missingClipId = Guid.NewGuid();

        // Act
        var (success, message) = await vm.LinkClipToShotAsync(shotId, missingClipId);

        // Assert
        Assert.False(success);
        Assert.Equal("File entry not found.", message);

        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(0, await verify.ShotClips.CountAsync());
    }

    [Fact]
    public async Task LinkClipToShotAsync_ReturnsFalse_WhenAlreadyLinked()
    {
        // Arrange: seed a shot, a clip, and an existing link between them.
        var (db, vm) = Create();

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

        // Act: attempt to link the same pair again.
        var (success, message) = await vm.LinkClipToShotAsync(shotId, clipId);

        // Assert: rejected, and no duplicate row was created.
        Assert.False(success);
        Assert.Equal("This clip is already linked to the shot.", message);

        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(1, await verify.ShotClips.CountAsync());
    }

    [Fact]
    public async Task LinkClipToShotAsync_CreatesShotClip_WithOrderZero_ForFirstClip()
    {
        // Arrange
        var (db, vm) = Create();

        Guid shotId, clipId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(shot);
            context.FileEntries.Add(clip);
            await context.SaveChangesAsync();
            shotId = shot.Id;
            clipId = clip.Id;
        }

        // Act
        var (success, message) = await vm.LinkClipToShotAsync(shotId, clipId);

        // Assert: success with a user-facing message.
        Assert.True(success);
        Assert.Equal("Linked 'clip.mp4' to 'Test Shot'.", message);

        // Assert: a ShotClip was created with Order 0 and the correct endpoints.
        await using var verify = new ProductionContext(db.Options);
        var link = Assert.Single(await verify.ShotClips.ToListAsync());
        Assert.Equal(shotId, link.ShotId);
        Assert.Equal(clipId, link.ClipId);
        Assert.Equal(0, link.Order);
    }

    [Fact]
    public async Task LinkClipToShotAsync_AssignsSequentialOrder_ForMultipleClips()
    {
        // Arrange
        var (db, vm) = Create();

        Guid shotId;
        var clipIds = new List<Guid>();
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            context.Shots.Add(shot);
            for (int i = 0; i < 3; i++)
            {
                var clip = new FileEntry { FileName = $"clip{i}.mp4", FilePath = $"/tmp/clip{i}.mp4" };
                context.FileEntries.Add(clip);
                clipIds.Add(clip.Id);
            }
            await context.SaveChangesAsync();
            shotId = shot.Id;
        }

        // Act: link all three clips in order.
        for (var i = 0; i < 3; i++)
        {
            var (success, _) = await vm.LinkClipToShotAsync(shotId, clipIds[i]);
            Assert.True(success);
        }

        // Assert: orders are 0, 1, 2 in the order they were linked.
        await using var verify = new ProductionContext(db.Options);
        var links = await verify.ShotClips
            .Where(sc => sc.ShotId == shotId)
            .ToListAsync();

        var orders = clipIds
            .Select(id => links.Single(sc => sc.ClipId == id).Order)
            .ToList();
        Assert.Equal(new[] { 0, 1, 2 }, orders);
    }

    [Fact]
    public async Task LinkClipToShotAsync_UpdatesShotViewModel_OnSuccess()
    {
        // Arrange
        var (db, vm) = Create();

        Guid shotId, clipId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(shot);
            context.FileEntries.Add(clip);
            await context.SaveChangesAsync();
            shotId = shot.Id;
            clipId = clip.Id;
        }

        // Load the shot so a ShotItemViewModel exists in the bound collection.
        await vm.LoadShotsAsync();
        var shotVm = Assert.Single(vm.Shots);
        Assert.Equal(0, shotVm.ClipCount);

        // Act
        var (success, message) = await vm.LinkClipToShotAsync(shotId, clipId);
        Assert.True(success);
        Assert.Equal("Linked 'clip.mp4' to 'Test Shot'.", message);

        // Assert: the in-memory view model reflects the new clip and recomputed status.
        Assert.Equal(1, shotVm.ClipCount);
        Assert.Equal(ShotStatus.Complete, shotVm.Status);
    }

    [Fact]
    public async Task LoadShotsAsync_PopulatesShotsCollection_WithClipCounts()
    {
        // Arrange: one shot with no clips, one shot with a single clip.
        var (db, vm) = Create();

        Guid emptyShotId, linkedShotId;
        await using (var context = new ProductionContext(db.Options))
        {
            var empty = new Shot { Name = "Empty Shot" };
            var linked = new Shot { Name = "Linked Shot" };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(empty);
            context.Shots.Add(linked);
            context.FileEntries.Add(clip);
            await context.SaveChangesAsync();

            context.ShotClips.Add(new ShotClip { ShotId = linked.Id, ClipId = clip.Id, Order = 0 });
            await context.SaveChangesAsync();

            emptyShotId = empty.Id;
            linkedShotId = linked.Id;
        }

        var captured = new List<string>();
        vm.StatusChanged += captured.Add;

        // Act
        await vm.LoadShotsAsync();

        // Assert: both shots are present with correct data and the load status is raised.
        Assert.Equal(2, vm.Shots.Count);
        Assert.True(vm.HasShots);
        Assert.Equal("Loaded 2 shot(s).", captured[^1]);

        var emptyVm = vm.Shots.Single(s => s.ShotId == emptyShotId);
        Assert.Equal("Empty Shot", emptyVm.Name);
        Assert.Equal(0, emptyVm.ClipCount);

        var linkedVm = vm.Shots.Single(s => s.ShotId == linkedShotId);
        Assert.Equal("Linked Shot", linkedVm.Name);
        Assert.Equal(1, linkedVm.ClipCount);
    }

    [Fact]
    public async Task LoadShotsAsync_SetsEmptyState_WhenNoShotsExist()
    {
        // Arrange
        var (db, vm) = Create();

        var captured = new List<string>();
        vm.StatusChanged += captured.Add;

        // Act
        await vm.LoadShotsAsync();

        // Assert: empty-state indicators are set and the status is raised.
        Assert.Empty(vm.Shots);
        Assert.False(vm.HasShots);
        Assert.Equal("No shots yet.", captured[^1]);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task LoadShotsAsync_ResetsIsLoading_Finally_WhenLoadSucceeds()
    {
        // Arrange
        var (db, vm) = Create();
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Test Shot" });
            await context.SaveChangesAsync();
        }

        // Act
        Assert.False(vm.IsLoading);
        await vm.LoadShotsAsync();

        // Assert: the load-populated the collection and the re-entry guard reset
        // IsLoading back to false in the finally block.
        Assert.Single(vm.Shots);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task LoadShotsAsync_ResetsIsLoading_Finally_WhenLoadThrows()
    {
        // Arrange
        var brokenVm = new ShotListViewModel(GetInvalidOptions(), NullLogger<ShotListViewModel>.Instance);
        var captured = new List<string>();
        brokenVm.StatusChanged += captured.Add;

        // Act: the in-memory store has no schema, so the query fails after context creation.
        Assert.False(brokenVm.IsLoading);
        // A load failure must NOT throw (the caller awaits this directly); it logs and surfaces an
        // error status instead.
        await brokenVm.LoadShotsAsync();

        // Assert: even on failure, the guard resets IsLoading in the finally block, and the error
        // was surfaced through the status channel rather than thrown.
        Assert.False(brokenVm.IsLoading);
        Assert.Single(captured);
        Assert.Contains(captured, m => m.Contains("Failed to load shots"));
    }

    private static DbContextOptions<ProductionContext> GetInvalidOptions()
    {
        var builder = new DbContextOptionsBuilder<ProductionContext>();
        builder.UseSqlite("Data Source=:memory:");
        return builder.Options;
    }

    [Fact]
    public async Task CreateShotAsync_CreatesNewShotAndUpdatesViewModel()
    {
        // Arrange
        var (db, vm) = Create();

        var captured = new List<string>();
        vm.StatusChanged += captured.Add;

        // Act: the 3-argument signature now requires a minimum (null = none).
        var (success, message) = await vm.CreateShotAsync("Test Shot", "Some notes", null);

        // Assert: success and database row created
        Assert.True(success);
        Assert.Equal("Shot created successfully.", message);

        await using var context = new ProductionContext(db.Options);
        var shot = await context.Shots.FirstOrDefaultAsync(s => s.Name == "Test Shot");
        Assert.NotNull(shot);
        Assert.Equal("Some notes", shot.Notes);
        Assert.Equal(ShotStatus.Missing, shot.Status);
        Assert.Null(shot.MinimumClipsWanted);

        // Assert: view model updated in memory and the creation status is raised.
        Assert.Single(vm.Shots);
        Assert.True(vm.HasShots);
        Assert.Equal("Created shot 'Test Shot'.", captured[^1]);
    }

    [Fact]
    public async Task CreateShotAsync_StoresMinimumAndRejectsNegative()
    {
        var (db, vm) = Create();

        // A valid minimum is stored on the new shot.
        var (success, _) = await vm.CreateShotAsync("Min Shot", null, 3);
        Assert.True(success);

        await using var context = new ProductionContext(db.Options);
        var minShot = await context.Shots.SingleAsync(s => s.Name == "Min Shot");
        Assert.Equal(3, minShot.MinimumClipsWanted);

        // A negative minimum is rejected with a user-facing message.
        var (badSuccess, badMessage) = await vm.CreateShotAsync("Bad Shot", null, -1);
        Assert.False(badSuccess);
        Assert.Equal("Minimum clips wanted must be zero or greater.", badMessage);

        await using var verify = new ProductionContext(db.Options);
        Assert.Null(await verify.Shots.FirstOrDefaultAsync(s => s.Name == "Bad Shot"));
    }

    [Fact]
    public async Task CreateShotAsync_StoresNullNotesWhenBlank()
    {
        // Arrange
        var (db, vm) = Create();

        // Act
        var (success, _) = await vm.CreateShotAsync("Test Shot", null, null);

        // Assert
        Assert.True(success);

        await using var context = new ProductionContext(db.Options);
        var shot = await context.Shots.FirstOrDefaultAsync(s => s.Name == "Test Shot");
        Assert.NotNull(shot);
        Assert.Null(shot.Notes);
    }

    [Fact]
    public async Task LoadShotsAsync_DisplaysCalculatedStatusWithoutChangingStoredStatus()
    {
        // Arrange: seed a shot whose persisted status (Missing) is wrong for its actual clip count.
        var (db, vm) = Create();

        Guid shotId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Stale Shot", Status = ShotStatus.Missing };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(shot);
            context.FileEntries.Add(clip);

            // Seed a link directly in the DB, bypassing the VM.
            context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = clip.Id, Order = 0 });
            await context.SaveChangesAsync();

            shotId = shot.Id;
        }

        // Act: load shots — the view should derive status without persisting a repair.
        await vm.LoadShotsAsync();

        // A fresh context sees the original stored status.
        await using var verify = new ProductionContext(db.Options);
        var dbShot = await verify.Shots.SingleAsync(s => s.Id == shotId);
        Assert.Equal(ShotStatus.Missing, dbShot.Status);

        // Assert: VM reflects the healed state.
        var shotVm = vm.Shots.Single(s => s.ShotId == shotId);
        Assert.Equal(1, shotVm.ClipCount);
        Assert.Equal(ShotStatus.Complete, shotVm.Status);
    }

    [Fact]
    public async Task LoadShotsAsync_DisplaysCalculatedIncompleteStatusWithoutChangingStoredStatus()
    {
        // Arrange: a shot with an explicit minimum and fewer clips than required; status is stale.
        var (db, vm) = Create();

        Guid shotId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Incomplete Shot", Status = ShotStatus.Complete, MinimumClipsWanted = 3 };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(shot);
            context.FileEntries.Add(clip);

            context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = clip.Id, Order = 0 });
            await context.SaveChangesAsync();

            shotId = shot.Id;
        }

        // Act
        await vm.LoadShotsAsync();

        // The stored value remains untouched while the displayed status is calculated.
        await using var verify = new ProductionContext(db.Options);
        var dbShot = await verify.Shots.SingleAsync(s => s.Id == shotId);
        Assert.Equal(ShotStatus.Complete, dbShot.Status);

        var shotVm = vm.Shots.Single(s => s.ShotId == shotId);
        Assert.True(shotVm.HasMinimum);
        Assert.Equal(3, shotVm.MinimumClipsWanted);
        Assert.Equal(ShotStatus.Incomplete, shotVm.Status);
    }

    [Fact]
    public async Task UpdateShotAsync_UpdatesFieldsAndRecomputesStatus()
    {
        // Arrange: a shot with one clip and a minimum of 1 (currently Complete).
        var (db, vm) = Create();

        Guid shotId;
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
        }

        // Load so the in-memory view model exists.
        await vm.LoadShotsAsync();

        // Act: raise the minimum above the current clip count -> status should drop to Incomplete.
        var (success, message) = await vm.UpdateShotAsync(shotId, "Renamed Shot", null, 3);
        Assert.True(success);
        Assert.Equal("Shot updated.", message);

        // Assert: fields persisted and status recomputed via the calculator.
        await using var verify = new ProductionContext(db.Options);
        var dbShot = await verify.Shots.SingleAsync(s => s.Id == shotId);
        Assert.Equal("Renamed Shot", dbShot.Name);
        Assert.Equal(3, dbShot.MinimumClipsWanted);
        Assert.Equal(ShotStatus.Incomplete, dbShot.Status);

        // Assert: in-memory view model updated.
        var shotVm = vm.Shots.Single(s => s.ShotId == shotId);
        Assert.Equal("Renamed Shot", shotVm.Name);
        Assert.True(shotVm.HasMinimum);
        Assert.Equal(ShotStatus.Incomplete, shotVm.Status);
    }

    [Fact]
    public async Task UpdateShotAsync_ReturnsFalse_WhenShotNotFound()
    {
        var (db, vm) = Create();

        var (success, message) = await vm.UpdateShotAsync(Guid.NewGuid(), "Ghost", null, null);

        Assert.False(success);
        Assert.Equal("Shot not found.", message);
    }

    [Fact]
    public async Task UpdateShotAsync_RejectsNegativeMinimum()
    {
        var (db, vm) = Create();

        Guid shotId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            context.Shots.Add(shot);
            await context.SaveChangesAsync();
            shotId = shot.Id;
        }

        var (success, message) = await vm.UpdateShotAsync(shotId, "Test Shot", null, -2);

        Assert.False(success);
        Assert.Equal("Minimum clips wanted must be zero or greater.", message);
    }

    [Fact]
    public async Task UnlinkClipFromShotAsync_RemovesLinkAndRecomputesStatus()
    {
        // Arrange: a shot with two clips.
        var (db, vm) = Create();

        Guid shotId, clipToKeepId, clipToRemoveId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            var keep = new FileEntry { FileName = "keep.mp4", FilePath = "/tmp/keep.mp4" };
            var remove = new FileEntry { FileName = "remove.mov", FilePath = "/tmp/remove.mov" };
            context.Shots.Add(shot);
            context.FileEntries.AddRange(keep, remove);
            await context.SaveChangesAsync();

            context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = keep.Id, Order = 0 });
            context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = remove.Id, Order = 1 });
            await context.SaveChangesAsync();

            shotId = shot.Id;
            clipToKeepId = keep.Id;
            clipToRemoveId = remove.Id;
        }

        await vm.LoadShotsAsync();
        var shotVm = Assert.Single(vm.Shots);
        Assert.Equal(2, shotVm.ClipCount);

        // Act: unlink one clip.
        var (success, message) = await vm.UnlinkClipFromShotAsync(shotId, clipToRemoveId);
        Assert.True(success);
        Assert.Equal("Clip unlinked.", message);

        // Assert: the ShotClip row is gone but both FileEntries are preserved (Restrict).
        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(1, await verify.ShotClips.CountAsync());
        Assert.Equal(2, await verify.FileEntries.CountAsync());

        // Assert: in-memory view model reflects the removal and recomputed status.
        Assert.Equal(1, shotVm.ClipCount);
        Assert.Single(shotVm.LinkedClips.Where(c => c.ClipId == clipToKeepId).ToList());
    }

    [Fact]
    public async Task UnlinkClipFromShotAsync_ReturnsFalse_WhenNotLinked()
    {
        var (db, vm) = Create();

        Guid shotId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Test Shot" };
            context.Shots.Add(shot);
            await context.SaveChangesAsync();
            shotId = shot.Id;
        }

        // Act: attempt to unlink a clip that is not linked.
        var (success, message) = await vm.UnlinkClipFromShotAsync(shotId, Guid.NewGuid());

        // Assert
        Assert.False(success);
        Assert.Equal("Clip is not linked to this shot.", message);
    }

    private sealed class BlockingReaderInterceptor : DbCommandInterceptor
    {
        private readonly TaskCompletionSource _started = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private readonly TaskCompletionSource _release = new(TaskCreationOptions.RunContinuationsAsynchronously);
        private int _hasBlocked;

        public Task Started => _started.Task;
        public void Release() => _release.TrySetResult();

        public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command,
            CommandEventData eventData,
            InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            if (Interlocked.Exchange(ref _hasBlocked, 1) == 0)
            {
                _started.TrySetResult();
                await _release.Task.WaitAsync(cancellationToken);
            }
            return result;
        }
    }

    [Fact]
    public async Task OpenClipFolderAsync_DoesNotRevealPreviousProjectAfterSwitch()
    {
        using var oldDatabase = new TestDatabase();
        using var newDatabase = new TestDatabase();
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "clip.mp4");
        await File.WriteAllTextAsync(path, "fixture");
        var entry = new FileEntry { FileName = "clip.mp4", FilePath = path };
        await using (var context = new ProductionContext(oldDatabase.Options))
        {
            context.FileEntries.Add(entry);
            await context.SaveChangesAsync();
        }
        var interceptor = new BlockingReaderInterceptor();
        var options = new DbContextOptionsBuilder<ProductionContext>(oldDatabase.Options)
            .AddInterceptors(interceptor).Options;
        var policy = new MediaPathAccessPolicy();
        policy.ApproveFile(path);
        var vm = new ShotListViewModel(options, NullLogger<ShotListViewModel>.Instance,
            pathResolver: new PathResolver(policy));
        string? revealed = null;
        vm.RevealFile = value => revealed = value;

        var opening = Task.Run(() => vm.OpenClipFolderAsync(entry.Id));
        await interceptor.Started.WaitAsync(TimeSpan.FromSeconds(10));
        vm.DbOptions = newDatabase.Options;
        interceptor.Release();

        Assert.False(await opening);
        Assert.Null(revealed);
    }

    [Fact]
    public async Task CreateShotAsync_CompletedAfterSwitchDoesNotModifyNewProjectView()
    {
        using var oldDatabase = new TestDatabase();
        using var newDatabase = new TestDatabase();
        var interceptor = new BlockingReaderInterceptor();
        var options = new DbContextOptionsBuilder<ProductionContext>(oldDatabase.Options)
            .AddInterceptors(interceptor).Options;
        var vm = new ShotListViewModel(options, NullLogger<ShotListViewModel>.Instance);
        var creating = Task.Run(() => vm.CreateShotAsync("Old project shot", null, null));
        await interceptor.Started.WaitAsync(TimeSpan.FromSeconds(10));
        vm.DbOptions = newDatabase.Options;
        await vm.LoadShotsAsync();
        interceptor.Release();

        Assert.True((await creating).Success);
        Assert.Empty(vm.Shots);
        await using var oldContext = new ProductionContext(oldDatabase.Options);
        Assert.Equal("Old project shot", (await oldContext.Shots.SingleAsync()).Name);
    }

    [Fact]
    public async Task NewProjectLoadWinsWhenPreviousShotLoadFinishesLate()
    {
        // Arrange: block the old project's read while starting a new project's read.
        var (db, _) = Create();

        Guid shotId;
        await using (var context = new ProductionContext(db.Options))
        {
            var shot = new Shot { Name = "Stale Shot", Status = ShotStatus.Missing };
            var clip = new FileEntry { FileName = "clip.mp4", FilePath = "/tmp/clip.mp4" };
            context.Shots.Add(shot);
            context.FileEntries.Add(clip);
            context.ShotClips.Add(new ShotClip { ShotId = shot.Id, ClipId = clip.Id, Order = 0 });
            await context.SaveChangesAsync();
            shotId = shot.Id;
        }

        using var newDatabase = new TestDatabase();
        var newShot = new Shot { Name = "New project shot", Status = ShotStatus.Missing };
        await using (var context = new ProductionContext(newDatabase.Options))
        {
            context.Shots.Add(newShot);
            await context.SaveChangesAsync();
        }

        var interceptor = new BlockingReaderInterceptor();
        var options = new DbContextOptionsBuilder<ProductionContext>(db.Options)
            .AddInterceptors(interceptor)
            .Options;
        var vm = new ShotListViewModel(options, NullLogger<ShotListViewModel>.Instance);
        var first = Task.Run(vm.LoadShotsAsync);
        await interceptor.Started;
        vm.DbOptions = newDatabase.Options;
        var second = Task.Run(vm.LoadShotsAsync);
        await second;
        Assert.Equal(newShot.Id, Assert.Single(vm.Shots).ShotId);

        interceptor.Release();
        await first;

        var shotVm = vm.Shots.Single();
        Assert.Equal(newShot.Id, shotVm.ShotId);
        Assert.DoesNotContain(vm.Shots, s => s.ShotId == shotId);
        Assert.False(vm.IsLoading);
    }

    [Fact]
    public async Task BulkLoadAndImportApplyTheActiveFilterOncePerOperation()
    {
        var (db, vm) = Create();
        using var folder = new TempFolder();
        var csvPath = Path.Combine(folder.Path, "shots.csv");
        await File.WriteAllLinesAsync(csvPath, Enumerable.Range(1, 32).Select(i => $"Match {i},,"));
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.AddRange(new Shot { Name = "Existing match" }, new Shot { Name = "Hidden" });
            await context.SaveChangesAsync();
        }

        vm.SearchQuery = "match";
        var resets = 0;
        var additions = 0;
        vm.FilteredShots.CollectionChanged += (_, e) =>
        {
            if (e.Action == System.Collections.Specialized.NotifyCollectionChangedAction.Reset)
                resets++;
            additions += e.NewItems?.Count ?? 0;
        };

        await vm.LoadShotsAsync();
        Assert.Single(vm.FilteredShots);
        Assert.Equal(1, resets);
        Assert.Equal(1, additions);

        var imported = await vm.ImportShotsFromCsvAsync(csvPath);
        Assert.True(imported.Success, imported.Message);
        Assert.Equal(34, vm.Shots.Count);
        Assert.Equal(33, vm.FilteredShots.Count);
        Assert.Equal(2, resets);
        Assert.Equal(34, additions);
    }

    [Fact]
    public async Task ImportShotsFromCsvAsync_AppendsRowsInCsvOrder()
    {
        // Arrange: seed two existing shots.
        var (db, vm) = Create();
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "Existing 1" });
            context.Shots.Add(new Shot { Name = "Existing 2" });
            await context.SaveChangesAsync();
        }

        await vm.LoadShotsAsync();

        using var folder = new TempFolder();
        var csvPath = Path.Combine(folder.Path, "shots.csv");
        await File.WriteAllTextAsync(csvPath, "Alpha,,\nBeta,notes,3\nGamma,,\n");

        // Act
        var (success, message) = await vm.ImportShotsFromCsvAsync(csvPath);

        // Assert: success and the batch appended in CSV order after the existing two.
        Assert.True(success);
        Assert.Equal("Imported 3 shot(s).", message);

        var ordered = vm.Shots.Select(s => s.Name).ToList();
        Assert.Equal(new[] { "Existing 1", "Existing 2", "Alpha", "Beta", "Gamma" }, ordered);

        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(5, await verify.Shots.CountAsync());
    }

    [Fact]
    public async Task ImportShotsFromCsvAsync_SkipsDuplicates()
    {
        // Arrange: seed a shot named "A".
        var (db, vm) = Create();
        await using (var context = new ProductionContext(db.Options))
        {
            context.Shots.Add(new Shot { Name = "A" });
            await context.SaveChangesAsync();
        }

        await vm.LoadShotsAsync();

        using var folder = new TempFolder();
        var csvPath = Path.Combine(folder.Path, "shots.csv");
        await File.WriteAllTextAsync(csvPath, "A,,\nA,,\nB,,\n");

        // Act
        var (success, message) = await vm.ImportShotsFromCsvAsync(csvPath);

        // Assert: only "B" imported; 2 duplicates skipped.
        Assert.True(success);
        Assert.Equal("Imported 1 shot(s); skipped 2 duplicate(s).", message);
        Assert.Single(vm.Shots, s => s.Name == "B");
        Assert.Single(vm.Shots, s => s.Name == "A"); // only the seeded "A"; both CSV "A" rows skipped

        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(2, await verify.Shots.CountAsync()); // seeded "A" + imported "B"
    }

    [Fact]
    public async Task ImportShotsFromCsvAsync_ReturnsFalse_OnMalformedRow()
    {
        // Arrange: a CSV with a row that has only two fields.
        var (db, vm) = Create();

        using var folder = new TempFolder();
        var csvPath = Path.Combine(folder.Path, "shots.csv");
        await File.WriteAllTextAsync(csvPath, "Alpha,,\nBeta,notes\n");

        // Act
        var (success, message) = await vm.ImportShotsFromCsvAsync(csvPath);

        // Assert: failure, nothing persisted.
        Assert.False(success);
        Assert.NotNull(message);

        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(0, await verify.ShotClips.CountAsync());
        Assert.Equal(0, await verify.Shots.CountAsync());
    }

    [Fact]
    public async Task ImportShotsFromCsvAsync_PersistsAndMarksDirty()
    {
        // Arrange: a project service to observe MarkDirty.
        var db = new TestDatabase();
        var projectService = Substitute.For<IProjectService>();
        var vm = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance, projectService);

        using var folder = new TempFolder();
        var csvPath = Path.Combine(folder.Path, "shots.csv");
        await File.WriteAllTextAsync(csvPath, "Alpha,,\nBeta,,\n");

        // Act
        var (success, _) = await vm.ImportShotsFromCsvAsync(csvPath);

        // Assert: success, project marked dirty, rows persisted.
        Assert.True(success);
        projectService.Received(1).MarkDirty();

        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(2, await verify.Shots.CountAsync());
    }

    [Fact]
    public async Task ImportShotsFromCsvAsync_ReturnsFalse_OnEmptyFile()
    {
        // Arrange.
        var (db, vm) = Create();

        using var folder = new TempFolder();
        var csvPath = Path.Combine(folder.Path, "shots.csv");
        await File.WriteAllTextAsync(csvPath, "\n\n");

        // Act
        var (success, message) = await vm.ImportShotsFromCsvAsync(csvPath);

        // Assert.
        Assert.False(success);
        Assert.Contains("no shots", message);
    }
}
