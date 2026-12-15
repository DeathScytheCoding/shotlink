namespace Shotlink.Core.VideoPreview;

/// <summary>Limits preview to the container formats supported by the media browser.</summary>
public static class PlaybackFormat
{
    public const string SoftwareDecodingOption = ":avcodec-hw=none";

    public static string[] EngineOptions =>
    [
        "--ignore-config", "--no-metadata-network-access", "--no-sub-autodetect-file",
        "--no-auto-preparse", "--no-media-library"
    ];

    public static string? DemuxerForPath(string path) => Path.GetExtension(path).ToLowerInvariant() switch
    {
        ".mp4" or ".mov" or ".m4v" => "mp4",
        ".mkv" or ".webm" => "mkv",
        ".avi" => "avi",
        // The shipped VLC runtime has no MXF demuxer. MXF remains available
        // for organization and export.
        _ => null
    };
}
