> Last updated: 2026-11-04
> Session: Planning native file drag and drop from Transfer page
> Branch: `feature/transfer-page` (working from `e:/Software Projects/shotlink`)

## What's In Progress

Planning implementation of native file drag and drop from each attached clip in the Transfer page's right pane. The actionable implementation plan is `plans/transfer-page-drag-drop.md`.

## Current State

- Transfer page UI and clip list are implemented per `plans/transfer-page.md`.
- Transfer list currently exposes clip names and metadata, but not a project-resolved file path or missing-file state for dragging.
- Drag and drop is not implemented yet.
- Implementation target: drag a present clip as its original Windows file to Explorer, DaVinci Resolve's Media Pool, or another file-accepting app. Allow Copy only. Skip missing files, including files removed after the list loaded.
- Plan: `plans/transfer-page-drag-drop.md` (implementation steps, files, API guidance, tests, and manual acceptance checks).

## Recent Decisions

- **Drag payload:** use Avalonia 12 native file transfer (`DataFormat.File` containing an `IStorageFile`) so external apps receive the original file, not an app-specific object or path string.
- **Drag effect:** advertise `DragDropEffects.Copy` only.
- **Missing media:** keep the clip visible but skip drag when its project-resolved file is missing; recheck file existence immediately before starting the drag.
- **Gesture:** start only after the pointer travels 5 device-independent pixels from the row press; normal click continues to select the clip.
- **Resolve target:** manual validation target is DaVinci Resolve's Media Pool. Acceptance is determined by Resolve receiving the file there; arbitrary drop locations inside Resolve may reject it.

## Landmines

- `PROJECT_CONTEXT.md` bullet points contain `=======` lines that collide with the `apply_diff` separator. Rewrite it with `write_to_file` when editing (do NOT use `apply_diff`).
- `AvaloniaPropertyChangedEventArgs` on this Avalonia build has no `PropertyId` — refresh the maximize glyph unconditionally.
- `apply_diff` is unreliable — silently fails and can leave partial edits. Prefer `git checkout -- <file>` then `write_to_file` the whole file if a targeted diff fails.
- CSV `DropDownButton.Flyout` needs a `MenuFlyout`, not `ContextMenu` (AVLN3000).
- CSV header heuristic requires exactly 3 columns.
- Import `DropDownButton` is taller than the Add `Button` (Fluent `MinHeight=32`) — fixed with `MinHeight="0"` on `ImportButton`.
- Right-pane `TransferClipsPane` must declare `InverseBoolToVis` in its own `<UserControl.Resources>` so the empty-state `IsVisible` binding resolves.
- Core must not reference Desktop/Avalonia. `TransferPaneViewModel` and `TransferClipViewModel` stay UI-independent; use short-lived `ProductionContext` instances and log/clear on load errors.
- `TransferPaneViewModel.DbOptions` is mutable and re-pointed on project changes.
- `FileEntry.IsMissing(projectRoot)` and `PathResolver` resolve project relative hints with absolute path fallback. Transfer drag must use that resolved path and check availability at drag time.
- Avalonia 12 uses `DataTransfer`/`DataTransferItem`/`DataFormat`, not legacy drag examples based on `IDataObject` or `DataFormats`. `DoDragDropAsync` needs the original `PointerPressedEventArgs`.

## Resume Here

Implement the steps in `plans/transfer-page-drag-drop.md` in order. Start by adding resolved path/missing state to the transfer clip model and passing the active project root through all pane reloads. Then add the Desktop row gesture and native file drag payload. Finish with the listed tests, build, Explorer check, and DaVinci Resolve Media Pool check.

## Completed

- Page navigation (`plans/page-navigation.md`), Shot page editor (`plans/shot-page-editor.md`), CSV import (`plans/csv-import.md`), and Transfer page (`plans/transfer-page.md`) are implemented.
- Previous repository state before this follow-up reported a successful build and 163 passing tests. The drag and drop work described above is planned and not yet implemented or verified.

## Environment & Setup

- .NET 10, EF Core 9 (Sqlite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx` (solution is `.slnx`, not `.sln`). Test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
- SQLite CVE-2025-6965 patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` native-only swap (in csproj).
- Global tool needed for migrations: `dotnet-ef` (installed 10.0.13).
- DB lives at `%APPDATA%/Shotlink/shotlink.db`; created lazily via `MigrateAsync`.
