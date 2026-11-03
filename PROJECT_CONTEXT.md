> Last updated: 2026-11-03 (12:20 UTC)
> Session: Transfer page implementation completed — build 0/0, 163 tests passing
> Branch: `feature/transfer-page` (working from `e:/Software Projects/shotlink`)

## What's In Progress

Nothing outstanding. The Transfer page is implemented, built, and tested.

## Current State

- Transfer page — fully implemented per `plans/transfer-page.md`, build 0/0, 163 tests passing.

## Recent Decisions

- **Transfer page data approach:** dedicated `TransferPaneViewModel` (Core) that queries `ShotClips`→`FileEntry` ordered by `Order`, rather than binding to the shared `ShotListViewModel`'s already-loaded `LinkedClips`. Rationale: richer per-clip fields (duration, resolution, codec, file size) that `LinkedClip` (only `ClipId` + `FileName`) does not expose.
- **Transfer page layout:** reuse the existing shared `ShotListPane` on the left (identical to the Shot page); new `TransferClipsPane` user control on the right. No new code-behind handlers — buttons stay disabled placeholders.
- **Width normalization dropped entirely** — user decision to not pursue matching Shot page editor width to Link page Media Files pane.

## Landmines

- **`PROJECT_CONTEXT.md` bullet points contain `=======` lines that collide with the `apply_diff` separator. Rewrite it with `write_to_file` when editing (do NOT use `apply_diff`).**
- **`AvaloniaPropertyChangedEventArgs`** on this Avalonia build has no `PropertyId` — refresh the maximize glyph unconditionally.
- **`apply_diff` is unreliable** — silently fails and can leave partial edits. Prefer `git checkout -- <file>` then `write_to_file` when a target file has been touched.
- **CSV `DropDownButton.Flyout` needs a `MenuFlyout`, not `ContextMenu`** (AVLN3000).
- **CSV header heuristic requires exactly 3 columns.**
- **Import `DropDownButton` is taller than the Add `Button`** (Fluent `MinHeight=32`) — fixed with `MinHeight="0"` on `ImportButton`.
- **Right-pane `TransferClipsPane` must declare `InverseBoolToVis` in its own `<UserControl.Resources>`** (mirrors `ShotListPane`) so the empty-state `IsVisible` binding resolves.
- **Core must not reference Desktop** — `TransferPaneViewModel`/`TransferClipViewModel` pre-format strings in the ctor (no `DisplayConverters`); keep the short-lived `DbContext` pattern; no-throw on DB errors (log + clear), matching `ShotListViewModel`.
- **`TransferPaneViewModel` uses a mutable `_dbOptions` field** (mirrors `ShotListViewModel`, not readonly) so `DbOptions` can be re-pointed on project change.
- **`TransferClipViewModel.FormatFileSize` mirrors `FileSizeToTextConverter`** — array `{ "B", "KB", "MB", "GB", "TB" }`, `"0.##"` format, 1024 thresholds. Do NOT use an interleaved `"KBMBGBTB"` string (produces wrong labels).
- **`DurationToTextConverter` uses `@"mm\:ss"`** — sub-hour durations render as `"00:59"` (zero-padded hour), not `"0:59"`.

## Resume Here

The Transfer page is complete. No resume steps needed unless a follow-up task arises.

## Completed

- **Page navigation** (per `plans/page-navigation.md`), **Shot page editor** (per `plans/shot-page-editor.md`), **CSV import** (per `plans/csv-import.md`) — all implemented and verified.
- **Transfer page** (per `plans/transfer-page.md`) — implemented, built 0/0, 163 tests passing.

## Environment & Setup

- .NET 10, EF Core 9 (Sqlite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx` (solution is `.slnx`, not `.sln`). Test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (163 tests, all passing).
- SQLite CVE-2025-6965 patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` native-only swap (in csproj).
- Global tool needed for migrations: `dotnet-ef` (installed 10.0.13).
- DB lives at `%APPDATA%/Shotlink/shotlink.db`; created lazily via `MigrateAsync`.
