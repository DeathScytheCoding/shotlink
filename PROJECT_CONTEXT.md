# Project Context

> Last updated: 2026-11-02 (04:10 UTC)
> Session: Shot page editor (Add/Import buttons + selection-driven editor)
> Branch: `feature/shot-page` (working from `e:/Software Projects/shotlink`)

## What's In Progress

Planned (NOT implemented) the Shot page editor — replace the current Shot-page `+ Add Shot` /
`Edit Shot` toolbar with a "Shots" title + **Add**/**Import** buttons, and a right-pane editor that
populates on shot selection. Full plan: `plans/shot-page-editor.md`.

## Current State

The prior bug-fix task (status-bar pinning, enum tab selection, shared shot list) is complete and
green. Nothing else implemented yet.

## Recent Decisions

- **Shot page editor (DRAFT, not coded):**
  - **Edit-only** right pane — a shot must be selected to populate the editor; creation happens only
    via the **Add** button/dialog. No create-in-pane.
  - **Import** button: rendered but **disabled**, tooltip "Coming soon" (deferred).
  - Editor fields: **Name, Notes, Minimum Clips** only — reuse existing `ShotListViewModel.UpdateShotAsync`.
  - **Populated once on selection** (NOT live-bound); Save commits a batch update.
  - **Save** enabled only when a shot is selected (`CanSaveEditor`); **Cancel** clears the fields.
  - `CanSaveEditor` state lives on `ShotListViewModel` (UI-agnostic/testable).
  - No new Core tests — purely UI composition.
  - See `plans/shot-page-editor.md` for the full per-file change list (`ShotListViewModel`,
    new `ShotEditorPane.axaml`/`.cs`, `MainWindow.axaml` Shot `<TabItem>`).

## Landmines

- **`AvaloniaPropertyChangedEventArgs` API:** this Avalonia build does NOT expose `PropertyId` on
  the event args. Don't try to filter on `e.PropertyId == Window.WindowStateProperty` — refresh the
  glyph unconditionally instead.
- **`ApplyDiff` is unreliable here:** it silently fails (no error message) and can leave partial
  edits in place. When a target file has been touched repeatedly, prefer `git checkout -- <file>`
  to restore it, then `write_to_file` the whole file — don't retry the same `apply_diff`.
- **`apply_diff` marker collision:** `PROJECT_CONTEXT.md` bullet points contain `=======` lines,
  which collide with the diff separator. Rewrite the file with `write_to_file` when editing it.
- **`apply_diff` and Shot page XAML:** the Shot `<TabItem>` in `MainWindow.axaml` is a large block
  (~lines 244-289). Prefer `git checkout -- MainWindow.axaml` + `write_to_file` for the restructure
  over a surgical diff.

## Resume Here

1. Implement the Shot page editor per `plans/shot-page-editor.md`:
   - `ShotListViewModel`: add `[NotifyPropertyChangedFor(nameof(CanSaveEditor))]` on `_selectedShot`
     and a `CanSaveEditor` computed property.
   - Create `src/Shotlink.Desktop/Views/ShotEditorPane.axaml` + `.cs` (3 fields, populated on
     selection, Save/Cancel, empty-state placeholder; reuses `ShotFormHelper`).
   - Rework the Shot `<TabItem>` in `MainWindow.axaml`: "Shots" title + **Add** (existing
     `OnAddShotClicked`) / disabled **Import** header over the shared `ShotListPane`, plus
     `ShotEditorPane` in the right column. Link page untouched.
2. Build `dotnet build Shotlink.slnx`; test `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
3. Note: the editor pane's status-message reporting currently needs a small visual-tree walk to reach
   the `MainWindowViewModel` transient status — flagged as optional in the plan (Save can rely on the
   returned `(Success, Message)` alone).

## Environment & Setup

- .NET 10, EF Core 9 (Sqlite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx` (0 warnings / 0 errors). Test:
  `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (132 tests, all passing).
- SQLite CVE-2025-6965 patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` native-only swap (in csproj).
- Global tool needed for migrations: `dotnet-ef` (installed 10.0.13).
