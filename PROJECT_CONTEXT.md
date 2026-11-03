# Project Context

> Last updated: 2026-11-03 (00:50 UTC)
> Session: Implementation review — all three plans verified complete; CSV parser refactor plan created
> Branch: `feature/shot-page` (working from `e:/Software Projects/shotlink`)

## What's In Progress

A single easy refactor remains: simplify the CSV parser line splitting (`plans/csv-parser-refactor.md`). All three major features (page navigation, shot page editor, CSV import) are fully implemented and verified.

## Current State

- **Page Navigation:** Complete. `AppPage` enum + `SelectedPage` property in Core; 3-tab `TabControl` (Shot/Link/Transfer) in Desktop with per-tab `IsSelected` binding via `PageToIsSelectedConverter`.
- **Shot Page Editor:** Complete. `CanSaveEditor` state on `ShotListViewModel`; `ShotEditorPane` user control with Name/Notes/Minimum Clips fields, selection-driven population, Save/Cancel handlers with XAML Click wiring; "Shots" title + Add/Import buttons in header row.
- **CSV Import:** Complete. RFC 4180 parser (`CsvShotImporter.Parse`); `ImportShotsFromCsvAsync` with single-transaction insert, case-insensitive dedupe, append order; `DropDownButton` UI with file picker and status-bar reporting.
- **Tests:** 148 passing (including 14 CSV parser tests + 5 import integration tests). Build clean (0 warnings/errors).

## Recent Decisions

- **Width normalization dropped entirely** — user decision to not pursue matching Shot page editor width to Link page Media Files pane.
- **CSV parser refactoring approved** — simplify `SplitLines` from manual character loop to `.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n')`. Plan created at `plans/csv-parser-refactor.md`.
- **Transfer page placeholder deferred** — right column still shows "Clips linked to the selected shot" placeholder; no plans to implement soon.

## New Feature: CSV Import (IMPLEMENTED)

Implemented per `plans/csv-import.md`. All decisions resolved and implemented:
- Import control = `DropDownButton` with single `CSV…` menu item in `MenuFlyout`.
- Picker = `OpenFilePickerAsync` filtered to `*.csv`.
- Import order = CSV order for the batch, appended below existing shots.
- Duplicates = skipped (case-insensitive name match); skipped count reported.
- Format = RFC 4180, manual parser, no external package.
- Files: `CsvShotImporter.cs`, `ImportShotsFromCsvAsync` on `ShotListViewModel`, `OnImportCsvClicked` handler, DropDownButton in XAML, 19 tests.

## New Feature: Shot Page Editor (IMPLEMENTED)

Implemented per `plans/shot-page-editor.md`. Edit-only model — a shot must be selected to populate the editor; creation via Add dialog only.
- `CanSaveEditor` property with `[NotifyPropertyChangedFor]` on `ShotListViewModel`.
- `ShotEditorPane.axaml` + `.cs` with Name/Notes/Minimum Clips fields, Save/Cancel handlers.
- XAML Click wiring confirmed for all buttons.
- `MainWindowHelper.StatusSender` helper for transient status reporting.

## New Feature: Page Navigation (IMPLEMENTED)

Implemented per `plans/page-navigation.md`. UI-only composition in Desktop.
- `AppPage { Shot = 0, Link = 1, Transfer = 2 }` enum in Core.
- `SelectedPage` observable property on `MainWindowViewModel`, defaults to `Link`.
- `TabControl TabStripPlacement="Bottom"` with 3 static `TabItem`s.
- Link page content preserved exactly; selection state maintained across tab switches.
- Status bar pinned to bottom via Grid layout (RowDefinitions="Auto,*,Auto").

## Landmines

- **Shot page editor Save needs XAML `Click` wiring:** the Save/Cancel `Button`s must declare `Click="OnSaveClicked"` / `Click="OnCancelClicked"` in XAML — the code-behind methods exist but are NOT subscribed automatically. Without the XAML Click wiring, Save does nothing.
- **`AvaloniaPropertyChangedEventArgs` API:** this Avalonia build does NOT expose `PropertyId` on the event args. Refresh the glyph unconditionally instead of filtering.
- **`apply_diff` marker collision:** `PROJECT_CONTEXT.md` bullet points contain `=======` lines that collide with the diff separator. Rewrite it with `write_to_file` when editing.
- **CSV `DropDownButton.Flyout` needs a `MenuFlyout`, not `ContextMenu`:** `ContextMenu` is not a `FlyoutBase` and raises Avalonia error AVLN3000. Use `<DropDownButton.Flyout><MenuFlyout>…</MenuFlyout></DropDownButton.Flyout>`.
- **CSV header heuristic requires exactly 3 columns:** `CsvShotImporterLooksLikeHeader` returns false for rows with the wrong field count so malformed rows surface the "exactly 3 columns" error instead of being silently treated as a header.
- **Import `DropDownButton` is taller than the Add `Button`:** the Fluent theme sets a hardcoded `MinHeight=32` on `DropDownButton` (`DropDownButtonMinHeight`), so it doesn't size to content like a `Button` does. Fixed with `MinHeight="0"` on `ImportButton`.
- **`DbContextOptions<ProductionContext>` is a singleton;** ViewModels create a short-lived `ProductionContext` per operation. Never share a context across calls/tasks.

## Resume Here

1. **CSV parser refactor (easy, low-risk):** Apply the change in `plans/csv-parser-refactor.md` — replace the manual character-loop `SplitLines` implementation with `.Replace("\r\n", "\n").Replace("\r", "\n").Split('\n')`. Run tests to confirm all 148 still pass.

## Completed

**Shot page editor** (per `plans/shot-page-editor.md`):
- `ShotListViewModel.CanSaveEditor` + `[NotifyPropertyChangedFor(nameof(CanSaveEditor))]` on `_selectedShot` (Core).
- `src/Shotlink.Desktop/Views/ShotEditorPane.axaml` + `.cs` — 3 fields (Name / Notes / Minimum Clips), populated once on selection, Save/Cancel (with XAML Click wiring), empty-state placeholder; reuses `ShotFormHelper`.
- `src/Shotlink.Desktop/Helpers/MainWindowHelper.cs` — visual-tree walk to the owning `MainWindow` for transient status reporting.
- `MainWindow.axaml` Shot `<TabItem>`: "Shots" title + right-aligned **Add** / **Import** `DropDownButton` over the shared `ShotListPane`, plus `ShotEditorPane` in the right column.

**CSV import** (per `plans/csv-import.md`):
- `src/Shotlink.Core/Import/CsvShotImporter.cs` — RFC 4180 parser (`Parse` returns `(rows, error)`), quoted fields / `""` escaping / CRLF+LF / optional header.
- `src/Shotlink.Core/ViewModels/ShotListViewModel.cs` — `ImportShotsFromCsvAsync`: single-transaction insert, case-insensitive dedupe (within-file and already-present), append view models in CSV order, project marked dirty, `HasShots=true`, skipped-count reporting.
- `src/Shotlink.Desktop/MainWindow.axaml` + `.cs` — `DropDownButton` → `MenuFlyout` → `CSV…` item; `OnImportCsvClicked` file picker (`*.csv`) + status-bar reporting.
- `tests/Shotlink.Tests/Import/CsvShotImporterTests.cs` — 14 parser unit tests.
- `tests/Shotlink.Tests/ShotListViewModelTests.cs` — 5 import integration tests.

**Page navigation** (per `plans/page-navigation.md`):
- `src/Shotlink.Core/ViewModels/MainWindowViewModel.cs` — `AppPage` enum + `SelectedPage` observable property.
- `src/Shotlink.Desktop/MainWindow.axaml` — 3-tab `TabControl` with Shot/Link/Transfer pages; Link page content preserved exactly.
- `src/Shotlink.Desktop/Helpers/PageToIsSelectedConverter.cs` — converter for per-tab `IsSelected` binding.

## Environment & Setup

- .NET 10, EF Core 9 (Sqlite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx` (0 warnings / 0 errors). Test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (148 tests, all passing).
- SQLite CVE-2025-6965 patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` native-only swap (in csproj).
- Global tool needed for migrations: `dotnet-ef` (installed 10.0.13).
