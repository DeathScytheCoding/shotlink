using System.IO;
using Microsoft.Extensions.Logging.Abstractions;
using Shotlink.Core.Projects.Export;
using System.Threading;
using Xunit;

namespace Shotlink.Tests.Projects.Export;

/// <summary>
/// Tests for the gated Resolve <c>.drb</c> exporter stub. The native <c>.drb</c> schema is
/// undocumented with no verified writer, so invoking <see cref="ResolveBinExporter.ExportAsync"/>
/// must fail fast with a clear message rather than write a file Resolve would reject.
/// </summary>
public sealed class ResolveBinExporterTests
{
    private static ResolveBinExporter NewExporter() =>
        new ResolveBinExporter(NullLogger<ResolveBinExporter>.Instance);

    [Fact]
    public async Task ExportAsync_ThrowsNotSupported_WithGatedMessage()
    {
        var exporter = NewExporter();

        var ex = await Assert.ThrowsAsync<NotSupportedException>(
            () => exporter.ExportAsync(
                Array.Empty<ExportableShot>(),
                Path.Combine(Path.GetTempPath(), "test.drb"),
                CancellationToken.None));

        Assert.Contains("gated future capability", ex.Message, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task ExportAsync_ThrowsNotSupported_WhenTokenCancelled()
    {
        var exporter = NewExporter();

        using var cts = new CancellationTokenSource();
        cts.Cancel();

        // The stub always throws NotSupportedException before touching the cancellation token, so
        // NotSupportedException is what surfaces regardless of the cancelled token.
        await Assert.ThrowsAsync<NotSupportedException>(
            () => exporter.ExportAsync(
                Array.Empty<ExportableShot>(),
                Path.Combine(Path.GetTempPath(), "test.drb"),
                cts.Token));
    }
}
