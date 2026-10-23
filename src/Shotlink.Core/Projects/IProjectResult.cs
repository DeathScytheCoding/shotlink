namespace Shotlink.Core.Projects;

/// <summary>
/// Outcome of an <see cref="IProjectService"/> operation. A single result type is used so callers
/// can inspect <see cref="Success"/>, an optional user-facing <see cref="Message"/>, the underlying
/// <see cref="Error"/>, and the resulting <see cref="IProjectSession"/> when one was produced.
/// </summary>
public sealed class IProjectResult
{
    private IProjectResult(bool success, string? message, Exception? error, IProjectSession? session)
    {
        Success = success;
        Message = message;
        Error = error;
        Session = session;
    }

    /// <summary>
    /// Gets a value indicating whether the operation succeeded.
    /// </summary>
    public bool Success { get; }

    /// <summary>
    /// Gets an optional user-facing message describing the outcome (success detail or failure reason).
    /// </summary>
    public string? Message { get; }

    /// <summary>
    /// Gets the underlying exception when the operation failed, otherwise <c>null</c>.
    /// </summary>
    public Exception? Error { get; }

    /// <summary>
    /// Gets the project session produced by the operation, or <c>null</c> when none applies
    /// (for example on a failure or for an operation that produces no session).
    /// </summary>
    public IProjectSession? Session { get; }

    /// <summary>
    /// Creates a successful result with an optional session and message.
    /// </summary>
    public static IProjectResult Ok(IProjectSession? session = null, string? message = null) =>
        new(true, message, null, session);

    /// <summary>
    /// Creates a failed result with a message and optional underlying exception.
    /// </summary>
    public static IProjectResult Fail(string message, Exception? error = null) =>
        new(false, message, error, null);
}
