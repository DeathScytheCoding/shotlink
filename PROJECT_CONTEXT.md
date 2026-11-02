# Project Context

> Last updated: 2026-11-02 (07:30 UTC)
> Session: Shot page editor — polish (Save fix, margins, button reorg) + width-matching
> Branch: `feature/shot-page` (working from `e:/Software Projects/shotlink`)

## What's In Progress

The Shot page editor is implemented, green, and polished. The remaining open item is a **width
normalization** task (see "Resume Here") — making the Shot-page editor the same width as the
Link-page Media Files pane so content doesn't resize when switching pages. Unstarted.

## Current State

Shot page editor is implemented and green (132 tests passing, build clean). Additional polish done
this session:

- **Save-button bug fixed:** the Save/Cancel buttons in `ShotEditorPane.axaml` had no `Click`
  handlers wired, so edits were never persisted. Added `Click="OnSaveClicked"` /
  `Click="OnCancelClicked"` (code-behind methods already existed).
- **Shot page margins** now match the Link page (distance from window edge, inter-element spacing).
- **Link page Media Files buttons** ("Add Video Files"/"Refresh") moved to the **right** side
  (`HorizontalAlignment Left → Right`); subtitle under "Media Files" removed, buttons right-aligned.
- **Shot page left pane** reorganized into 3 rows: "Shots" title on top, right-aligned Add/Import
  buttons below it, then the shared `ShotListPane`.

## Recent Decisions

- **Shot page editor is edit-only** (per `plans/shot-page-editor.md`): a shot must be selected to
  populate the editor; creation is via the **Add** dialog only. **Import** is rendered disabled
  ("Coming soon"). Fields: Name / Notes / Minimum Clips only. Populated once on selection (not
  live-bound); Save commits a batch update. `CanSaveEditor` state lives on `ShotListViewModel`.
- **Status reporting** for Save goes through a visual-tree walk in
  `src/Shotlink.Desktop/Helpers/MainWindowHelper.cs` to reach `MainWindowViewModel.ShowTransientStatus`.

## Landmines

- **Shot page editor Save needs XAML `Click` wiring:** the Save/Cancel `Button`s must declare
  `Click="OnSaveClicked"` / `Click="OnCancelClicked"` in XAML — the code-behind methods exist but
  are NOT subscribed automatically. Without the XAML Click wiring, Save does nothing.
- **`AvaloniaPropertyChangedEventArgs` API:** this Avalonia build does NOT expose `PropertyId` on
  the event args. Refresh the glyph unconditionally instead of filtering.
- **`apply_diff` is unreliable here:** it silently fails and can leave partial edits. When a target
  file has been touched repeatedly, prefer `git checkout -- <file>` + `write_to_file` the whole
  file rather than retrying the same `apply_diff`.
- **`apply_diff` marker collision:** `PROJECT_CONTEXT.md` bullet points contain `=======` lines that
  collide with the diff separator. Rewrite it with `write_to_file` when editing.
- **Shot `<TabItem>` in `MainWindow.axaml`** is a large block (~lines 244-289). Prefer
  `git checkout -- MainWindow.axaml` + `write_to_file` for restructures over a surgical diff.
- **`DbContextOptions<ProductionContext>` is a singleton**; ViewModels create a short-lived
  `ProductionContext` per operation. Never share a context across calls/tasks.

## Resume Here

1. **Width normalization (unstarted):** make the Shot-page editor (`ShotEditorPane` column) the same
   width as the Link-page Media Files pane, so the shared content doesn't resize when switching
   between pages. Inspect `MainWindow.axaml` — the Link page Media Files pane and the Shot page
   editor currently have different widths. Keep margins aligned with the rest of the page.
2. Build `dotnet build Shotlink.slnx`; test
   `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.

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
  `OnAddShotClicked`) / disabled **Import** header over the shared `ShotListPane`, plus
  `ShotEditorPane` in the right column. Link page Media Files buttons moved right; subtitle removed.
- Build clean (0 warnings / 0 errors); 132 tests passing.

## Environment & Setup

- .NET 10, EF Core 9 (Sqlite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx` (0 warnings / 0 errors). Test:
  `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (132 tests, all passing).
- SQLite CVE-2025-6965 patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` native-only swap (in csproj).
- Global tool needed for migrations: `dotnet-ef` (installed 10.0.13).
