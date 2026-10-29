using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Xunit;

namespace Shotlink.Tests;

public sealed class DiagTests
{
    private static string LogPath =
        Path.Combine(Path.GetTempPath(), "sl-diag-log.txt");

    private static DbContextOptions<ProductionContext> NewOptions(string path) =>
        new DbContextOptionsBuilder<ProductionContext>()
            .UseSqlite($"Data Source={path};Pooling=False").Options;

    [Fact]
    public async Task DiagRealCopyAndStamp()
    {
        File.WriteAllText(LogPath, string.Empty);

        var dir = Path.Combine(Path.GetTempPath(), "sl-diag-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        var original = Path.Combine(dir, "Original.shotlink");
        var copy = Path.Combine(dir, "Copy.shotlink");

        using var ctx0 = new ProductionContext(NewOptions(original));
        ctx0.Database.Migrate();
        ctx0.Shots.Add(new Shot { Name = "Seed" });
        var mediaDir = Path.Combine(dir, "media");
        Directory.CreateDirectory(mediaDir);
        var mediaPath = Path.Combine(mediaDir, "clip.mp4");
        File.WriteAllText(mediaPath, "bytes");
        ctx0.FileEntries.Add(new FileEntry { Id = Guid.NewGuid(), FilePath = mediaPath });
        await ctx0.SaveChangesAsync();

        var logger = new FileLogger();
        var e = new ProjectExporter(logger, new PathResolver());

        var r1 = e.CopyAndStamp(original, copy, Guid.NewGuid(), "Copy");
        File.AppendAllText(LogPath, $"\nDIAG1 return={r1}");

        var r2 = e.CopyAndStamp(original, copy, Guid.NewGuid(), "Copy2");
        File.AppendAllText(LogPath, $"\nDIAG2 return={r2}");

        using var c2 = new ProductionContext(NewOptions(copy));
        var n2 = await c2.ProjectManifests.Select(m => m.Name).ToListAsync();
        File.AppendAllText(LogPath, $"\nDIAG2 rows={n2.Count} names=[{string.Join(",", n2)}]");
    }

    private sealed class FileLogger : ILogger<ProjectExporter>
    {
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, System.Func<TState, Exception?, string> formatter)
        {
            File.AppendAllText(LogPath, $"\nLOG {logLevel}: {formatter(state, exception)}");
        }
    }
}
