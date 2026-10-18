using Shotlink.Core.Entities;
using Shotlink.Core.ViewModels;
using Xunit;

namespace Shotlink.Tests;

public class ShotItemViewModelTests
{
    [Fact]
    public void Constructor_MapsShotProperties()
    {
        // Arrange
        var shot = new Shot
        {
            Id = Guid.NewGuid(),
            Name = "Hero Shot",
            Status = ShotStatus.InProgress,
        };
        shot.Clips.Add(new ShotClip { ShotId = shot.Id, ClipId = Guid.NewGuid(), Order = 0 });
        shot.Clips.Add(new ShotClip { ShotId = shot.Id, ClipId = Guid.NewGuid(), Order = 1 });

        // Act
        var vm = new ShotItemViewModel(shot);

        // Assert: every display property is mapped from the entity.
        Assert.Equal(shot.Id, vm.ShotId);
        Assert.Equal("Hero Shot", vm.Name);
        Assert.Equal(ShotStatus.InProgress, vm.Status);
        Assert.Equal(2, vm.ClipCount);
        Assert.Null(vm.LastLinkMessage);
    }

    [Fact]
    public void Constructor_MapsNotes_FromEntity()
    {
        // Arrange
        var shot = new Shot
        {
            Id = Guid.NewGuid(),
            Name = "Hero Shot",
            Status = ShotStatus.Missing,
            Notes = "Two takes; use take 2 for the cut.",
        };

        // Act
        var vm = new ShotItemViewModel(shot);

        // Assert: notes round-trip from entity to view model so the UI can display them.
        Assert.Equal("Two takes; use take 2 for the cut.", vm.Notes);
        Assert.True(vm.HasNotes);
    }

    [Fact]
    public void Constructor_SetsHasNotesToFalse_WhenShotHasNoNotes()
    {
        // Arrange: no notes and whitespace-only notes must both hide the notes row in the UI.
        var blank = new Shot { Id = Guid.NewGuid(), Name = "Blank", Notes = null };
        var whitespace = new Shot { Id = Guid.NewGuid(), Name = "Whitespace", Notes = "   " };

        // Act
        var blankVm = new ShotItemViewModel(blank);
        var wsVm = new ShotItemViewModel(whitespace);

        // Assert
        Assert.Null(blankVm.Notes);
        Assert.False(blankVm.HasNotes);
        Assert.False(wsVm.HasNotes);
    }

    [Fact]
    public void ShowStatus_IsFalse_OnlyWhenShotIsLinked()
    {
        // Arrange: a Linked shot must not display status text (the clip count conveys state).
        var linked = new ShotItemViewModel(new Shot { Id = Guid.NewGuid(), Name = "L", Status = ShotStatus.Linked });

        // Act / Assert
        Assert.False(linked.ShowStatus);

        // Every other status keeps its visible status word.
        foreach (var status in Enum.GetValues<ShotStatus>())
        {
            if (status == ShotStatus.Linked)
                continue;

            var vm = new ShotItemViewModel(new Shot { Id = Guid.NewGuid(), Name = "S", Status = status });
            Assert.True(vm.ShowStatus, $"ShowStatus should be true for {status}.");
        }
    }

    [Fact]
    public void ShowStatus_UpdatesWhenStatusChanges()
    {
        // Arrange: shot starts Missing so its status text is visible.
        var vm = new ShotItemViewModel(new Shot { Id = Guid.NewGuid(), Name = "S", Status = ShotStatus.Missing });
        Assert.True(vm.ShowStatus);

        // Act: the first linked clip flips the status to Linked (see ShotListViewModel).
        vm.Status = ShotStatus.Linked;

        // Assert: status text disappears while other state is untouched.
        Assert.False(vm.ShowStatus);
    }

    [Fact]
    public void Constructor_SetsClipCountToZero_WhenShotHasNoClips()
    {
        // Arrange
        var shot = new Shot
        {
            Id = Guid.NewGuid(),
            Name = "Empty Shot",
            Status = ShotStatus.Pending,
        };

        // Act
        var vm = new ShotItemViewModel(shot);

        // Assert: no clips means a zero clip count, not a null or negative value.
        Assert.Equal(0, vm.ClipCount);
        Assert.Equal(shot.Id, vm.ShotId);
        Assert.Equal("Empty Shot", vm.Name);
    }
}
