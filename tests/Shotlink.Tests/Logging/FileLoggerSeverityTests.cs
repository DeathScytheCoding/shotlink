using Microsoft.Extensions.Logging;
using Microsoft.Extensions.DependencyInjection;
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
    [Fact]
    public void ConfiguredDebugLevel_ReachesFileThroughLoggingFactory()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "debug.log");
        var services = new ServiceCollection();
        var level = Shotlink.Core.Logging.LoggingBuilderExtensions.ParseLogLevel("debug");
        services.AddLogging(builder => builder.SetMinimumLevel(level).AddFileLogger(path, level));
        using var provider = services.BuildServiceProvider();
        var logger = provider.GetRequiredService<ILoggerFactory>().CreateLogger("test");
        logger.LogDebug("debug visible");
        logger.LogTrace("trace filtered");
        var contents = File.ReadAllText(path);
        Assert.Contains("debug visible", contents);
        Assert.DoesNotContain("trace filtered", contents);
    }

    [Fact]
    public void PersistentLog_OmitsStructuredPrivateValuesAndExceptionMessages()
    {
        using var folder = new TempFolder();
        var path = Path.Combine(folder.Path, "privacy.log");
        using var provider = new FileLoggerProvider(path);
        Assert.True(provider.IsAvailable);
        var logger = provider.CreateLogger("test");
        logger.LogError(new IOException("private stderr"), "Could not open {Path}: {Detail}",
            @"C:\Users\Client Name\secret.mov", "private note");
        logger.LogWarning(@"Unable to read C:\Users\Client Name\other.mov");

        var content = File.ReadAllText(path);
        Assert.Contains("Could not open {Path}: {Detail}", content);
        Assert.Contains("IOException", content);
        Assert.DoesNotContain("Client Name", content);
        Assert.DoesNotContain("private stderr", content);
        Assert.DoesNotContain("private note", content);
    }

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

    [Fact]
    public void ProviderDoesNotThrowWhenLogDirectoryIsBlocked()
    {
        using var temp = new TempFolder();
        var blockedDirectory = Path.Combine(temp.Path, "logs");
        File.WriteAllText(blockedDirectory, "blocking file");
        var logPath = Path.Combine(blockedDirectory, "shotlink-test.log");

        using var provider = new FileLoggerProvider(logPath);
        Assert.False(provider.IsAvailable);
        var logger = provider.CreateLogger("test");
        var exception = Record.Exception(() => logger.LogError("startup continues"));

        Assert.Null(exception);
        Assert.Equal("blocking file", File.ReadAllText(blockedDirectory));
    }

    [Fact]
    public void DefaultLogPathUsesPerUserLocalApplicationData()
    {
        var appData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

        Assert.StartsWith(Path.Combine(appData, "Shotlink", "logs"),
            Shotlink.Core.Logging.LoggingBuilderExtensions.DefaultLogFilePath(), StringComparison.OrdinalIgnoreCase);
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
    [InlineData("999")]
    [InlineData("-1")]
    public void ParseLogLevel_FallsBackToInformationWhenInvalid(string? input)
    {
        Assert.Equal(LogLevel.Information, Shotlink.Core.Logging.LoggingBuilderExtensions.ParseLogLevel(input));
    }
}
