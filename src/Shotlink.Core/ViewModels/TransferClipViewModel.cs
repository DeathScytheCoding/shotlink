using System;
using System.Globalization;
using CommunityToolkit.Mvvm.ComponentModel;
using Shotlink.Core.Entities;

namespace Shotlink.Core.ViewModels;

/// <summary>
/// Per-clip display model for the Transfer page's clips list. The Desktop
/// <c>DisplayConverters</c> live outside Core, so the metadata is pre-formatted into display
/// strings here (mirroring the Desktop converters' formatting) and the model stays UI-independent.
/// </summary>
public partial class TransferClipViewModel : BaseViewModel
{
    /// <summary>The <see cref="FileEntry"/> identity of this clip, so a future export/copy can map back.</summary>
    public Guid ClipId { get; }

    [ObservableProperty] private string _fileName;
    [ObservableProperty] private string _durationText;   // "mm:ss" / "h:mm:ss" / "Unknown"
    [ObservableProperty] private string _resolutionText; // "1920x1080" / "Unknown"
    [ObservableProperty] private string _codecText;      // codec ?? "Unknown"
    [ObservableProperty] private string _fileSizeText;   // human-readable bytes

    /// <summary>
    /// Initializes a new instance of the <see cref="TransferClipViewModel"/> class, pre-formatting
    /// the <paramref name="entry"/>'s metadata for display.
    /// </summary>
    public TransferClipViewModel(FileEntry entry)
    {
        ClipId = entry.Id;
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
