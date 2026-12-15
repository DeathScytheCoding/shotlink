using Microsoft.Extensions.Logging;

namespace Shotlink.Core.Logging;

/// <summary>
/// Extension methods for adding the file logger to an <see cref="ILoggingBuilder"/>.
/// </summary>
public static class LoggingBuilderExtensions
{
    /// <summary>
    /// The default per-user log folder name.
    /// </summary>
    public const string DefaultLogFolderName = "logs";

    /// <summary>
    /// The default log file name prefix, placed inside the log folder.
    /// </summary>
    public const string DefaultLogFileNamePrefix = "shotlink";

    /// <summary>
    /// Adds a file logger that appends log entries to a log file.
    /// </summary>
    /// <remarks>
    /// By default each application run writes to its own file inside the per-user
    /// <c>LocalApplicationData/Shotlink/logs</c> folder, named with the date and time the run started
    /// (for example <c>shotlink-2026-10-10_14-30-00-123-4567-a1b2c3d4e5f60718293a4b5c6d7e8f90.log</c>).
    /// </remarks>
    /// <param name="builder">The logging builder.</param>
    /// <param name="logFilePath">
    /// Optional full path for the log file. When omitted, a timestamped file is created
    /// in the per-user <c>LocalApplicationData/Shotlink/logs</c> folder.
    /// </param>
    /// <returns>The same <paramref name="builder"/> instance for chaining.</returns>
    public static ILoggingBuilder AddFileLogger(
        this ILoggingBuilder builder,
        string? logFilePath = null,
        LogLevel minimumLevel = LogLevel.Information)
    {
        logFilePath ??= DefaultLogFilePath();
        builder.AddProvider(new FileLoggerProvider(logFilePath, minimumLevel));
        return builder;
    }

    /// <summary>
    /// Parses a user-supplied log-level flag (for example <c>--log-level warning</c>) into a
    /// <see cref="LogLevel"/>. Parsing is case-insensitive and tolerant of surrounding whitespace.
    /// </summary>
    /// <param name="value">The flag value. When <c>null</c> or blank, <see cref="LogLevel.Information"/>
    /// is returned so the default verbosity is preserved.</param>
    /// <returns>The parsed <see cref="LogLevel"/>, or <see cref="LogLevel.Information"/> when the
    /// value is missing or cannot be recognized.</returns>
    public static LogLevel ParseLogLevel(string? value)
    {
        if (!string.IsNullOrWhiteSpace(value) && Enum.TryParse(value, true, out LogLevel level) && Enum.IsDefined(level))
        {
            return level;
        }

        return LogLevel.Information;
    }

    /// <summary>
    /// Builds the default log file path: a timestamped, run-unique file in the current user's
    /// LocalApplicationData folder, so a protected install directory cannot prevent startup.
    /// </summary>
    public static string DefaultLogFilePath()
    {
        var localAppData = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        var logDirectory = Path.Combine(localAppData, "Shotlink", DefaultLogFolderName);
        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
        var processId = Environment.ProcessId;
        var runId = Guid.NewGuid().ToString("N");
        return Path.Combine(logDirectory, $"{DefaultLogFileNamePrefix}-{stamp}-{processId}-{runId}.log");
    }
}
