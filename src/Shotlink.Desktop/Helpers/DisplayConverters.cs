using System;
using System.Globalization;
using Avalonia;
using Avalonia.Data.Converters;
using Shotlink.Core.Entities;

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
