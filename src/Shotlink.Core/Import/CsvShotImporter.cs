using System.Globalization;
using System.Text;

namespace Shotlink.Core.Import;

/// <summary>
/// A single parsed CSV line: a shot name, optional notes, and an optional minimum-clip count.
/// </summary>
/// <param name="Name">The trimmed shot name (required, non-empty).</param>
/// <param name="Notes">The trimmed notes value, or null when the field was empty/blank.</param>
/// <param name="RawMinimum">The trimmed third field as-is (unparsed), or null when empty/blank.</param>
public sealed record CsvShotRow(string Name, string? Notes, string? RawMinimum);

/// <summary>
/// Minimal RFC 4180 CSV parser: comma-delimited, double-quoted fields, <c>""</c> escaping,
/// CRLF/LF line endings, optional header row. No external dependency.
/// </summary>
public static class CsvShotImporter
{
    /// <summary>
    /// Parses the raw CSV text into <see cref="CsvShotRow"/> values.
    /// </summary>
    /// <param name="content">The full CSV text.</param>
    /// <param name="skipHeader">True to drop the first non-empty line if it looks like a header.</param>
    /// <returns>
    /// A tuple of <c>(rows, error)</c>. <c>error</c> is null on success; otherwise a
    /// human-readable message and <c>rows</c> is empty.
    /// </returns>
    public static (IReadOnlyList<CsvShotRow> Rows, string? Error) Parse(string content, bool skipHeader = true)
    {
        ArgumentNullException.ThrowIfNull(content);

        var rows = new List<CsvShotRow>();
        var firstNonEmpty = true;

        foreach (var rawLine in SplitLines(content))
        {
            if (string.IsNullOrWhiteSpace(rawLine))
                continue;

            // Drop the first non-empty line if it looks like a header row.
            if (skipHeader && firstNonEmpty)
            {
                firstNonEmpty = false;
                var firstCells = SplitLine(rawLine);
                if (LooksLikeHeader(firstCells))
                    continue;
            }

            firstNonEmpty = false;

            var fields = SplitLine(rawLine);
            if (fields.Count != 3)
                return (Array.Empty<CsvShotRow>(), $"Each row must have exactly 3 columns (name, notes, minimum clips). Got {fields.Count}.");

            var name = fields[0].Trim();
            var notes = fields[1].Trim();
            var rawMinimum = fields[2].Trim();

            if (string.IsNullOrEmpty(name))
                return (Array.Empty<CsvShotRow>(), "The shot name column must not be empty.");

            rows.Add(new CsvShotRow(name, string.IsNullOrWhiteSpace(notes) ? null : notes, string.IsNullOrWhiteSpace(rawMinimum) ? null : rawMinimum));
        }

        return (rows, null);
    }

    /// <summary>
    /// Splits <paramref name="content"/> into lines on <c>\r\n</c> or <c>\n</c>.
    /// </summary>
    private static IEnumerable<string> SplitLines(string content)
    {
        var lineStart = 0;
        for (var i = 0; i < content.Length; i++)
        {
            if (content[i] == '\r')
            {
                yield return content.Substring(lineStart, i - lineStart);
                lineStart = i + 1;
                if (i + 1 < content.Length && content[i + 1] == '\n')
                    i++;
            }
            else if (content[i] == '\n')
            {
                yield return content.Substring(lineStart, i - lineStart);
                lineStart = i + 1;
            }
        }

        if (lineStart < content.Length)
            yield return content.Substring(lineStart);
    }

    /// <summary>
    /// Splits a single CSV line into fields, honoring double-quoted fields and <c>""</c> escapes.
    /// </summary>
    private static IReadOnlyList<string> SplitLine(string line)
    {
        var fields = new List<string>();
        var field = new StringBuilder();
        var inQuotes = false;
        var i = 0;

        while (i < line.Length)
        {
            var c = line[i];

            if (inQuotes)
            {
                if (c == '"')
                {
                    if (i + 1 < line.Length && line[i + 1] == '"')
                    {
                        field.Append('"');
                        i += 2;
                        continue;
                    }

                    inQuotes = false;
                    i++;
                    continue;
                }

                field.Append(c);
                i++;
            }
            else
            {
                if (c == '"')
                {
                    inQuotes = true;
                    i++;
                }
                else if (c == ',')
                {
                    fields.Add(field.ToString());
                    field.Clear();
                    i++;
                }
                else
                {
                    field.Append(c);
                    i++;
                }
            }
        }

        fields.Add(field.ToString());
        return fields;
    }

    /// <summary>
    /// Returns true when the first line looks like a header rather than data. A row is treated as a
    /// header when every field is non-numeric AND at least one field contains a header-like token
    /// (name/notes/minimum/clip). This keeps a legitimate first-data row from being mistaken for a
    /// header when the file has no header at all.
    /// </summary>
    private static bool LooksLikeHeader(IReadOnlyList<string> cells)
    {
        if (cells.Count != 3)
            return false;

        var anyHeaderToken = false;
        foreach (var cell in cells)
        {
            var lower = cell.Trim().ToLowerInvariant();
            if (string.IsNullOrEmpty(lower))
                continue;

            if (IsNumericLower(lower))
                return false;

            if (lower.Contains("name")
                || lower.Contains("notes")
                || lower.Contains("note")
                || lower.Contains("min")
                || lower.Contains("clip"))
            {
                anyHeaderToken = true;
            }
        }

        return anyHeaderToken;
    }

    /// <summary>
    /// Returns true when <paramref name="value"/> is a plain numeric string (e.g. "3", "12").
    /// </summary>
    private static bool IsNumericLower(string value)
    {
        if (string.IsNullOrEmpty(value))
            return false;

        foreach (var c in value)
        {
            if (!char.IsDigit(c))
                return false;
        }

        return true;
    }
}
