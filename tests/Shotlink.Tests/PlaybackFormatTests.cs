using Shotlink.Core.Services;
using Shotlink.Core.VideoPreview;
using Xunit;

namespace Shotlink.Tests;

public sealed class PlaybackFormatTests
{
    [Theory]
    [InlineData("clip.MP4", "mp4")]
    [InlineData("clip.mov", "mp4")]
    [InlineData("clip.m4v", "mp4")]
    [InlineData("clip.mkv", "mkv")]
    [InlineData("clip.webm", "mkv")]
    [InlineData("clip.avi", "avi")]
    [InlineData("clip.mxf", null)]
    [InlineData("clip.m3u", null)]
    [InlineData("clip.srt", null)]
    public void PreviewUsesOnlySupportedContainerDemuxers(string path, string? expected) =>
        Assert.Equal(expected, PlaybackFormat.DemuxerForPath(path));

    [Fact]
    public void PreviewFormatsAreARecognizedSubsetOfBrowserFormats()
    {
        foreach (var extension in FileScannerService.SupportedVideoExtensions)
            if (extension != ".mxf")
                Assert.NotNull(PlaybackFormat.DemuxerForPath("clip" + extension));
        Assert.Null(PlaybackFormat.DemuxerForPath("clip.mxf"));
        Assert.Contains("--no-metadata-network-access", PlaybackFormat.EngineOptions);
        Assert.Contains("--no-sub-autodetect-file", PlaybackFormat.EngineOptions);
    }
}
