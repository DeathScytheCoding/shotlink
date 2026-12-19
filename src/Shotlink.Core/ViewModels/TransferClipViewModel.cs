using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Shotlink.Core.Entities;
using Shotlink.Core.Projects;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// Per-clip display model for the Transfer page's clips list. The Desktop
/// <c>DisplayConverters</c> live outside Core, so the metadata is pre-formatted into display
/// strings here (mirroring the Desktop converters' formatting) and the model stays UI-independent.
/// </summary>
public partial class TransferClipViewModel : BaseViewModel
{
    private readonly PathResolver _pathResolver;
    private readonly string? _projectRoot;
    /// <summary>The <see cref="FileEntry"/> identity of this clip, so a future export/copy can map back.</summary>
    public Guid ClipId { get; }

    /// <summary>
    /// The absolute path to the clip's media file, resolved from the file entry's relative hint and
    /// project root (or the stored absolute path fallback). Used to offer the original file as a
    /// drag payload; empty when the path cannot be resolved.
    /// </summary>
    public string ResolvedFilePath { get; }

    /// <summary>
    /// Whether the resolved media file currently exists on disk. <c>true</c> means the clip is
    /// missing or was moved; the transfer drag must skip it.
    /// </summary>
    public bool IsMissing { get; }

    /// <summary>True when the path is blocked pending user approval.</summary>
    public bool IsAccessBlocked { get; }

    /// <summary>True when multiple approved candidates need a user choice.</summary>
    public bool IsAmbiguous { get; }

    /// <summary>True when no approved candidate exists, excluding blocked or ambiguous paths.</summary>
    public bool IsActuallyMissing => IsMissing && !IsAccessBlocked && !IsAmbiguous;

    /// <summary>Rechecks current approval and reparse-point safety before exposing the path.</summary>
    public bool IsSafeForMediaAccess => !IsMissing
        && _pathResolver.IsApprovedAndSafe(ResolvedFilePath, _projectRoot);

    [ObservableProperty] private string _fileName;
    [ObservableProperty] private string _durationText;   // "mm:ss" / "h:mm:ss" / "Unknown"
    [ObservableProperty] private string _resolutionText; // "1920x1080" / "Unknown"
    [ObservableProperty] private string _codecText;      // codec ?? "Unknown"
    [ObservableProperty] private string _fileSizeText;   // human-readable bytes

    /// <summary>
    /// Initializes a new instance of the <see cref="TransferClipViewModel"/> class, pre-formatting
    /// the <paramref name="entry"/>'s metadata for display and recording the resolved media path.
    /// </summary>
    /// <param name="entry">The file entry backing this clip.</param>
    /// <param name="resolution">
    /// The resolved media location and whether it exists, produced by <see cref="Projects.PathResolver"/>.
    /// </param>
    public TransferClipViewModel(FileEntry entry, Projects.PathResolution resolution,
        PathResolver pathResolver, string? projectRoot)
    {
        _pathResolver = pathResolver;
        _projectRoot = projectRoot;
        ClipId = entry.Id;
        ResolvedFilePath = resolution.ResolvedPath;
        IsMissing = !resolution.Exists;
        IsAccessBlocked = resolution.IsAccessBlocked;
        IsAmbiguous = resolution.IsAmbiguous;
        FileName = entry.FileName;
        DurationText = FormatDuration(entry.Duration);
        ResolutionText = FormatResolution(entry.Width, entry.Height);
        CodecText = entry.Codec ?? "Unknown";
        FileSizeText = FormatFileSize(entry.FileSize);
    }

    /// <summary>Formats a duration the same way <c>DurationToTextConverter</c> does in Desktop.</summary>
    private static string FormatDuration(TimeSpan? duration)
    {
        return duration is { } d
            ? d.TotalHours >= 1
                ? d.ToString(@"h\:mm\:ss", CultureInfo.CurrentCulture)
                : d.ToString(@"mm\:ss", CultureInfo.CurrentCulture)
            : "Unknown";
    }

    /// <summary>Formats dimensions the same way <c>ResolutionToTextConverter</c> does in Desktop.</summary>
    private static string FormatResolution(int? width, int? height)
        => width is { } w && height is { } h ? $"{w}x{h}" : "Unknown";

    private static string FormatFileSize(long bytes)
    {
        if (bytes <= 0)
            return "Unknown";

        string[] Units = { "B", "KB", "MB", "GB", "TB" };
        double size = bytes;
        int unitIndex = 0;
        while (size >= 1024 && unitIndex < Units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        return $"{size.ToString("0.##", CultureInfo.CurrentCulture)} {Units[unitIndex]}";
    }
}
