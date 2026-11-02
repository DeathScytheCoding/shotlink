# Project Context

> Last updated: 2026-11-02 (08:36 UTC)
> Session: Shot page CSV import — implemented (Import DropDownButton, CSV picker, append/dedupe)
> Branch: `feature/shot-page` (working from `e:/Software Projects/shotlink`)

## What's In Progress

The **width normalization** task (Shot-page editor vs Link-page Media Files pane width) is
unstarted. CSV import is implemented and green.

## Current State

Shot page editor + CSV import are both implemented and green (148 tests passing, build clean).
CSV import is implemented per `plans/csv-import.md`; see "Completed".

## Recent Decisions

- **Shot page editor is edit-only** (per `plans/shot-page-editor.md`): a shot must be selected to
  populate the editor; creation is via the **Add** dialog only. **Import** is a `DropDownButton`
  with a single `CSV…` menu item. Fields: Name / Notes / Minimum Clips only. Populated once on
  selection (not live-bound); Save commits a batch update. `CanSaveEditor` state lives on
  `ShotListViewModel`.

## New Feature: CSV Import (IMPLEMENTED)

Implemented per `plans/csv-import.md`. Plan resolved with the user:
- Import control = `DropDownButton` (button + chevron) with a single `CSV…` menu item.
- Picker = `OpenFilePickerAsync` filtered to `*.csv`.
- Import order = CSV order for the batch, appended below existing shots; existing shots keep order.
- Duplicates = skipped (case-insensitive name match, within-file and already-present); skipped count
  reported.
- Format = RFC 4180 (quoted fields, `""` escaping, CRLF/LF, optional header), no external package.
- CSV columns: `[shot name], [shot notes], [minimum clips]`.
- Files:
  - `src/Shotlink.Core/Import/CsvShotImporter.cs` — create, RFC 4180 parser returning `(rows, error)`.
  - `src/Shotlink.Core/ViewModels/ShotListViewModel.cs` — add `ImportShotsFromCsvAsync` (single
    transaction insert, dedupe by case-insensitive name, append view models in CSV order, mark
    project dirty, `HasShots=true`).
  - `src/Shotlink.Desktop/MainWindow.axaml.cs` — add `OnImportCsvClicked` (file picker + status-bar
    reporting; error severity for failures).
  - `src/Shotlink.Desktop/MainWindow.axaml` — replace placeholder Import button with
    `DropDownButton` hosting a `MenuFlyout`, `IsEnabled="{Binding ProjectBar.IsProjectOpen}"`
    (disabled when no project).
  - `tests/Shotlink.Tests/Import/CsvShotImporterTests.cs` — create parser unit tests.
  - `tests/Shotlink.Tests/ShotListViewModelTests.cs` — append import tests (append order, dedupe,
    malformed handling, persist + MarkDirty, empty file).

## Landmines

- **Shot page editor Save needs XAML `Click` wiring:** the Save/Cancel `Button`s must declare
  `Click="OnSaveClicked"` / `Click="OnCancelClicked"` in XAML — the code-behind methods exist but
  are NOT subscribed automatically. Without the XAML Click wiring, Save does nothing.
- **`AvaloniaPropertyChangedEventArgs` API:** this Avalonia build does NOT expose `PropertyId` on
  the event args. Refresh the glyph unconditionally instead of filtering.
- **`apply_diff` marker collision:** `PROJECT_CONTEXT.md` bullet points contain `=======` lines that
  collide with the diff separator. Rewrite it with `write_to_file` when editing.
- **CSV `DropDownButton.Flyout` needs a `MenuFlyout`, not `ContextMenu`:** `ContextMenu` is not a
  `FlyoutBase` and raises Avalonia error AVLN3000. Use `<DropDownButton.Flyout><MenuFlyout>…</MenuFlyout></DropDownButton.Flyout>`.
- **CSV header heuristic requires exactly 3 columns:** `CsvShotImporterLooksLikeHeader` returns
  false for rows with the wrong field count so malformed rows surface the "exactly 3 columns"
  - error instead of being silently treated as a header.
- **Import `DropDownButton` is taller than the Add `Button`:** the Fluent theme sets a
 hardcoded `MinHeight=32` on `DropDownButton` (`DropDownButtonMinHeight`), so it doesn't
 size to content like a `Button` does. Fixed with `MinHeight="0"` on `ImportButton`.
- **`DbContextOptions<ProductionContext>` is a singleton**; ViewModels create a short-lived
 `ProductionContext` per operation. Never share a context across calls/tasks.

## Resume Here

1. **Width normalization (unstarted):** make the Shot-page editor (`ShotEditorPane` column) the same
   width as the Link-page Media Files pane, so the shared content doesn't resize when switching
   between pages. Inspect `MainWindow.axaml` — the Link page Media Files pane and the Shot page
   editor currently have different widths. Keep margins aligned with the rest of the page.

## Completed

**Shot page editor** (per `plans/shot-page-editor.md`):
- `ShotListViewModel.CanSaveEditor` + `[NotifyPropertyChangedFor(nameof(CanSaveEditor))]` on
  `_selectedShot` (Core).
- `src/Shotlink.Desktop/Views/ShotEditorPane.axaml` + `.cs` — 3 fields (Name / Notes / Minimum
  Clips), populated once on selection, Save/Cancel (with XAML `Click` wiring), empty-state
  placeholder; reuses `ShotFormHelper`.
- `src/Shotlink.Desktop/Helpers/MainWindowHelper.cs` — visual-tree walk to the owning `MainWindow`
  for transient status reporting.
- `MainWindow.axaml` Shot `<TabItem>`: "Shots" title + right-aligned **Add** (existing
  `OnAddShotClicked`) / **Import** `DropDownButton` over the shared `ShotListPane`, plus
  `ShotEditorPane` in the right column. Link page Media Files buttons moved right; subtitle removed.

**CSV import** (per `plans/csv-import.md`):
- `src/Shotlink.Core/Import/CsvShotImporter.cs` — RFC 4180 parser (`Parse` returns `(rows, error)`),
  quoted fields / `""` escaping / CRLF+LF / optional header.
- `src/Shotlink.Core/ViewModels/ShotListViewModel.cs` — `ImportShotsFromCsvAsync`: single-transaction
  insert, case-insensitive dedupe (within-file and already-present), append view models in CSV order,
  project marked dirty, `HasShots=true`, skipped-count reporting.
- `src/Shotlink.Desktop/MainWindow.axaml` + `.cs` — `DropDownButton` → `MenuFlyout` → `CSV…` item;
  `OnImportCsvClicked` file picker (`*.csv`) + status-bar reporting.
- `tests/Shotlink.Tests/Import/CsvShotImporterTests.cs` — parser unit tests.
- `tests/Shotlink.Tests/ShotListViewModelTests.cs` — 5 import tests (append order, dedupe,
  malformed, persist + MarkDirty, empty file).

## Environment & Setup

- .NET 10, EF Core 9 (Sqlite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx` (0 warnings / 0 errors). Test:
  `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (148 tests, all passing).
- SQLite CVE-2025-6965 patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` native-only swap (in csproj).
- Global tool needed for migrations: `dotnet-ef` (installed 10.0.13).
