namespace Shotlink.Core.Projects;

/// <summary>Applies Windows-safe component naming consistently at UI and write boundaries.</summary>
public static class WindowsFileName
{
    private static readonly HashSet<string> ReservedNames = new(StringComparer.OrdinalIgnoreCase)
    {
        "CON", "PRN", "AUX", "NUL",
        "COM1", "COM2", "COM3", "COM4", "COM5", "COM6", "COM7", "COM8", "COM9",
        "LPT1", "LPT2", "LPT3", "LPT4", "LPT5", "LPT6", "LPT7", "LPT8", "LPT9",
    };

    /// <summary>Returns a single safe Windows path component, or <paramref name="fallback"/>.</summary>
    public static string Sanitize(string? value, string fallback = "untitled")
    {
        var input = value ?? string.Empty;
        var invalid = Path.GetInvalidFileNameChars().ToHashSet();
        foreach (var character in "<>:\"/\\|?*")
            invalid.Add(character);

        var chars = input.Select(character => char.IsControl(character) || invalid.Contains(character)
            ? '_'
            : character).ToArray();
        var result = new string(chars).Trim().TrimEnd('.', ' ');
        if (result.Length > 120)
        {
            var length = 120;
            if (char.IsHighSurrogate(result[length - 1]))
                length--;
            result = result[..length].TrimEnd('.', ' ');
        }

        var deviceBase = result.Split('.')[0].TrimEnd(' ');
        if (ReservedNames.Contains(deviceBase))
            result = "_" + result;

        return string.IsNullOrWhiteSpace(result) ? fallback : result;
    }
}
