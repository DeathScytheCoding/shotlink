using Shotlink.Core.Entities;
using Xunit;

namespace Shotlink.Tests;

public class EntityConstructorTests
{
    [Fact]
    public void FileEntry_Constructor_GeneratesUniqueNonDefaultGuid()
    {
        // Act
        var a = new FileEntry();
        var b = new FileEntry();

        // Assert: identity is a real, unique Guid rather than the default (empty) value.
        Assert.NotEqual(Guid.Empty, a.Id);
        Assert.NotEqual(Guid.Empty, b.Id);
        Assert.NotEqual(a.Id, b.Id);
    }

    [Fact]
    public void Shot_Constructor_GeneratesNonDefaultGuid_AndSetsCreatedAt()
    {
        // Arrange
        var before = DateTime.UtcNow;

        // Act
        var shot = new Shot();

        var after = DateTime.UtcNow;

        // Assert: identity is non-default and the creation timestamp is set to "now" (UTC).
        Assert.NotEqual(Guid.Empty, shot.Id);
        Assert.InRange(shot.CreatedAt, before, after);
    }
}
