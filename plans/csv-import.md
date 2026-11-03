# Plan: Shot Page — CSV Import (FINAL)

Scope: CSV import of shots on the Shot page. New Core view-model method + a thin CSV-parsing helper in `Shotlink.Core`; new `DropDownButton` + file-picker wiring in `Shotlink.Desktop`. No schema change, no new migration, no new dependency.

## Resolved decisions

| # | Decision | Answer |
|---|----------|--------|
| D1 | Import control widget | `DropDownButton` (button + chevron) showing a single `CSV` menu item on press. |
| D2 | Picker | `OpenFilePickerAsync` filtered to `*.csv` (user picks the file directly). |
| D3 | Import ordering | CSV order applies only to the imported batch; appended after existing shots in exact CSV row order. Existing shots keep their own order. New shots get a fresh `CreatedAt` so they sort below. |
| D4 | Duplicate handling | Skip exact duplicate names (already-present in the project OR a duplicate within the CSV). Import the rest. Report skipped count. |
| D5 | CSV format | RFC 4180: comma-delimited, double-quoted fields w/ `""` escaping, CRLF/LF line endings, optional header row. Manual parser, no external package. |
| D6 | CSV columns | `[shot name], [shot notes], [minimum clips]` (columns 1, 2, 3). |
| D7 | Where logic lives | Parsing + persistence in `Shotlink.Core`; picker/dropdown wiring in `Shotlink.Desktop`. |

## Resolved ambiguities (not asked — auto-resolved)

- **Minimum-clips parsing:** reuse `int.TryParse` on the trimmed 3rd field; empty/whitespace = `null` (no minimum); invalid or negative → counted as a parse error for that row. Mirrors existing `ShotFormHelper.TryParseMinimum` rules.
- **Notes column:** empty/whitespace = `null` (matches `CreateShotAsync`).
- **Report channel:** user-facing counts go through the transient status bar (`StatusBarMessage` / `ShowTransientStatus`), error messages via `ShowTransientStatus(severity: Error)`.

---

## Files to change / create

| File | Action |
|------|--------|
| `src/Shotlink.Core/Import/CsvShotImporter.cs` | **Create** — RFC 4180 parser + line splitter. |
| `src/Shotlink.Core/ViewModels/ShotListViewModel.cs` | **Edit** — add `ImportShotsFromCsvAsync(csvPath)`. |
| `src/Shotlink.Desktop/MainWindow.axaml.cs` | **Edit** — add `OnImportClicked` + `OnImportCsvClicked` handlers. |
| `src/Shotlink.Desktop/MainWindow.axaml` | **Edit** — replace the placeholder `Import` button (line ~277) with a `DropDownButton`. |
| `tests/Shotlink.Tests/Import/CsvShotImporterTests.cs` | **Create** — unit tests for the parser. |
| `tests/Shotlink.Tests/ShotListViewModelTests.cs` (append) | **Edit** — tests for `ImportShotsFromCsvAsync` (append order, dedupe, error handling). |

---

## 1. `CsvShotImporter` — create

`src/Shotlink.Core/Import/CsvShotImporter.cs`

```csharp
using System.Globalization;

namespace Shotlink.Core.Import;

/// <summary>
/// A single parsed CSV line: a shot name, optional notes, and an optional minimum-clip count.
/// </summary>
public sealed record CsvShotRow(string Name, string? Notes, string? RawMinimum);

/// <summary>
/// Minimal RFC 4180 CSV parser: comma-delimited, double-quoted fields, "" escaping,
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
    /// A tuple of (rows, error). <paramref name="error"/> is null on success; otherwise a
    /// human-readable message and <paramref name="rows"/> is empty.
    /// </returns>
    public static (IReadOnlyList<CsvShotRow> Rows, string? Error) Parse(string content, bool skipHeader = true)
    {
        ...
    }
}
```

Parser rules (return `(empty, error)` on the first malformed field):
- Split into lines on `\r\n` or `\n`.
- Skip blank lines.
- If `skipHeader` and this is the first non-empty line, drop it **only if** the first cell is not numeric-looking OR contains "name"/"note"/"min"/"clip" — otherwise treat it as data. (Header detection heuristic; see test cases.)
- Each data line: split respecting quoted fields (`"` ... `"`, `""` → `"`). Expect exactly 3 fields; more than 3 is an error; fewer than 3 is an error.
- Trim each field of surrounding whitespace after unquoting. `Name` is required (non-empty after trim); if empty, return an error. `Notes` and `RawMinimum` are optional.
- Return `(rows, null)` on success.

> NOTE: The header-detection heuristic is a judgment call. If the user's CSV has no header, the first shot row must not be mistaken for a header. The rule "drop first line only if it contains a header-like token" is safe for both cases. Confirm this matches your data.

---

## 2. `ShotListViewModel.ImportShotsFromCsvAsync` — add

In `src/Shotlink.Core/ViewModels/ShotListViewModel.cs`, add after `CreateShotAsync`:

```csharp
/// <summary>
/// Imports shots from a CSV file (columns: name, notes, minimum clips) and appends them below
/// the existing shots in CSV order. Duplicate names (already present or repeated in the file) are
/// skipped. Persists all new shots in a single transaction, then appends their view models.
/// Returns (success, message). Success is false only for a fatal failure (file/parse/DB); individual
/// skipped duplicates do not make the call fail.
/// </summary>
public async Task<(bool Success, string Message)> ImportShotsFromCsvAsync(string csvPath)
{
    await using var context = new ProductionContext(_dbOptions);

    try
    {
        var content = await File.ReadAllTextAsync(csvPath);
        var (rows, parseError) = CsvShotImporter.Parse(content);
        if (parseError is not null)
            return (false, parseError);

        if (rows.Count == 0)
            return (false, "The CSV file contains no shots to import.");

        // Load existing names once to enforce dedupe (already-present + within-file).
        var existingNames = (await context.Shots.Select(s => s.Name).ToListAsync())
            .ToHashSet(StringComparer.OrdinalIgnoreCase);

        var toAdd = new List<CsvShotRow>();
        var skipped = 0;
        foreach (var row in rows)
        {
            if (existingNames.Contains(row.Name))
            {
                skipped++;
                continue;
            }
            existingNames.Add(row.Name); // prevent duplicates within the CSV
            toAdd.Add(row);
        }

        if (toAdd.Count == 0)
            return (true, $"All {rows.Count} shot(s) were duplicates; nothing imported.");

        var created = new List<Shot>();
        foreach (var row in toAdd)
        {
            int? minimum = ParseMinimum(row.RawMinimum);
            var shot = new Shot
            {
                Name = row.Name,
                Notes = string.IsNullOrWhiteSpace(row.Notes) ? null : row.Notes,
                Status = ShotStatus.Missing,
                MinimumClipsWanted = minimum
            };
            context.Shots.Add(shot);
            created.Add(shot);
        }

        await context.SaveChangesAsync();
        _projectService?.MarkDirty();

        // Append view models in CSV order (after existing shots).
        foreach (var shot in created)
            Shots.Add(new ShotItemViewModel(shot, Enumerable.Empty<LinkedClip>(), this));
        HasShots = true;

        var message = skipped > 0
            ? $"Imported {created.Count} shot(s); skipped {skipped} duplicate(s)."
            : $"Imported {created.Count} shot(s).";
        return (true, message);
    }
    catch (Exception ex)
    {
        _logger.LogError(ex, "Failed to import shots from '{CsvPath}'.", csvPath);
        return (false, $"Error importing shots: {ex.Message}");
    }
}

private static int? ParseMinimum(string? raw)
{
    if (string.IsNullOrWhiteSpace(raw)) return null;
    return int.TryParse(raw.Trim(), out var parsed) && parsed >= 0 ? parsed : (int?)null;
}
```

Key points:
- **Dedupe is name-based, case-insensitive**, matching the "exact duplicate names" rule.
- **Single `SaveChangesAsync`** = one transaction.
- **Append order**: `Shots.Add` in `created` order = CSV order, which places them after existing items.
- **`HasShots = true`** so the empty-state placeholder clears.
- **`MinimumClipsWanted`** uses the same non-negative rule as `CreateShotAsync`.

---

## 3. `ShotListViewModel` tests — append

`tests/Shotlink.Tests/ShotListViewModelTests.cs` — add:

- `ImportShotsFromCsvAsync_AppendsRowsInCsvOrder` — seed 2 shots, import 3, assert final order is [existing 2, new 3] and DB count = 5.
- `ImportShotsFromCsvAsync_SkipsDuplicates` — seed a shot named "A", import CSV with "A", "B", "A"; assert only "B" imported, returns success with skipped count = 2.
- `ImportShotsFromCsvAsync_ReturnsFalse_OnMalformedRow` — CSV with 2 fields; assert `(false, _)`.
- `ImportShotsFromCsvAsync_PersistsAndMarksDirty` — assert `MarkDirty` was called and rows persisted to DB.

Use the existing `TestDatabase` / `Create()` helper pattern.

---

## 4. `CsvShotImporter` tests — create

`tests/Shotlink.Tests/Import/CsvShotImporterTests.cs`:

- Header row is dropped when present.
- Quoted fields with commas and `""` escapes parse correctly.
- Unquoted fields parse; surrounding whitespace trimmed.
- Empty name → error.
- Wrong field count (1 or 4) → error.
- CRLF and LF both handled.
- No-header file: first row is imported as data.

---

## 5. `MainWindow.axaml` — replace the placeholder Import button

Current placeholder (lines ~277–281):

```xml
<Button Content="Import"
        Padding="12,4"
        IsEnabled="False"
        ToolTip.Tip="Import clips into the selected shot. Coming soon."/>
```

Replace with a `DropDownButton` from `Avalonia.Controls`:

```xml
<DropDownButton x:Name="ImportButton"
                Content="Import"
                Padding="12,4"
                IsEnabled="{Binding ProjectBar.IsProjectOpen}"
                ToolTip.Tip="Import shots from a file.">
    <DropDownButton.Menu>
        <ContextMenu>
            <MenuItem x:Name="ImportCsvMenuItem" Header="CSV…" Click="OnImportCsvClicked"/>
        </ContextMenu>
    </DropDownButton.Menu>
</DropDownButton>
```

- Namespace: add `xmlns:controls="using:Avalonia.Controls"` to the `<Window>` tag (verify it isn't already present).
- `IsEnabled` binds to `ProjectBar.IsProjectOpen` (same binding as the existing `Add` button) — this satisfies the "disabled when no project is loaded" requirement.
- `DropDownButton` is in `Avalonia.Controls` (Avalonia 12 ships it).

---

## 6. `MainWindow.axaml.cs` — add handlers

```csharp
private async void OnImportClicked(object? sender, RoutedEventArgs e)
{
    // Handled by the DropDownButton menu; retained as a fallback for the button itself.
}

private async void OnImportCsvClicked(object? sender, RoutedEventArgs e)
{
    if (DataContext is not MainWindowViewModel mainVm) return;

    // Guard: a project must be open.
    if (mainVm.ProjectBar.IsProjectOpen is false)
        return;

    var topLevel = TopLevel.GetTopLevel(this);
    if (topLevel is null) return;

    var files = await topLevel.StorageProvider.OpenFilePickerAsync(new FilePickerOpenOptions
    {
        Title = "Import Shots from CSV",
        AllowMultiple = false,
        FileTypeFilter = new[]
        {
            new FilePickerFileType("CSV Files")
            {
                Patterns = new[] { "*.csv" },
            },
        },
    });

    if (files.Count == 0) return;

    var path = files[0].Path.LocalPath;
    var (success, message) = await mainVm.ShotList.ImportShotsFromCsvAsync(path);

    if (success)
        mainVm.StatusBarMessage = message;
    else
        mainVm.ShowTransientStatus(message, StatusBarSeverity.Error);
}
```

Notes:
- `StatusBarSeverity` is `Shotlink.Core.ViewModels.StatusBarSeverity` (already referenced in the file via `ShowTransientStatus(severity)` — confirm the `using`).
- The `Import` button click wiring: the dropdown is triggered by the `DropDownButton` itself, so no `Click` handler is needed on the button portion — only `OnImportCsvClicked` on the menu item.

---

## Build & verify

- `dotnet build Shotlink.slnx` (must be green).
- `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (all green, including new tests).
- Manual: open a project (so the button is enabled), press Import → CSV → pick a file → confirm shots append in CSV order below existing ones, duplicates skipped, status bar reports counts.

## Edge cases covered

- No project open → button disabled (D4-equivalent behavior).
- Empty CSV / no rows → user-facing "no shots to import".
- Malformed CSV → error surfaced, no partial insert.
- Per-file failures do not abort the scan (this is import, not scan, but single-transaction atomicity means any failure rolls back cleanly).
