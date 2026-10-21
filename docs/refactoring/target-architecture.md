# Shotlink — Target Architecture

**Status:** Finalized (Stage 2, per user decisions D1–D8). **No implementation has begun.**

## Guiding principles

The current architecture is sound. The target architecture **preserves** these principles and changes only the items listed in each section:

1. **Layering unchanged:** `Shotlink.Core` remains UI-independent (no Avalonia reference); dependency flows only Desktop → Core. No new frameworks, packages, or abstractions are introduced.
2. **Composition root unchanged:** [App.OnFrameworkInitializationCompleted](../../src/Shotlink.Desktop/App.axaml.cs:32) builds DI via [`AddShotlinkCore`](../../src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs:19) (registers `DbContextOptions<ProductionContext>` singleton + `IFileScannerService` singleton).
3. **Short-lived DbContext per operation unchanged:** ViewModels receive context options and create a new `ProductionContext` per operation (`await using var context = new ProductionContext(_dbOptions);`). No shared/context-reused contexts across unrelated operations or concurrent tasks.
4. **FileEntry identity preservation unchanged:** stable Guid matched by normalized absolute path (`Path.GetFullPath`); re-scans find the existing entry and update in place; `SaveAsync` distinguishes existing (update) from new (add).
5. **ShotStatus always derived:** [ShotStatusCalculator.Calculate](../../src/Shotlink.Core/Entities/ShotStatusCalculator.cs:17) remains the single source of truth for the 3-value enum (`Missing=0`, `Incomplete=1`, `Complete=2`); status is never set manually except during seeding and is recomputed/persisted on every state change plus load-time self-heal.
6. **Delete behavior unchanged:** Shot → ShotClip **Cascade**; FileEntry → ShotClip **Restrict**.
7. **Status funneling unchanged:** `BaseViewModel.StatusChanged` + `RaiseStatus`; `MainWindowViewModel` consolidates into one status; Desktop-only 1s `DispatcherTimer` auto-clears after 10s (stays out of Core).
8. **Threading/resilience unchanged:** long-running filesystem/ffprobe work off the UI thread; per-file metadata failure returns null metadata and logs a warning without aborting the scan; logging never throws; app-level last-resort exception handlers retained.

## What changes

### 1. Remove dead code (D1=A, D2=B)
- Delete [Models/Shot.cs](../../src/Shotlink.Core/Models/Shot.cs), [Models/ShotList.cs](../../src/Shotlink.Core/Models/ShotList.cs), and the now-empty `Models` folder.
- Delete [Services/IShotListService.cs](../../src/Shotlink.Core/Services/IShotListService.cs). (Per D2=B, file-based shot lists + EDL export are **not** near-term roadmap — the interface is not kept as a placeholder.)
- Remove [ShotListViewModel.RefreshShotAsync](../../src/Shotlink.Core/ViewModels/ShotListViewModel.cs:334) and its test in [ShotListViewModelTests.cs](../../tests/Shotlink.Tests/ShotListViewModelTests.cs).

### 2. Scanner performance — batched single-context flow (F-02, F-03)
The per-file DB access is eliminated. Target scan flow:

```mermaid
flowchart TD
  A["ScanFolderAsync"] --> B["EnumerateVideoFiles once - recursive, skip reparse points"]
  B --> C["Resolve ffprobe path ONCE per scan (FindFfprobe hoisted)"]
  B --> D["Open a single ProductionContext for the whole scan"]
  D --> E["Prefetch FileEntries.Where(FilePath IN paths) into a Dictionary<string, FileEntry>"]
  E --> F{"For each file"}
  F --> G["Match entry from dict - no per-file DB call"]
  F --> H["GetFileMetadata via ffprobe subprocess (single resolved path; 30s timeout + kill)"]
  G --> I["Classify new vs existing in memory"]
  H --> I
  I --> J["Single SaveChanges at end - Add vs Update distinguished in memory"]
```

- `FindExistingEntryAsync` is removed or repurposed into the prefetch step.
- `SaveAsync`'s existence re-check is replaced by the in-memory classification (the prefetched dict already tells us which entries are new).
- ffprobe path is resolved once per scan, not per file.
- Per-file failure still returns null metadata and logs a warning; it does not abort the scan (unchanged).

### 3. Re-entry + cancellation guards (F-05, D5=A)
- [FolderBrowserViewModel.ScanFolderAsync](../../src/Shotlink.Core/ViewModels/FolderBrowserViewModel.cs:75): add an `IsScanning` re-entry guard and a `CancellationTokenSource`; the command cancels/reuses the current token rather than launching a second scan.
- Plumb the token through to [FileScannerService.ScanFolderAsync](../../src/Shotlink.Core/Services/FileScannerService.cs:64) (the service already accepts one).
- Add a **Cancel button** in the file list pane (Desktop XAML + `MainWindow.axaml`/`MainWindow.axaml.cs`) that cancels the current scan and raises a status message.
- Apply an analogous re-entry guard to `LoadShotsAsync` to prevent concurrent loads.

### 4. DB & logging hardening (F-04, F-08)
- Add an internal `InitializeAsync(DbContextOptions)` overload to [DatabaseService](../../src/Shotlink.Core/Database/DatabaseService.cs) so the real init path is testable against a temp DB; add a temp-DB test. The public static entry point keeps its current behavior (blocking startup call in App remains acceptable for now — see out-of-scope).
- Drop the redundant unbounded `_loggers` list in [FileLoggerProvider](../../src/Shotlink.Core/Logging/FileLoggerProvider.cs).
- Align log timestamps to UTC (consistent with app data) or document the chosen convention.

### 5. Dialog maintainability (F-07)
- Extract a shared base/validation helper for [AddShotDialog](../../src/Shotlink.Desktop/Views/Dialogs/AddShotDialog.axaml.cs:25) and [EditShotDialog](../../src/Shotlink.Desktop/Views/Dialogs/EditShotDialog.axaml.cs:32): one place for name/notes/minimum validation and the DB-call plumbing.

## What does NOT change (explicit out-of-scope list)

Derived from user decisions D1–D8:

- **`FilePath` index / schema changes (D3=A):** No index is added this cycle; no EF migrations pipeline is introduced. `EnsureCreatedAsync()` continues to be the initialization strategy. Any future schema change requires a new decision (see [decisions.md](./decisions.md), D3 follow-on).
- **FFprobe parallelism (D4=A):** Sequential ffprobe is retained as the default. Bounded-parallel (2–4 workers) is a deferred follow-up that must clear the H-02 benchmark bar before adoption.
- **File move/rename handling (D6=A):** Out of scope this cycle; tracked as a future feature (see F-06 in [current-state.md](./current-state.md)). No orphan-file cleanup UI.
- **Blocking startup DB init:** The `GetAwaiter().GetResult()` blocking call is left as-is for now (only made testable via the options overload). Converting to an awaited, non-blocking init is a separate follow-up decision if desired.
- **File-based shot lists + EDL export (D2=B):** Not near-term roadmap; no stub implementation phase added. The dead placeholder types are deleted rather than kept for future use.
- **Root leftover artifacts (D7=A):** `build_final.txt`, `build_output.txt`, `final_build.txt`, `test_output.txt`, and `tmp_*.txt` are removed (if throwaway).

## Dependency rules (enforced, unchanged)

| Rule | Enforcement |
|---|---|
| Core must not reference Avalonia | No `Avalonia.*` references in `Shotlink.Core`; UI timers/controls live in Desktop only. |
| Desktop → Core only | Desktop references Core; no reverse or cross-dependencies. |
| Short-lived DbContext per operation | Each VM operation creates its own `ProductionContext`; none shared across operations/tasks. |
| FileEntry identity = normalized absolute path | Matching uses `Path.GetFullPath`; paths never replace Guid IDs. |
| ShotStatus always derived | Only `ShotStatusCalculator` sets status (plus seeding); no manual assignment. |

## Success criteria (end-state)

- Clean build (`dotnet build Shotlink.slnx`) with 0 errors / 0 new warnings; all existing tests pass.
- Scanner: single-context batched flow verified by EF round-trip count (≥2× reduction vs. baseline on fixed folder sets); ffprobe resolved once per scan.
- Re-entry/cancellation: double-clicking scan launches exactly one scan; Cancel aborts cleanly with a status message.
- `InitializeAsync(DbContextOptions)` testable and covered by a temp-DB test.
- Add/Edit dialogs share validation logic in one place.
- No schema changes; existing databases remain compatible (no migration introduced).
