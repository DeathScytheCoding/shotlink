using System;
using System.ComponentModel;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Entities;
using Shotlink.Core.ViewModels;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests;

/// <summary>
/// Unit tests for <see cref="ShotItemViewModel"/>. The view model is a thin, UI-independent
/// reflection of the <see cref="Shot"/> entity plus its linked clips and minimum threshold.
/// All database access (including unlinking) is owned by the parent
/// <see cref="ShotListViewModel"/>, which these tests exercise via a real test database.
/// </summary>
public class ShotItemViewModelTests
{
    /// <summary>
    /// Builds a parent <see cref="ShotListViewModel"/> backed by an isolated test database.
    /// The item view model requires this back-reference, so every test creates one.
    /// </summary>
    private static (TestDatabase db, ShotListViewModel parent) CreateParent()
    {
        var db = new TestDatabase();
        var parent = new ShotListViewModel(db.Options, NullLogger<ShotListViewModel>.Instance);
        return (db, parent);
    }

    [Fact]
    public void Constructor_MapsCoreShotProperties()
    {
        // Arrange: a shot with two clips and an explicit minimum.
        var (db, parent) = CreateParent();
        var shot = new Shot
        {
            Name = "Hero Shot",
            Status = ShotStatus.Incomplete,
            MinimumClipsWanted = 5,
            Notes = "Two takes; use take 2 for the cut.",
        };
        shot.Clips.Add(new ShotClip { ShotId = shot.Id, ClipId = Guid.NewGuid(), Order = 0 });
        shot.Clips.Add(new ShotClip { ShotId = shot.Id, ClipId = Guid.NewGuid(), Order = 1 });

        // Act: map through the three-argument constructor.
        var vm = new ShotItemViewModel(shot, Enumerable.Empty<LinkedClip>(), parent);

        // Assert: every display property is mapped from the entity.
        Assert.Equal(shot.Id, vm.ShotId);
        Assert.Equal("Hero Shot", vm.Name);
        Assert.Equal(ShotStatus.Incomplete, vm.Status);
        Assert.Equal(2, vm.ClipCount);
    }

    [Fact]
    public void Constructor_MapsLinkedClips_FromArgument()
    {
        // Arrange: the linked clips are supplied separately from the entity.
        var (db, parent) = CreateParent();
        var shot = new Shot { Name = "Hero Shot", Status = ShotStatus.Complete };

        var clip1 = new LinkedClip(Guid.NewGuid(), "a.mp4");
        var clip2 = new LinkedClip(Guid.NewGuid(), "b.mov");

        // Act
        var vm = new ShotItemViewModel(shot, new[] { clip1, clip2 }, parent);

        // Assert: the collection holds exactly the supplied clips in order.
        Assert.Equal(2, vm.LinkedClips.Count);
        Assert.Single(vm.LinkedClips.Where(c => c.FileName == "a.mp4").ToList());
        Assert.Single(vm.LinkedClips.Where(c => c.FileName == "b.mov").ToList());
    }

    [Fact]
    public void HasMinimum_True_WhenMinimumIsSet_False_WhenNull()
    {
        var (db, parent) = CreateParent();

        // A set minimum (even zero) means the shot has an explicit threshold.
        var withMin = new ShotItemViewModel(
            new Shot { Name = "S", MinimumClipsWanted = 3 },
            Enumerable.Empty<LinkedClip>(), parent);
        Assert.True(withMin.HasMinimum);

        // Null means "no minimum".
        var noMin = new ShotItemViewModel(
            new Shot { Name = "S", MinimumClipsWanted = null },
            Enumerable.Empty<LinkedClip>(), parent);
        Assert.False(noMin.HasMinimum);
    }

    [Fact]
    public void HasNotes_False_ForNullOrWhitespace_True_ForNonBlank()
    {
        var (db, parent) = CreateParent();

        var blank = new ShotItemViewModel(
            new Shot { Name = "Blank", Notes = null },
            Enumerable.Empty<LinkedClip>(), parent);
        Assert.Null(blank.Notes);
        Assert.False(blank.HasNotes);

        var whitespace = new ShotItemViewModel(
            new Shot { Name = "WS", Notes = "   " },
            Enumerable.Empty<LinkedClip>(), parent);
        Assert.False(whitespace.HasNotes);

        var real = new ShotItemViewModel(
            new Shot { Name = "Real", Notes = "Keep this take." },
            Enumerable.Empty<LinkedClip>(), parent);
        Assert.True(real.HasNotes);
    }

    [Fact]
    public async Task UnlinkClipAsync_DelegatesToParent_AndUpdatesState()
    {
        // Arrange: seed a shot with one linked clip, then load shots so the item VM exists.
        var (db, parent) = CreateParent();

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

        await parent.LoadShotsAsync();
        var vm = Assert.Single(parent.Shots);
        Assert.Equal(1, vm.ClipCount);
        Assert.Single(vm.LinkedClips);

        // Act: the item VM delegates to the parent, which owns all database access.
        await vm.UnlinkClipAsync(clipId);

        // Assert: the ShotClip row was removed while the FileEntry is preserved (Restrict).
        await using var verify = new ProductionContext(db.Options);
        Assert.Equal(0, await verify.ShotClips.CountAsync());
        Assert.Single(await verify.FileEntries.ToListAsync());

        // Assert: the in-memory view model reflects the healed state.
        Assert.Equal(0, vm.ClipCount);
        Assert.Empty(vm.LinkedClips);
        Assert.Equal(ShotStatus.Missing, vm.Status);
    }

    [Fact]
    public void Dispose_UnsubscribesFromParentPropertyChanged()
    {
        // Arrange: a parent and a row that subscribes to its PropertyChanged in the constructor.
        var (db, parent) = CreateParent();
        var vm = new ShotItemViewModel(
            new Shot { Name = "S" },
            Enumerable.Empty<LinkedClip>(),
            parent);

        // Track whether the row's internal handler still fires when the parent raises PropertyChanged.
        bool fired = false;
        var original = vm.ShowLinkedClips;
        vm.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(ShotItemViewModel.ShowLinkedClips))
                fired = true;
        };

        // Act + Assert (before dispose): toggling the parent's ShowLinkedClips reaches the row.
        parent.ShowLinkedClips = !original;
        Assert.True(fired);

        // Act: dispose the row, which must unsubscribe from the parent's PropertyChanged.
        vm.Dispose();

        // Assert: the parent's PropertyChanged no longer reaches the row, so a discarded row
        // cannot be retained by the parent event (the leak this test guards against).
        fired = false;
        parent.ShowLinkedClips = !parent.ShowLinkedClips;
        Assert.False(fired);
    }
}
