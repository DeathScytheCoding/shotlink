# Shotlink — Implementation Plan (Phased)

**Status:** Finalized (Stage 2). **No implementation has begun.** Each phase is gated on the previous one passing its validation criteria. Phases are ordered from lowest risk to highest, with no schema changes anywhere in this cycle (per D3=A).

## How to run each phase's validation

```bash
# From repo root (e:/Software Projects/shotlink)
dotnet build Shotlink.slnx                                  # 0 errors / 0 new warnings
dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj      # all tests pass
```

Before Phase 3, establish the F-02/F-03 performance baselines (see [current-state.md](./current-state.md) → Performance analysis) using fixed temp folders (500 / 1,000 / 5,000 video files with fake ffprobe metadata).

## Phase 1 — Remove dead code + tighten boundaries
**Scope:** F-01 (D1=A, D2=B). Low risk; no schema changes. No build-order impact beyond deletion.

| # | Task | Files touched | Done |
|---|------|---------------|------|
| 1.1 | Delete placeholder `Models/Shot.cs` and `Models/ShotList.cs`; remove the now-empty `Models` folder | [src/Shotlink.Core/Models/](../../src/Shotlink.Core/Models/) | ☐ |
| 1.2 | Delete unimplemented interface `Services/IShotListService.cs` | [src/Shotlink.Core/Services/IShotListService.cs](../../src/Shotlink.Core/Services/IShotListService.cs) | ☐ |
| 1.3 | Remove `RefreshShotAsync` from `ShotListViewModel` (updates `ClipCount` but not `Status` — inconsistent with all other ops) | [src/Shotlink.Core/ViewModels/ShotListViewModel.cs](../../src/Shotlink.Core/ViewModels/ShotListViewModel.cs:334) | ☐ |
| 1.4 | Remove the test(s) for `RefreshShotAsync` (currently only its own test invokes it) | [tests/Shotlink.Tests/ShotListViewModelTests.cs](../../tests/Shotlink.Tests/ShotListViewModelTests.cs) | ☐ |

**Validation:** clean build; all tests pass; no new warnings. Re-run the full-repo search for `Models\.Shot\b|IShotListService` → zero matches outside this doc's references.

## Phase 2 — DB & logging hardening (behavior-neutral)
**Scope:** F-04, F-08. No schema changes; no index (D3=A). Existing databases remain fully compatible.

| # | Task | Files touched | Done |
|---|------|---------------|------|
| 2.1 | Add internal `InitializeAsync(DbContextOptions<ProductionContext>)` overload to `DatabaseService`; keep the public static entry point's current behavior (blocking call in App left as-is — out-of-scope follow-up) | [src/Shotlink.Core/Database/DatabaseService.cs](../../src/Shotlink.Core/Database/DatabaseService.cs:39) | ☐ |
| 2.2 | Add temp-DB test for the real init path (EnsureCreated + default "Default Project" seed), using `TestDatabase` (Pooling=False) | [tests/Shotlink.Tests/DatabaseServiceTests.cs](../../tests/Shotlink.Tests/DatabaseServiceTests.cs) | ☐ |
| 2.3 | Drop redundant unbounded `_loggers` list in `FileLoggerProvider` | [src/Shotlink.Core/Logging/FileLoggerProvider.cs](../../src/Shotlink.Core/Logging/FileLoggerProvider.cs:10) | ☐ |
| 2.4 | Align log entry timestamps to UTC (consistent with app data); document the convention in a code comment | [src/Shotlink.Core/Logging/FileLogger.cs](../../src/Shotlink.Core/Logging/FileLogger.cs:48) | ☐ |

**Validation:** clean build; all tests pass incl. new init test; existing-app behavior unchanged (same DB path, same seed).

## Phase 3 — Scanner performance: eliminate N+1
**Scope:** F-02, F-03. The largest functional change in this plan; must not alter FileEntry identity semantics or the per-file-failure resilience contract.

| # | Task | Files touched | Done |
|---|------|---------------|------|
| 3.1 | Restructure `ScanFolderAsync`: enumerate files → open a **single** `ProductionContext` → prefetch `FileEntries.Where(FilePath IN paths)` into `Dictionary<string, FileEntry>` (key = normalized absolute path) before the per-file loop | [src/Shotlink.Core/Services/FileScannerService.cs](../../src/Shotlink.Core/Services/FileScannerService.cs:64) | ☐ |
| 3.2 | Remove/repurpose `FindExistingEntryAsync` (per-file context + query) so no per-file DB access remains | [FileScannerService.cs:209](../../src/Shotlink.Core/Services/FileScannerService.cs:209) | ☐ |
| 3.3 | Replace `SaveAsync`'s existence re-check with in-memory classification (prefetched dict already distinguishes new vs existing); retain single `SaveChanges` at end, Add vs Update distinguished | [FileScannerService.cs:380](../../src/Shotlink.Core/Services/FileScannerService.cs:380) | ☐ |
| 3.4 | Hoist `FindFfprobe()` to once-per-scan; pass the resolved path into per-file metadata retrieval | [FileScannerService.cs:356](../../src/Shotlink.Core/Services/FileScannerService.cs:356) | ☐ |
| 3.5 | Update/extend scanner tests: same observable behavior (new entries added, existing updated in place with Guid preserved, per-file ffprobe failure → null metadata + no abort), now against the batched flow; add a test asserting exactly one `SaveChanges` per scan via context change tracking / intercepting context | [tests/Shotlink.Tests/FileScannerServiceTests.cs](../../tests/Shotlink.Tests/FileScannerServiceTests.cs) | ☐ |

**Validation:** clean build; all tests pass. Performance: on the fixed 500/1k/5k temp-folder sets, EF round-trip count for FileEntry existence checks drops from O(n) to ~1 (prefetch) — ≥2× reduction target per [current-state.md](./current-state.md); total scan wall-clock improves proportionally for large folders. ffprobe resolved once per scan.

## Phase 4 — Concurrency / correction hardening + UX gaps
**Scope:** F-05 (D5=A). Re-entry + cancellation; no schema changes.

| # | Task | Files touched | Done |
|---|------|---------------|------|
| 4.1 | Add `IsScanning` re-entry guard to `ScanFolderAsync`; a second invocation cancels/reuses the current token instead of launching a concurrent scan; reset state in `finally` only when no scan is running | [src/Shotlink.Core/ViewModels/FolderBrowserViewModel.cs](../../src/Shotlink.Core/ViewModels/FolderBrowserViewModel.cs:75) | ☐ |
| 4.2 | Plumb a `CancellationTokenSource` through the VM into `FileScannerService.ScanFolderAsync` (service already accepts a token); honor it in enumeration and between per-file steps | [FileScannerService.cs](../../src/Shotlink.Core/Services/FileScannerService.cs:64), FolderBrowserViewModel.cs | ☐ |
| 4.3 | Add **Cancel button** to the file list pane; wire to `MainWindowViewModel`/`FolderBrowserViewModel` cancellation; raise a "Scan cancelled" status message on cancel | [src/Shotlink.Desktop/MainWindow.axaml](../../src/Shotlink.Desktop/MainWindow.axaml), [MainWindow.axaml.cs](../../src/Shotlink.Desktop/MainWindow.axaml.cs) | ☐ |
| 4.4 | Add analogous re-entry guard to `LoadShotsAsync` (prevent concurrent loads with racy state reset) | ShotListViewModel / the VM that owns load | ☐ |
| 4.5 | Update tests: double-invocation of scan command launches exactly one scan; cancellation aborts cleanly and sets a status message; load re-entry guard holds | [tests/Shotlink.Tests/FolderBrowserViewModelTests.cs](../../tests/Shotlink.Tests/FolderBrowserViewModelTests.cs) | ☐ |

**Validation:** clean build; all tests pass. Manual: double-clicking scan launches exactly one scan; Cancel mid-scan aborts cleanly with a status message and no orphaned state reset.

## Phase 5 — Maintainability cleanup
**Scope:** F-07, D7=A (root artifact removal).

| # | Task | Files touched | Done |
|---|------|---------------|------|
| 5.1 | Extract shared base/validation helper for AddShotDialog + EditShotDialog: one place for name/notes/minimum validation and DB-call plumbing; both dialogs delegate to it | [AddShotDialog.axaml.cs](../../src/Shotlink.Desktop/Views/Dialogs/AddShotDialog.axaml.cs:25), [EditShotDialog.axaml.cs](../../src/Shotlink.Desktop/Views/Dialogs/EditShotDialog.axaml.cs:32) | ☐ |
| 5.2 | Remove throwaway root artifacts: `build_final.txt`, `build_output.txt`, `final_build.txt`, `test_output.txt`, and the `tmp_*.txt` files (verify none are referenced by build config or docs before deletion) | repo root | ☐ |

**Validation:** clean build; all tests pass; both dialogs behave identically to pre-change for valid/invalid input.

## Progress table (D8=B — progress lives inside this file, not a separate `progress.md`)

| Phase | Name | Status | Notes |
|-------|------|--------|-------|
| 1 | Remove dead code + tighten boundaries | ⬜ Not started | Gates everything else; lowest risk |
| 2 | DB & logging hardening | ⬜ Not started | Behavior-neutral; no schema change (D3=A) |
| 3 | Scanner performance (eliminate N+1) | ⬜ Not started | Requires F-02/F-03 baselines established first |
| 4 | Concurrency / correction hardening + UX gaps | ⬜ Not started | Cancel button (D5=A); re-entry guards on scan + load |
| 5 | Maintainability cleanup | ⬜ Not started | Shared dialog validation; root artifact removal (D7=A) |

**Out of scope this cycle (do not start without a new decision):** `FilePath` index / EF migrations pipeline (D3=A), FFprobe parallelism (D4=A — deferred follow-up, must clear H-02 benchmark bar), file move/rename handling + orphan cleanup UI (D6=A), converting the blocking startup DB init to non-blocking awaited init, file-based shot lists + EDL export (D2=B).
