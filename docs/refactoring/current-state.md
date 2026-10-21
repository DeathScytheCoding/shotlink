# Shotlink — Current State (As-Is)

**Last updated:** 2026-10-20 (Stage 1 audit). All findings verified by reading the current source; no build/test/benchmark was executed during the audit. The prior-session baseline (per [PROJECT_CONTEXT.md](../../PROJECT_CONTEXT.md)): full solution builds clean, **62/62 tests pass**.

## Technology stack

| Area | Technology |
|---|---|
| Runtime | .NET 10 (`net10.0`, `net10.0-windows`) |
| ORM / storage | EF Core 9 + SQLite; DB at `%APPDATA%/Shotlink/shotlink.db` (Windows) |
| MVVM | CommunityToolkit.Mvvm 8.4.2 (source generators `[ObservableProperty]`, `[RelayCommand]`) |
| UI | Avalonia 12.1.3, Fluent theme, Inter font, compiled bindings enabled (`AvaloniaUseCompiledBindingsByDefault=true`) |
| Media metadata | External `ffprobe` subprocess (JSON output), resolved via `FFPROBE_PATH` env var then system `PATH`; 30s per-file timeout with kill-on-timeout |
| SQLite binary | `SQLitePCLRaw.lib.e_sqlite3 3.50.3` — patched for CVE-2025-6965 (native-only, EF managed core retained) |
| Tests | xUnit + NSubstitute; temp SQLite via `TestDatabase` with `Pooling=False` to avoid Windows file-lock issues |

## Solution layout

```
Shotlink.slnx
├── src/Shotlink.Core          — UI-independent application layer (no Avalonia reference)
│   ├── Database/              DatabaseService.cs
│   ├── DependencyInjection/   ServiceCollectionExtensions.cs  (AddShotlinkCore())
│   ├── Entities/              ProductionContext, FileEntry, Shot, ShotClip, ShotStatus, ShotStatusCalculator
│   ├── Logging/               FileLogger, FileLoggerProvider, LoggingBuilderExtensions
│   ├── Models/                Shot.cs, ShotList.cs            ← dead placeholder types (F-01)
│   ├── Services/              IFileScannerService, FileScannerService, IShotListService ← dead interface (F-01)
│   └── ViewModels/            BaseViewModel, FolderBrowserViewModel, MainWindowViewModel,
│                              ShotItemViewModel, ShotListViewModel, LinkedClip
├── src/Shotlink.Desktop       — Avalonia application (references Core only)
│   ├── App.axaml(.cs), Program.cs, app.manifest
│   ├── Helpers/               DisplayConverters.cs (Duration, Resolution, FileSize, InverseBoolean, StatusToBadgeBrush)
│   ├── MainWindow.axaml(.cs)  — layout + Desktop-only status auto-clear DispatcherTimer
│   └── Views/Dialogs/         AddShotDialog, EditShotDialog
└── tests/Shotlink.Tests       — xUnit suite (9 test classes) + Helpers (TestDatabase, FakeFfprobe, FfprobePath, TempFolder)
```

## Architecture principles (current)

1. **Layering:** `Shotlink.Core` is UI-independent; dependency flows only Desktop → Core. Core must not reference Avalonia.
2. **Composition root:** [App.OnFrameworkInitializationCompleted](../../src/Shotlink.Desktop/App.axaml.cs:32) builds DI (`AddLogging` with `AddDebug()` + `AddFileLogger`, then [`AddShotlinkCore`](../../src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs:19)) and initializes the database.
3. **Short-lived DbContext per operation:** ViewModels receive `DbContextOptions<ProductionContext>` (singleton, immutable config) and create a new context per operation:
   ```csharp
   await using var context = new ProductionContext(_dbOptions);
   ```
4. **FileEntry identity preservation:** stable Guid matched by normalized absolute path (`Path.GetFullPath`). Re-scans find the existing entry and update in place; paths locate/match records but are never identities. `SaveAsync` distinguishes existing (update) from new (add) entities to avoid EF Core tracking/concurrency problems.
5. **ShotStatus is always derived:** 3-value int-backed enum (`Missing=0`, `Incomplete=1`, `Complete=2`) computed by [ShotStatusCalculator.Calculate](../../src/Shotlink.Core/Entities/ShotStatusCalculator.cs:17) from clip count + nullable `MinimumClipsWanted`. Never assigned manually except during seeding. Recomputed and persisted on every state change (link/unlink/create/edit) plus load-time self-heal in `LoadShotsAsync`.
6. **Delete behavior:** Shot → ShotClip **Cascade**; FileEntry → ShotClip **Restrict** (deleting a file preserves its linked clips).
7. **Status funneling:** [BaseViewModel](../../src/Shotlink.Core/ViewModels/BaseViewModel.cs) exposes `StatusChanged` event + `RaiseStatus`; children raise status; [MainWindowViewModel](../../src/Shotlink.Core/ViewModels/MainWindowViewModel.cs) consolidates into one `StatusBarMessage`; a Desktop-only 1s `DispatcherTimer` auto-clears after 10s (kept in Core-out to preserve the boundary).
8. **Threading/resilience:** long-running filesystem/ffprobe work off the UI thread via `Task.Run`; per-file metadata failure returns null metadata and logs a warning without aborting the scan; logging must never throw (`FileLogger` is lock-gated and catches all exceptions); app-level last-resort handlers for `Dispatcher.UnhandledException`, `AppDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`.

## Entities & relationships (ProductionContext)

| Entity | Key | Notable properties / relationships |
|---|---|---|
| `FileEntry` | Guid `Id` | Normalized absolute `FilePath` (identity-matching key, no index), filesystem metadata + ffprobe-derived duration/dimensions/codec |
| `Shot` | Guid `Id` | Name, notes, `ShotStatus`, nullable `int? MinimumClipsWanted`; owns `ShotClip`s (Cascade delete) |
| `ShotClip` | composite (`ShotId`, `ClipId`) | `Order`, `Note`; links a Shot to a FileEntry; **Restrict** on the FileEntry side |

## Current scan execution path

```mermaid
flowchart TD
  A["FolderBrowserViewModel.ScanFolderAsync - Task.Run, no CancellationToken"] --> B["FileScannerService.ScanFolderAsync"]
  B --> C["EnumerateVideoFiles - recursive, skips reparse points, extensions .mp4 .mov .mxf .avi .mkv .webm .m4v"]
  B --> D{"For each file"}
  D --> E["FindExistingEntryAsync: new ProductionContext + query per file (F-02 N+1)"]
  D --> F["GetMediaMetadataAsync: ffprobe subprocess; FindFfprobe re-resolved per file (F-03); 30s timeout + kill"]
  E --> G["ProcessFileAsync - build FileEntry (new or existing)"]
  F --> G
  G --> H["SaveAsync: single SaveChanges at end, Add vs Update distinguished (re-checks existence in another context)"]
```

## Audit findings (Stage 1)

### Verified findings

#### F-01 — Dead placeholder code (Severity: Low; Maintainability)
**What the current impl does:** [Models/Shot.cs](../../src/Shotlink.Core/Models/Shot.cs) and [Models/ShotList.cs](../../src/Shotlink.Core/Models/ShotList.cs) are "future implementation" placeholder types; [Services/IShotListService.cs](../../src/Shotlink.Core/Services/IShotListService.cs) is an unimplemented interface (`LoadShotListAsync`, `SaveShotListAsync`). Additionally [ShotListViewModel.RefreshShotAsync](../../src/Shotlink.Core/ViewModels/ShotListViewModel.cs:334) is a dead public API that updates `ClipCount` but **not** `Status` — inconsistent with every other state-changing operation (which all recompute via the calculator).

**Problem:** Unreferenced types and an unreachable, inconsistent method invite confusion about the real data model.

**Evidence:** Full-repo regex search for `IShotListService|Models\.Shot\b|Models\.ShotList\b` matched only within those three files' own source; `RefreshShotAsync` is invoked only by its own test in [ShotListViewModelTests.cs](../../tests/Shotlink.Tests/ShotListViewModelTests.cs).

**Impact + severity:** Low. No runtime effect; maintenance burden and conceptual noise.

**Remedy (approved, D1=A):** Delete the three placeholder files, remove the now-empty `Models` folder, delete `RefreshShotAsync` and its test. Phase 1.

**Verified or hypothesis:** **Verified** (search-confirmed unreferenced; behavior confirmed by reading source).

#### F-02 — Scanner N+1 database access (Severity: Medium; Performance)
**What the current impl does:** For each file, [FindExistingEntryAsync](../../src/Shotlink.Core/Services/FileScannerService.cs:209) opens a short-lived `ProductionContext` and queries for an existing `FileEntry`; [SaveAsync](../../src/Shotlink.Core/Services/FileScannerService.cs:380) then re-checks existence in another context. There is **no index on `FileEntry.FilePath`**.

**Problem:** O(n) DB round-trips per scan; cost grows linearly with folder size and rescan frequency.

**Evidence:** Per-file context + query at [FileScannerService.cs:209](../../src/Shotlink.Core/Services/FileScannerService.cs:209); no `FilePath` index declared in [ProductionContext.OnModelCreating](../../src/Shotlink.Core/Entities/ProductionContext.cs:37).

**Impact + severity:** Medium. Confirmed pattern; real-world time impact at typical folder sizes unmeasured (H-01).

**Remedy (approved):** Batched scan — single context, prefetch `FileEntries.Where(FilePath IN paths)` into a dictionary before the per-file loop, classify new/updated in memory, one `SaveChanges`. Phase 3. No schema change needed (D3=A: skip index this cycle).

**Verified or hypothesis:** **Verified** pattern; **hypothesis** on real-world magnitude (H-01).

#### F-04 — Blocking database init at startup (Severity: Low; Correctability)
**What the current impl does:** [App.axaml.cs](../../src/Shotlink.Desktop/App.axaml.cs:32) calls `DatabaseService.InitializeAsync().GetAwaiter().GetResult()`, blocking the framework-init thread. [InitializeAsync](../../src/Shotlink.Core/Database/DatabaseService.cs:39) hardcodes the `%APPDATA%` path via [GetDatabasePath](../../src/Shotlink.Core/Database/DatabaseService.cs:17), so it cannot be tested against a temp DB (only `GetDatabasePath` is covered by [DatabaseServiceTests.cs](../../tests/Shotlink.Tests/DatabaseServiceTests.cs)).

**Problem:** Blocking startup work; `InitializeAsync` untestable in isolation.

**Impact + severity:** Low. Startup latency small today; blocks future testability.

**Remedy (approved):** Add an internal `InitializeAsync(DbContextOptions)` overload accepting options for testability; add a temp-DB test. Phase 2.

**Verified or hypothesis:** **Verified.**

#### F-05 — No scan cancellation / re-entry guard (Severity: Low–Medium; Correctness/UX)
**What the current impl does:** [FolderBrowserViewModel.ScanFolderAsync](../../src/Shotlink.Core/ViewModels/FolderBrowserViewModel.cs:75) runs the scanner via `Task.Run(_scanner.ScanFolderAsync(path))` with **no `CancellationToken` and no `IsScanning` guard**. The service accepts a token but the UI never threads one through.

**Problem:** Double-clicking scan can launch two concurrent scans; the shared `finally` that resets state (e.g., `CanScan=true`) fires while the first scan is still running → racy state reset, possible duplicate/interleaved results.

**Impact + severity:** Low–Medium. Confirmed absence of guard in source.

**Remedy (approved, D5=A):** Add re-entry guard (`IsScanning`) and plumb a `CancellationTokenSource` through the VM; add a Cancel button to the scan pane. Phase 4.

**Verified or hypothesis:** **Verified.**

#### F-06 — Stale FileEntry rows on file move/rename (Severity: Medium; Data-integrity gap)
**What the current impl does:** Identity is preserved only for the *same path*. If a user moves/renames a media file and rescans, the scanner sees an unknown path → creates a **new** `FileEntry` with a new Guid; the old row (and its `ShotClip` links) remain pointing at an invalid path.

**Problem:** Over time the DB accumulates orphaned rows and duplicate footage records; linked clips may reference a file no longer present at the stored path.

**Impact + severity:** Medium. Confirmed mechanism from reading the match-by-path logic in [FileScannerService.cs](../../src/Shotlink.Core/Services/FileScannerService.cs:209); real-world frequency depends on user habits (unmeasured).

**Remedy (approved, D6=A):** Out of scope this cycle; tracked as a future feature. Documented in the out-of-scope list and decision log.

**Verified or hypothesis:** **Verified** mechanism; **hypothesis** on impact.

#### F-07 — Duplicate dialog validation logic (Severity: Low; Maintainability)
**What the current impl does:** [AddShotDialog.OnCreateClicked](../../src/Shotlink.Desktop/Views/Dialogs/AddShotDialog.axaml.cs:25) and [EditShotDialog.OnSaveClicked](../../src/Shotlink.Desktop/Views/Dialogs/EditShotDialog.axaml.cs:32) each re-implement near-identical name/notes/minimum validation and DB-call plumbing.

**Problem:** Two copies to keep in sync; a bug fix must be applied twice.

**Impact + severity:** Low. No functional difference today.

**Remedy (approved):** Extract a shared base/validation helper for the two dialogs. Phase 5.

**Verified or hypothesis:** **Verified.**

#### F-08 — Logging hygiene (Severity: Low; Maintainability)
**What the current impl does:** [FileLoggerProvider](../../src/Shotlink.Core/Logging/FileLoggerProvider.cs) holds a redundant unbounded `_loggers` list; [FileLogger.Log](../../src/Shotlink.Core/Logging/FileLogger.cs) stamps entries with local-time `DateTime.Now` while app data is UTC.

**Problem:** Minor memory retention and timestamp inconsistency in logs.

**Impact + severity:** Low. No functional impact.

**Remedy (approved):** Drop the redundant list; use a consistent timestamp (UTC). Phase 2.

**Verified or hypothesis:** **Verified.**

### Performance analysis — confirmed vs likely vs speculative

No benchmarks were executed during the audit. "Confirmed" refers to the code pattern, not measured timing. Baselines and success criteria are defined per item so they can be established before/after the relevant phase.

| Class | Finding | Status / evidence | Proposed baseline & success criteria |
|---|---|---|---|
| **Confirmed problem** | F-02 N+1 per-file DB lookup + no `FilePath` index | Confirmed by source; round-trips scale O(n) with file count | Baseline: measure wall-clock scan time on fixed 500 / 1,000 / 5,000-file temp folders before and after Phase 3 (temp folder via [TempFolder.cs](../../tests/Shotlink.Tests/Helpers/TempFolder.cs), fake ffprobe via [FakeFfprobe.cs](../../tests/Shotlink.Tests/Helpers/FakeFfprobe.cs)). Success: ≥2× reduction in DB round-trip count (verify via EF Core logging / SQL trace); total scan time improves proportionally for large folders. |
| **Confirmed problem** | F-03 ffprobe path re-resolved per file ([FindFfprobe](../../src/Shotlink.Core/Services/FileScannerService.cs:356)) | Confirmed pattern; `File.Exists` over PATH dirs per file — small but real | Micro-benchmark: scan time with vs. without the per-file re-resolution (isolated, fake ffprobe). Success: negligible difference after resolving once per scan (expected sub-millisecond savings); removed for cleanliness regardless of measured delta. |
| **Likely bottleneck** | F-02 impact at real library sizes; sequential ffprobe wall-clock cost | Confirmed pattern, unmeasured magnitude (H-01) | Same benchmark suite as F-02 row; also record per-file ffprobe duration distribution to see whether ffprobe dominates wall-clock. Success: a 5k-folder scan completes in user-perceived time on target hardware after Phase 3. |
| **Speculative opportunity** | H-02 bounded-parallel ffprobe (2–4 workers) for large-folder UX | Hypothesis; needs benchmark + CPU-usage preference | Benchmark sequential vs. bounded-parallel on the same fixed folder set; record peak CPU and wall-clock. Success: meaningful wall-clock reduction **without** unacceptable CPU spike or ffprobe output corruption. **Not adopted this cycle (D4=A — sequential retained).** If revisited later, must clear this bar. |
| **Speculative opportunity** | H-03 a `FilePath` index matters for your library size | Hypothesis; depends on actual media-library scale | Measure F-02 baseline on your real (or representative) folder. Success: only add the index if it measurably reduces rescan time at typical folder sizes. **Not adopted this cycle (D3=A — skip index).** If revisited, requires a schema-change decision (see D3 in [decisions.md](./decisions.md)). |

### Unverified hypotheses
- **H-01:** Actual scan-time impact of F-02 at *your* typical folder sizes — not measured.
- **H-02:** Bounded-parallel ffprobe meaningfully improves UX on large folders — needs benchmark + a CPU-usage preference (deferred per D4=A).
- **H-03:** Whether your media library is large enough that a `FilePath` index matters (deferred per D3=A).
