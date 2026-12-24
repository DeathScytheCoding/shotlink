namespace Shotlink.Core.Projects;

/// <summary>
/// Tracks saves, exports and imports that are still running so that changing projects or exiting
/// can cancel them and wait for their cleanup, instead of abandoning partly written files.
/// </summary>
public sealed class OperationTracker
{
    private sealed record Entry(CancellationTokenSource Cancellation, bool BelongsToProject,
        TaskCompletionSource Finished);

    private readonly object _gate = new();
    private readonly List<Entry> _running = new();
    private bool _stopping;

    /// <summary>Whether any running operation reads from or writes to the active project.</summary>
    public bool HasProjectWork
    {
        get { lock (_gate) return _running.Any(entry => entry.BelongsToProject); }
    }

    /// <summary>
    /// Runs <paramref name="operation"/> with a token that is cancelled by the caller, by
    /// <see cref="StopAsync"/> and, when <paramref name="belongsToProject"/> is true, by
    /// <see cref="CancelProjectWork"/>.
    /// </summary>
    public async Task<T> RunAsync<T>(Func<CancellationToken, Task<T>> operation, bool belongsToProject,
        CancellationToken cancellationToken = default)
    {
        using var cancellation = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var entry = new Entry(cancellation, belongsToProject,
            new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously));
        lock (_gate)
        {
            if (_stopping)
                throw new OperationCanceledException("Shotlink is closing.");
            _running.Add(entry);
        }

        try
        {
            return await operation(cancellation.Token);
        }
        finally
        {
            lock (_gate)
                _running.Remove(entry);
            entry.Finished.TrySetResult();
        }
    }

    /// <summary>Cancels operations tied to the project that is being closed or replaced.</summary>
    public void CancelProjectWork()
    {
        Entry[] entries;
        lock (_gate)
            entries = _running.Where(entry => entry.BelongsToProject).ToArray();
        Cancel(entries);
    }

    /// <summary>
    /// Refuses new operations, cancels the running ones and waits for them to clean up. Returns
    /// <c>false</c> when they have not finished within <paramref name="timeout"/>.
    /// </summary>
    public async Task<bool> StopAsync(TimeSpan timeout)
    {
        Entry[] entries;
        lock (_gate)
        {
            _stopping = true;
            entries = _running.ToArray();
        }

        Cancel(entries);
        try
        {
            await Task.WhenAll(entries.Select(entry => entry.Finished.Task)).WaitAsync(timeout);
            return true;
        }
        catch (TimeoutException)
        {
            return false;
        }
    }

    private static void Cancel(IEnumerable<Entry> entries)
    {
        foreach (var entry in entries)
        {
            try { entry.Cancellation.Cancel(); }
            catch (ObjectDisposedException) { /* The operation finished after the snapshot. */ }
        }
    }
}
