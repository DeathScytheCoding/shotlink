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
    private readonly List<FileLogger> _loggers = new();

    /// <summary>
    /// Initializes a new instance of the <see cref="FileLoggerProvider"/> class.
    /// </summary>
    /// <param name="logFilePath">Full path of the log file to append entries to.</param>
    public FileLoggerProvider(string logFilePath)
    {
        _logFilePath = logFilePath;

        // Ensure the log directory exists so the first entry can be written even when
        // the folder has not been created yet (e.g. the first run on a fresh machine).
        var directory = Path.GetDirectoryName(_logFilePath);
        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }
    }

    /// <inheritdoc />
    public ILogger CreateLogger(string categoryName)
    {
        var logger = new FileLogger(categoryName, _logFilePath, _gate);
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
