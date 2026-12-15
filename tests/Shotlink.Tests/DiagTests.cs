using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;
using Xunit;

namespace Shotlink.Tests;

public sealed class DiagTests
{
    [Fact]
    public async Task CopyAndStamp_OverwritesExistingCopyAndPersistsManifest()
    {
        var directory = Path.Combine(Path.GetTempPath(), "sl-diag-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(directory);

        try
        {
            var original = Path.Combine(directory, "Original.shotlink");
            var copy = Path.Combine(directory, "Copy.shotlink");
            var mediaDirectory = Path.Combine(directory, "media");
            Directory.CreateDirectory(mediaDirectory);
            var mediaPath = Path.Combine(mediaDirectory, "clip.mp4");
            await File.WriteAllTextAsync(mediaPath, "bytes");

            var options = new DbContextOptionsBuilder<ProductionContext>()
                .UseSqlite($"Data Source={original};Pooling=False").Options;
            await using (var source = new ProductionContext(options))
            {
                await source.Database.MigrateAsync();
                source.Shots.Add(new Shot { Name = "Seed" });
                source.FileEntries.Add(new FileEntry { Id = Guid.NewGuid(), FilePath = mediaPath });
                await source.SaveChangesAsync();
            }

            var logger = new RecordingLogger<ProjectExporter>();
            var exporter = new ProjectExporter(logger, new PathResolver());
            var firstId = Guid.NewGuid();
            Assert.True(exporter.CopyAndStamp(original, copy, firstId, "Copy"));
            var secondId = Guid.NewGuid();
            Assert.True(exporter.CopyAndStamp(original, copy, secondId, "Copy2"));

            var copyOptions = new DbContextOptionsBuilder<ProductionContext>()
                .UseSqlite($"Data Source={copy};Pooling=False").Options;
            await using var copied = new ProductionContext(copyOptions);
            var manifest = await copied.ProjectManifests.SingleAsync();
            Assert.Equal(secondId, manifest.ProjectId);
            Assert.Equal("Copy2", manifest.Name);
            Assert.Single(await copied.Shots.ToListAsync());
            Assert.Single(await copied.FileEntries.ToListAsync());
            Assert.DoesNotContain(logger.Messages, message => message.StartsWith("Error:", StringComparison.Ordinal));
        }
        finally
        {
            if (Directory.Exists(directory))
                Directory.Delete(directory, recursive: true);
        }
    }

    private sealed class RecordingLogger<T> : ILogger<T>
    {
        public List<string> Messages { get; } = [];

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter) =>
            Messages.Add($"{logLevel}: {formatter(state, exception)}");
    }
}
