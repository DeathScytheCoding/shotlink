using Microsoft.Extensions.Logging;

namespace Shotlink.Core.Logging;

/// <summary>
/// Extension methods for adding the file logger to an <see cref="ILoggingBuilder"/>.
/// </summary>
public static class LoggingBuilderExtensions
{
    /// <summary>
    /// The default log folder name, placed next to the application executable.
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
    /// By default each application run writes to its own file inside a <c>logs</c> folder
    /// next to the executable, named with the date and time the run started
    /// (for example <c>shotlink-2026-10-10_14-30-00-123-4567-a1b2c3d4e5f60718293a4b5c6d7e8f90.log</c>).
    /// </remarks>
    /// <param name="builder">The logging builder.</param>
    /// <param name="logFilePath">
    /// Optional full path for the log file. When omitted, a timestamped file is created
    /// in a <c>logs</c> folder next to the executable.
    /// </param>
    /// <returns>The same <paramref name="builder"/> instance for chaining.</returns>
    public static ILoggingBuilder AddFileLogger(this ILoggingBuilder builder, string? logFilePath = null)
    {
        logFilePath ??= DefaultLogFilePath();
        builder.AddProvider(new FileLoggerProvider(logFilePath));
        return builder;
    }

    /// <summary>
    /// Builds the default log file path: a timestamped, run-unique file inside a
    /// <c>logs</c> folder next to the application executable.
    /// </summary>
    public static string DefaultLogFilePath()
    {
        var logDirectory = Path.Combine(AppContext.BaseDirectory, DefaultLogFolderName);
        var stamp = DateTime.Now.ToString("yyyy-MM-dd_HH-mm-ss-fff");
        var processId = Environment.ProcessId;
        var runId = Guid.NewGuid().ToString("N");
        return Path.Combine(logDirectory, $"{DefaultLogFileNamePrefix}-{stamp}-{processId}-{runId}.log");
    }
}
