using System;
using System.IO;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Avalonia.Media;
using Avalonia.Controls;
using Shotlink.Core.Entities;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop.Helpers;

/// <summary>
/// Converts a nullable <see cref="TimeSpan"/> duration to display text,
/// returning "Unknown" when the value is null.
/// </summary>
public sealed class DurationToTextConverter : IValueConverter
{
    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not TimeSpan duration)
        {
            return "Unknown";
        }

        return duration.TotalHours >= 1
            ? duration.ToString(@"h\:mm\:ss", culture)
            : duration.ToString(@"mm\:ss", culture);
    }

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Converts a <see cref="FileEntry"/> to a "width×height" resolution string,
/// returning "Unknown" when the value is null or dimensions are missing.
/// </summary>
public sealed class ResolutionToTextConverter : IValueConverter
{
    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is FileEntry entry && entry.Width is int width && entry.Height is int height)
        {
            return $"{width}×{height}";
        }

        return "Unknown";
    }

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Converts a file size in bytes to a human-readable string (e.g. "12.5 MB").
/// </summary>
public sealed class FileSizeToTextConverter : IValueConverter
{
    private static readonly string[] Units = { "B", "KB", "MB", "GB", "TB" };

    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not long bytes || bytes <= 0)
        {
            return "Unknown";
        }

        double size = bytes;
        int unitIndex = 0;
        while (size >= 1024 && unitIndex < Units.Length - 1)
        {
            size /= 1024;
            unitIndex++;
        }

        return $"{size.ToString("0.##", culture)} {Units[unitIndex]}";
    }

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Converts a boolean to its inverse for use with the <c>IsVisible</c> property:
/// true → false (hidden), false (or null) → true (shown).
/// Useful for showing empty-state placeholders when a collection has no items.
/// </summary>
public sealed class InverseBooleanConverter : IValueConverter
{
    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is not true;

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>Uses a red foreground for media entries whose file path cannot be resolved.</summary>
public sealed class FileMissingToBrushConverter : IValueConverter
{
    private static readonly IBrush MissingBrush = new SolidColorBrush(Color.FromRgb(0xDC, 0x26, 0x26));

    /// <inheritdoc />
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? MissingBrush : AvaloniaProperty.UnsetValue;

    /// <inheritdoc />
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Converts a <see cref="ShotStatus"/> to the background brush for its status badge:
/// Missing → red, Incomplete → amber, Complete → green.
/// </summary>
public sealed class StatusToBadgeBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush MissingBrush = new(Color.FromRgb(0xDC, 0x26, 0x26));
    private static readonly SolidColorBrush IncompleteBrush = new(Color.FromRgb(0xD9, 0x77, 0x06));
    private static readonly SolidColorBrush CompleteBrush = new(Color.FromRgb(0x16, 0xA3, 0x4A));

    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is ShotStatus status)
        {
            return status switch
            {
                ShotStatus.Missing => MissingBrush,
                ShotStatus.Incomplete => IncompleteBrush,
                ShotStatus.Complete => CompleteBrush,
                _ => MissingBrush
            };
        }

        return null;
    }

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Converts a project path to a boolean indicating whether the file exists. Used to
/// enable/disable recent-project submenu items based on whether their target file is
/// still present on disk.
/// </summary>
public sealed class PathExistsToBooleanConverter : IValueConverter
{
    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value is string path && !string.IsNullOrWhiteSpace(path) && File.Exists(path);
    }

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Toggles a button label between "Scan Folder" and "Cancel Scan" based on a
/// boolean scan state. This drives the single toolbar button that replaces the
/// overlapping two-button layout so the cancel affordance is always visible
/// while a scan is running.
/// </summary>
public sealed class ScanButtonTextConverter : IValueConverter
{
    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? "Cancel Scan" : "Scan Folder";

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>
/// Maps a <see cref="StatusBarSeverity"/> to the brush used for the status bar's left accent bar.
/// Normal messages use a neutral brush; warnings and errors use amber and red so they are
/// visually distinct at a glance.
/// </summary>
public sealed class StatusBarSeverityToBrushConverter : IValueConverter
{
    /// <inheritdoc/>
    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not StatusBarSeverity severity)
            return null;

        var names = severity switch
        {
            StatusBarSeverity.Warning => "SystemControlHighlightListAmberMediumBrush",
            StatusBarSeverity.Error => "SystemControlErrorTextForegroundBrush",
            _ => "SystemControlBackgroundAccentBrush",
        };

        return Application.Current!.TryFindResource(names, out var found)
            ? (object?)found
            : Application.Current!.TryFindResource("SystemControlBackgroundAccentBrush", out var fallback)
                ? fallback
                : null;
    }

    /// <inheritdoc/>
    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
