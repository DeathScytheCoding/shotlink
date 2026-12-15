using Microsoft.Extensions.Logging;
using System.Text.RegularExpressions;

namespace Shotlink.Core.Logging;

/// <summary>
/// A simple <see cref="ILogger"/> implementation that appends formatted entries to a shared log file.
/// </summary>
public sealed class FileLogger : ILogger
{
    // Treat the remainder of a path-bearing line as private, including spaces in filenames.
    private static readonly Regex PrivatePath = new(
        @"(?i)(?:[a-z]:[\\/]|\\\\|(?<![\w:/])/(?!/))[^\r\n]*",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);
    private readonly string _categoryName;
    private readonly string _logFilePath;
    private readonly object _gate;
    private readonly LogLevel _minimumLevel;

    internal FileLogger(string categoryName, string logFilePath, object gate, LogLevel minimumLevel = LogLevel.Information)
    {
        _categoryName = categoryName;
        _logFilePath = logFilePath;
        _gate = gate;
        _minimumLevel = minimumLevel;
    }

    /// <inheritdoc />
    public IDisposable BeginScope<TState>(TState state) where TState : notnull
    {
        // Scopes are not represented in the file format.
        return NoopDisposable.Instance;
    }

    /// <summary>
    /// A no-op <see cref="IDisposable"/> returned from <see cref="BeginScope{TState}"/>.
    /// </summary>
    private sealed class NoopDisposable : IDisposable
    {
        public static readonly NoopDisposable Instance = new();

        private NoopDisposable()
        {
        }

        public void Dispose()
        {
        }
    }

    /// <inheritdoc />
    public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None && logLevel >= _minimumLevel;

    /// <inheritdoc />
    public void Log<TState>(
        LogLevel logLevel,
        EventId eventId,
        TState state,
        Exception? exception,
        Func<TState, Exception?, string> formatter)
    {
        if (!IsEnabled(logLevel))
        {
            return;
        }

        // Timestamps are recorded in UTC to stay consistent with the rest of the app's data.
        // Structured values may contain media paths, notes or process output. Keep the message
        // template for diagnosis without writing those values to the persistent log.
        var template = state is IEnumerable<KeyValuePair<string, object?>> fields
            ? fields.FirstOrDefault(field => field.Key == "{OriginalFormat}").Value as string
            : null;
        var message = PrivatePath.Replace(template ?? formatter(state, exception), "[redacted]");
        var entry = $"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss.fff} [{logLevel,-12}] {_categoryName}: {message}";
        if (exception is not null)
        {
            // Exception messages and stack traces can contain paths or stderr.
            entry += $" ({exception.GetType().Name})";
        }

        try
        {
            lock (_gate)
            {
                File.AppendAllText(_logFilePath, entry + Environment.NewLine);
            }
        }
        catch
        {
            // Logging must never crash the application. If the log file cannot be
            // written (e.g. read-only media), the entry is dropped.
        }
    }
}
