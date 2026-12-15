using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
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

public sealed class FileEntryIsMissingTests : IDisposable
{
    private readonly string _tempDir;

    public FileEntryIsMissingTests()
    {
        _tempDir = Directory.CreateTempSubdirectory().FullName;
        MediaPathAccessPolicy.Shared.ApproveRoot(_tempDir);
        MediaPathAccessPolicy.Shared.ApproveRoot(_tempDir, _tempDir);
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_tempDir, recursive: true);
        }
        catch
        {
            // Best-effort cleanup.
        }
    }

    [Fact]
    public void IsMissing_NullProjectRoot_WithRelativeHint_ReturnsTrue()
    {
        // Arrange: a relative hint exists but the absolute file is absent, and there is no usable
        // project root to resolve it against. This is the regression guard for the null-root guard
        // in FileEntry.IsMissing (before the guard, Path.Combine(null, hint) would mis-report).
        var filePath = Path.Combine(_tempDir, "does-not-exist.mp4");
        var entry = new FileEntry { FilePath = filePath, RelativePathHint = "clip.mp4" };

        // Act
        var missing = entry.IsMissing(projectRoot: null);

        // Assert
        Assert.True(missing);
    }

    [Fact]
    public void IsMissing_ExistingFile_ReturnsFalse()
    {
        // Arrange: the absolute file exists, so it is not missing regardless of the project root.
        var filePath = Path.Combine(_tempDir, "present.mp4");
        File.WriteAllText(filePath, "x");
        var entry = new FileEntry { FilePath = filePath, RelativePathHint = "present.mp4" };

        // Act
        var missing = entry.IsMissing(projectRoot: _tempDir);

        // Assert
        Assert.False(missing);
    }

    [Fact]
    public void IsMissing_NullProjectRoot_WithRelativeHint_AbsolutePathExists_ReturnsFalse()
    {
        // Arrange: an unsaved session has no project root, but the stored absolute FilePath still
        // exists. This is the regression guard for the absolute-path fallback in FileEntry.IsMissing
        // (before the fallback, the null-root guard returned true and hid the media).
        var filePath = Path.Combine(_tempDir, "present.mp4");
        File.WriteAllText(filePath, "x");
        var entry = new FileEntry { FilePath = filePath, RelativePathHint = "clip.mp4" };

        // Act
        var missing = entry.IsMissing(projectRoot: null);

        // Assert
        Assert.False(missing);
    }
}
