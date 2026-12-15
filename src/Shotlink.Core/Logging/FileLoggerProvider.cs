using Microsoft.Extensions.Logging;

namespace Shotlink.Core.Logging;

/// <summary>
/// A minimal <see cref="ILoggerProvider"/> that appends plain-text log entries to a single
/// log file. All loggers created by this provider share one lock so entries from different
/// threads and categories stay ordered and interleaved correctly.
/// </summary>
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly object _gate = new();
    private readonly string _logFilePath;
    private readonly LogLevel _minimumLevel;
    private readonly List<FileLogger> _loggers = new();

    /// <summary>Whether the log file could be opened during setup.</summary>
    public bool IsAvailable { get; }

    /// <summary>
    /// Initializes a new instance of the <see cref="FileLoggerProvider"/> class.
    /// </summary>
    /// <param name="logFilePath">Full path of the log file to append entries to.</param>
    /// <param name="minimumLevel">
    /// The minimum <see cref="LogLevel"/> that will be written. Records below this severity are
    /// filtered out so the file logger composes with the standard logging filter pipeline.
    /// </param>
    public FileLoggerProvider(string logFilePath, LogLevel minimumLevel = LogLevel.Information)
    {
        _logFilePath = logFilePath;
        _minimumLevel = minimumLevel;

        // Directory creation must never prevent app startup; FileLogger drops writes if it remains
        // unavailable. Keep a bounded per-user history without touching unrelated files.
        var directory = Path.GetDirectoryName(_logFilePath);
        try
        {
            if (!string.IsNullOrEmpty(directory))
                Directory.CreateDirectory(directory);
            using (File.Open(_logFilePath, FileMode.Append, FileAccess.Write, FileShare.ReadWrite)) { }
            IsAvailable = true;
            if (!string.IsNullOrEmpty(directory))
            {
                foreach (var oldLog in Directory.EnumerateFiles(directory, "shotlink-*.log")
                             .Where(path => File.GetLastWriteTimeUtc(path) < DateTime.UtcNow.AddDays(-30)))
                {
                    try { File.Delete(oldLog); }
                    catch { /* Retention cleanup is best effort. */ }
            }
            }
        }
        catch
        {
            // Logging is optional and must not prevent project organization from starting.
        }
    }

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName)
    {
        var logger = new FileLogger(categoryName, _logFilePath, _gate, _minimumLevel);
        lock (_gate)
        {
            _loggers.Add(logger);
        }

        return logger;
    }

    /// <inheritdoc />
    public void Dispose()
    {
        lock (_gate)
        {
            _loggers.Clear();
        }
    }
}
