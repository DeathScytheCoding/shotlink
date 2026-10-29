namespace Shotlink.Core.Projects;

/// <summary>
/// Outcome of an <see cref="IProjectService"/> operation. A single result type is used so callers
/// can inspect <see cref="Success"/>, an optional user-facing <see cref="Message"/>, the underlying
/// <see cref="Error"/>, and the resulting <see cref="IProjectSession"/> when one was produced.
/// </summary>
public sealed class IProjectResult
{
    private IProjectResult(bool success, string? message, Exception? error, IProjectSession? session, bool isLegacyStore = false)
    {
        Success = success;
        Message = message;
        Error = error;
        Session = session;
        IsLegacyStore = isLegacyStore;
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
    /// Gets a value indicating whether the operation produced a result for a project whose store
    /// predates this app's migration system (a legacy store). The UI may surface a one-time
    /// informational warning before continuing. This is advisory only — the project still opens.
    /// </summary>
    public bool IsLegacyStore { get; }

    /// <summary>
    /// Creates a successful result with an optional session and message.
    /// </summary>
    public static IProjectResult Ok(IProjectSession? session = null, string? message = null) =>
        new(true, message, null, session);

    /// <summary>
    /// Creates a successful result that is also flagged as a legacy store, so the UI can surface the
    /// informational D14 warning.
    /// </summary>
    public static IProjectResult OkLegacy(IProjectSession? session = null, string? message = null) =>
        new(true, message, null, session, true);

    /// <summary>
    /// Creates a failed result with a message and optional underlying exception.
    /// </summary>
    public static IProjectResult Fail(string message, Exception? error = null) =>
        new(false, message, error, null);
}
