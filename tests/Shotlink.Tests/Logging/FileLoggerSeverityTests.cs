using Microsoft.Extensions.Logging;
using Shotlink.Core.Logging;
using Shotlink.Tests.Helpers;
using Xunit;

namespace Shotlink.Tests.Logging;

/// <summary>
/// Verifies that the file logger honors the configured minimum <see cref="LogLevel"/> so only
/// records at or above that severity are written to the log file.
/// </summary>
public sealed class FileLoggerSeverityTests
{
    /// <summary>
    /// Reads the full contents of a log file, splitting it into individual lines.
    /// </summary>
    private static IReadOnlyList<string> ReadLines(string path)
    {
        var content = File.ReadAllText(path);
        if (string.IsNullOrWhiteSpace(content))
        {
            return Array.Empty<string>();
        }

        return content.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => line.Trim())
            .Where(line => line.Length > 0)
            .ToList();
    }

    [Fact]
    public void ErrorLevel_DoesNotWriteWarningOrInfoButWritesError()
    {
        using var temp = new TempFolder();
        var logger = new FileLogger("TestCategory", Path.Combine(temp.Path, "app.log"), new object(), LogLevel.Error);

        logger.LogInformation("should be filtered");
        logger.LogWarning("should be filtered");
        logger.LogError("this is an error");

        var lines = ReadLines(Path.Combine(temp.Path, "app.log"));

        Assert.Contains(lines, line => line.Contains("this is an error"));
        Assert.DoesNotContain(lines, line => line.Contains("should be filtered"));
    }

    [Fact]
    public void WarningLevel_WarnsAndErrorsButNotInfo()
    {
        using var temp = new TempFolder();
        var logger = new FileLogger("TestCategory", Path.Combine(temp.Path, "app.log"), new object(), LogLevel.Warning);

        logger.LogInformation("info should be filtered");
        logger.LogWarning("a warning");
        logger.LogError("an error");

        var lines = ReadLines(Path.Combine(temp.Path, "app.log"));

        Assert.Contains(lines, line => line.Contains("a warning"));
        Assert.Contains(lines, line => line.Contains("an error"));
        Assert.DoesNotContain(lines, line => line.Contains("info should be filtered"));
    }

    [Fact]
    public void InformationLevel_WritesEverythingByDefault()
    {
        using var temp = new TempFolder();
        var logger = new FileLogger("TestCategory", Path.Combine(temp.Path, "app.log"), new object(), LogLevel.Information);

        logger.LogInformation("an info");
        logger.LogWarning("a warning");
        logger.LogError("an error");

        var lines = ReadLines(Path.Combine(temp.Path, "app.log"));

        Assert.Contains(lines, line => line.Contains("an info"));
        Assert.Contains(lines, line => line.Contains("a warning"));
        Assert.Contains(lines, line => line.Contains("an error"));
    }

    [Theory]
    [InlineData("error", LogLevel.Error)]
    [InlineData("Error", LogLevel.Error)]
    [InlineData("WARNING", LogLevel.Warning)]
    [InlineData(" info ", LogLevel.Information)]
    public void ParseLogLevel_ReturnsExpectedLevel(string input, LogLevel expected)
    {
        Assert.Equal(expected, Shotlink.Core.Logging.LoggingBuilderExtensions.ParseLogLevel(input));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("nonsense")]
    public void ParseLogLevel_FallsBackToInformationWhenInvalid(string? input)
    {
        Assert.Equal(LogLevel.Information, Shotlink.Core.Logging.LoggingBuilderExtensions.ParseLogLevel(input));
    }
}
