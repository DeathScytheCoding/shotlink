namespace Shotlink.Core.Projects;

/// <summary>Cancellation raised after Copy to Folders started and a partial result is available.</summary>
public sealed class ClipExportCanceledException : OperationCanceledException
{
    public ClipExportCanceledException(ClipExportResult partialResult, OperationCanceledException innerException)
        : base("Copy to Folders was cancelled.", innerException, innerException.CancellationToken)
    {
        PartialResult = partialResult;
    }

    /// <summary>Gets the counts and destination for files completed before cancellation.</summary>
    public ClipExportResult PartialResult { get; }
}
