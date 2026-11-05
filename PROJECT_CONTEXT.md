> Last updated: 2026-11-05
> Session: Added the Transfer page media-bin export feature (Shotlink JSON bin manifest + folder-tree export)
> Branch: `feature/transfer-page` (working from `e:/Software Projects/shotlink`)

## What's In Progress

Planning implementation of native file drag and drop from each attached clip in the Transfer page's right pane. The actionable implementation plan is `plans/transfer-page-drag-drop.md`.

## Current State

- Transfer page UI and clip list are implemented per `plans/transfer-page.md`.
- Transfer page now has an **Export** dropdown button (right-pane toolbar) with a `MenuFlyout`:
  **Shotlink Bin Manifest (.json)** and **Folder Tree** are implemented; **XML**, **AAF**, and **EDL**
  are disabled placeholders. See `plans/transfer-page.md` §5 and `plans/export-validation.md`.
- Transfer list currently exposes clip names and metadata, but not a project-resolved file path or missing-file state for dragging.
- Drag and drop is not implemented yet.
- Implementation target: drag a present clip as its original Windows file to Explorer, DaVinci Resolve's Media Pool, or another file-accepting app. Allow Copy only. Skip missing files, including files removed after the list loaded.
- Plan: `plans/transfer-page-drag-drop.md` (implementation steps, files, API guidance, tests, and manual acceptance checks).

## Recent Decisions

- **Export formats:** the Transfer page exports shots (as bins) + linked media clips, **no timeline/sequence**. The recommended primary format is a custom, fully Shotlink-owned **JSON bin manifest** (`ShotlinkBinManifestExporter`); **folder-tree export** (`FolderTreeExporter`) is the zero-risk, Resolve-compatible fallback. These are the implemented formats.
- **AAF bin-only is NOT feasible in Resolve:** AAF import is timeline-centric and collapses to a single Media Pool bin, so it cannot produce multiple named shot bins without creating a timeline. AAF export stays a disabled placeholder (see `plans/transfer-aaf-export.md`).
- **Native Resolve `.drb` is NOT authorable:** the `.drb` internal schema is undocumented with no verified public reverse engineering, so a byte-compatible writer cannot be responsibly produced. Native `.drb` is a **gated stub** (`ResolveBinExporter` fails fast with `NotSupportedException`), not a shipped format. It becomes real only when a verified `.drb` schema or a Resolve-side JSON importer exists (see `plans/resolve-drb-export.md`).
- **Drag payload:** use Avalonia 12 native file transfer (`DataFormat.File` containing an `IStorageFile`) so external apps receive the original file, not an app-specific object or path string.
- **Drag effect:** advertise `DragDropEffects.Copy` only.
- **Missing media:** keep the clip visible but skip drag when its project-resolved file is missing; recheck file existence immediately before starting the drag.
- **Gesture:** start only after the pointer travels 5 device-independent pixels from the row press; normal click continues to select the clip.
- **Resolve target:** manual validation target is DaVinci Resolve's Media Pool. Acceptance is determined by Resolve receiving the file there; arbitrary drop locations inside Resolve may reject it.

## Landmines

- `PROJECT_CONTEXT.md` bullet points contain `=======` lines that collide with the `apply_diff` separator. Rewrite it with `write_to_file` when editing (do NOT use `apply_diff`).
- **Export has NO timeline concepts in the Core model.** `ExportableShot`/`ExportableClip` describe only named bins and external media references. No timeline/sequence type exists anywhere in `Shotlink.Core`, so a format exporter cannot accidentally introduce one — the "no timeline" requirement is enforced structurally.
- **Export dropdown enabled only when a project is open:** `ExportBtn.IsEnabled="{Binding ProjectBar.IsProjectOpen}"`. The `TransferPaneViewModel` reads DB options from its injected `DbContextOptions<ProductionContext>` (re-pointed by `MainWindowViewModel.OnProjectChanged`), and the project root from its mutable `ProjectRoot` property — mirror the `DbOptions` mutable landmine.
- **Export exporters are DI singletons resolved by type** from `IEnumerable<IProjectFormatExporter>` (see `ServiceCollectionExtensions`); the code-behind picks one by CLR type (`ShotlinkBinManifestExporter` / `FolderTreeExporter`). `TransferPaneViewModel.AvailableFormats` is the resolved list the UI enumerates.
- **`.drb` is a gated stub, not working:** `ResolveBinExporter.ExportAsync` always throws `NotSupportedException`. Do not advertise native `.drb` as functional.
- **Import appends "import"** to an imported bin's name in Resolve (avoid clashes) — documented so users aren't surprised ("Shot 01" → "Shot 01 import").
- **External-media relink reliability is MEDIUM:** Resolve resolves stored paths on import but may prompt a manual relink when paths differ; offline/missing media is a real possibility. Surface it clearly.
- **The Shotlink JSON bin manifest is a Shotlink-owned format.** No Resolve importer exists yet; importing in Resolve today means manual inspection (see `plans/export-validation.md`). A Resolve importer is a future step.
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

- Page navigation (`plans/page-navigation.md`), Shot page editor (`plans/shot-page-editor.md`), CSV import (`plans/csv-import.md`), Transfer page (`plans/transfer-page.md`), and the Transfer page **media-bin export** (`Shotlink JSON bin manifest` + `Folder Tree` export) are implemented.
- Previous repository state before this follow-up reported a successful build and 163 passing tests. The drag and drop work described above is planned and not yet implemented or verified.

## Environment & Setup

- .NET 10, EF Core 9 (Sqlite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx` (solution is `.slnx`, not `.sln`). Test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
- SQLite CVE-2025-6965 patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` native-only swap (in csproj).
- Global tool needed for migrations: `dotnet-ef` (installed 10.0.13).
- DB lives at `%APPDATA%/Shotlink/shotlink.db`; created lazily via `MigrateAsync`.
