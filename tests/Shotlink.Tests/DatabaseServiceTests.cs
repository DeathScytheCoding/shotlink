using Shotlink.Core.Database;
using Xunit;

namespace Shotlink.Tests;

public class DatabaseServiceTests
{
    [Fact]
    public void GetDatabasePath_ReturnsPathUnderApplicationData_Shotlink()
    {
        // Act
        var path = DatabaseService.GetDatabasePath();

        // Assert: the path lives under the user's ApplicationData/Shotlink folder with the expected file name.
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData);
        Assert.StartsWith(appData, path, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(Path.Combine("Shotlink", "shotlink.db"), path, StringComparison.OrdinalIgnoreCase);
    }
}
