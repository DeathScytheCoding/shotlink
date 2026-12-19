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
    public const int MaxInputCharacters = 5 * 1024 * 1024;
    public const int MaxRows = 100_000;
    public const int MaxFieldCharacters = 64 * 1024;
    /// <summary>
    /// Parses the raw CSV text into <see cref="CsvShotRow"/> values.
    /// </summary>
    /// <param name="content">The full CSV text.</param>
    /// <param name="skipHeader">True to drop the first non-empty line if it looks like a header.</param>
    /// <returns>
    /// A tuple of <c>(rows, error)</c>. <c>error</c> is null on success; otherwise a
    /// human-readable message and <c>rows</c> is empty.
    /// </returns>
    public static (IReadOnlyList<CsvShotRow> Rows, string? Error) Parse(string content, bool skipHeader = true,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(content);
        if (content.Length > MaxInputCharacters)
            return (Array.Empty<CsvShotRow>(), $"The CSV exceeds the supported limit of {MaxInputCharacters:N0} characters.");
        content = content.TrimStart('\uFEFF');

        var rows = new List<CsvShotRow>();
        var firstNonEmpty = true;

        // Split into records while tracking quote state so that newlines embedded inside
        // quoted fields (valid in RFC 4180) do not prematurely end a record.
        foreach (var record in SplitRecords(content, cancellationToken))
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(record))
                continue;

            if (!HasValidQuoteStructure(record))
                return (Array.Empty<CsvShotRow>(), "A CSV row contains malformed quoting.");

            // Drop the first non-empty line if it looks like a header row.
            if (skipHeader && firstNonEmpty)
            {
                firstNonEmpty = false;
                var firstCells = SplitLine(record);
                if (LooksLikeHeader(firstCells))
                    continue;
            }

            firstNonEmpty = false;

            var fields = SplitLine(record);
            if (fields.Count != 3)
                return (Array.Empty<CsvShotRow>(), $"Each row must have exactly 3 columns (name, notes, minimum clips). Got {fields.Count}.");
            if (fields.Any(field => field.Length > MaxFieldCharacters))
                return (Array.Empty<CsvShotRow>(), $"A CSV field exceeds the supported limit of {MaxFieldCharacters:N0} characters.");

            var name = fields[0].Trim();
            var notes = fields[1].Trim();
            var rawMinimum = fields[2].Trim();

            if (string.IsNullOrEmpty(name))
                return (Array.Empty<CsvShotRow>(), "The shot name column must not be empty.");

            // Reject an invalid, nonblank minimum so the import fails loudly instead of
            // silently discarding the requested constraint.
            if (!string.IsNullOrWhiteSpace(rawMinimum) && !IsValidMinimum(rawMinimum))
                return (Array.Empty<CsvShotRow>(), $"The minimum clips value '{rawMinimum}' is not a valid non-negative integer.");

            rows.Add(new CsvShotRow(name, string.IsNullOrWhiteSpace(notes) ? null : notes, string.IsNullOrWhiteSpace(rawMinimum) ? null : rawMinimum));
            if (rows.Count > MaxRows)
                return (Array.Empty<CsvShotRow>(), $"The CSV exceeds the supported limit of {MaxRows:N0} shots.");
        }

        return (rows, null);
    }

    /// <summary>
    /// Splits <paramref name="content"/> into records (one per logical CSV row). Line endings are
    /// normalized to LF first. A record boundary is only honored when the parser is not inside a
    /// quoted field, so embedded newlines (valid in RFC 4180) are preserved within the record.
    /// </summary>
    private static IEnumerable<string> SplitRecords(string content, CancellationToken cancellationToken)
    {
        var normalized = content.Replace("\r\n", "\n").Replace("\r", "\n");

        var current = new StringBuilder();
        var inQuotes = false;
        var i = 0;

        // Track quote state only to decide whether a newline is a record boundary; every other
        // character is copied verbatim so SplitLine can still strip the surrounding quotes and
        // unescape "" -> ".
        while (i < normalized.Length)
        {
            if ((i & 4095) == 0)
                cancellationToken.ThrowIfCancellationRequested();
            var c = normalized[i];

            if (c == '"')
            {
                inQuotes = !inQuotes;
                current.Append(c);
                i++;
            }
            else if (c == '\n' && !inQuotes)
            {
                yield return current.ToString();
                current.Clear();
                i++;
            }
            else
            {
                current.Append(c);
                i++;
            }
        }

        // Emit the trailing record when the content does not end with a newline.
        if (current.Length > 0)
            yield return current.ToString();
    }

    /// <summary>
    /// Returns true when <paramref name="value"/> is a non-negative integer that fits in an
    /// <see cref="int"/>. Rejects nonnumeric, negative, and overflowing values so the caller can
    /// surface them as import errors.
    /// </summary>
    private static bool IsValidMinimum(string value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return false;

        return int.TryParse(value, NumberStyles.None, CultureInfo.InvariantCulture, out var parsed)
            && parsed >= 0;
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
    /// Returns true only when the first row exactly matches a supported column heading set.
    /// </summary>
    private static bool LooksLikeHeader(IReadOnlyList<string> cells)
    {
        if (cells.Count != 3)
            return false;

        return IsHeader(cells[0], "name", "shot", "shot name")
            && IsHeader(cells[1], "notes", "note", "description")
            && IsHeader(cells[2], "minimum", "min", "minimum clips", "min clips",
                "minimum clips wanted", "min clips wanted");
    }

    private static bool IsHeader(string value, params string[] accepted)
    {
        var normalized = string.Join(' ', value.Trim().ToLowerInvariant().Split((char[]?)null,
            StringSplitOptions.RemoveEmptyEntries));
        return accepted.Contains(normalized, StringComparer.Ordinal);
    }

    private static bool HasValidQuoteStructure(string record)
    {
        var inQuotes = false;
        var afterClosingQuote = false;
        var atFieldStart = true;

        for (var i = 0; i < record.Length; i++)
        {
            var c = record[i];
            if (inQuotes)
            {
                if (c != '"')
                    continue;
                if (i + 1 < record.Length && record[i + 1] == '"')
                {
                    i++;
                    continue;
                }
                inQuotes = false;
                afterClosingQuote = true;
                continue;
            }

            if (afterClosingQuote)
            {
                if (c != ',')
                    return false;
                afterClosingQuote = false;
                atFieldStart = true;
                continue;
            }

            if (c == ',')
            {
                atFieldStart = true;
                continue;
            }
            if (c == '"')
            {
                if (!atFieldStart)
                    return false;
                inQuotes = true;
                atFieldStart = false;
                continue;
            }
            atFieldStart = false;
        }

        return !inQuotes;
    }
}
