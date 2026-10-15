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
        Assert.Null(vm.LastDropMessage);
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
