# Running Context — Project-Based Persistence, File Management, and Menu Bar

> This file is the live working note for the planning phase. It indexes findings, decisions, and open questions. The authoritative, structured plans live in sibling files (`current-state.md`, `persistence.md`, `project-model.md`, `menu-bar.md`, `implementation.md`, `decisions.md`). Update this index as those files are created.

**Phase:** Planning only. No application code, config, DB, or tests are modified.

---

## 1. Verified Repository Facts (as of 2026-10-22)

### Solution & projects
- `Shotlink.slnx` is the solution file (no `.sln` at root — `.slnx` is the new .NET 10 solution format).
- `src/Shotlink.Core` — UI-independent layer (`net10.0`): Entities, Services, ViewModels, Database, Logging, DI. (No `Models/` folder — placeholder types were removed in a prior session.)
- `src/Shotlink.Desktop` — Avalonia app (`net10.0-windows`, `WinExe`).
- `tests/Shotlink.Tests` — xUnit + NSubstitute.

### NuGet / tech stack
- .NET 10 (`net10.0` / `net10.0-windows`).
- EF Core 9 (`Microsoft.EntityFrameworkCore 9.0.0`, `Sqlite 9.0.0`).
- `CommunityToolkit.Mvvm 8.4.2`, `Microsoft.Extensions.* 9.0.0`.
- Avalonia 12.1.3, Fluent theme, Inter font, compiled bindings on.
- SQLite CVE-2025-6965 patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` native-only swap.

### Database & persistence
- `DatabaseService` (`src/Shotlink.Core/Database/DatabaseService.cs`):
  - `GetDatabasePath()` → `%APPDATA%/Shotlink/shotlink.db` (`Environment.SpecialFolder.ApplicationData`).
  - `CreateDbContextOptions()` → `UseSqlite($"Data Source={dbPath}")` (no pooling option → default pooling).
  - `InitializeAsync()` → `context.Database.EnsureCreatedAsync()` + seed a single "Default Project" Shot if none exist (idempotent).
- `ServiceCollectionExtensions.AddShotlinkCore()`:
  - Registers `DbContextOptions<ProductionContext>` as **singleton** (immutable config).
  - Registers `IFileScannerService` as **singleton**.
- ViewModel pattern: each VM holds the singleton `DbContextOptions<ProductionContext>` and creates a fresh `ProductionContext` per op via `await using var context = new ProductionContext(_dbOptions);`.

### Entities (`src/Shotlink.Core/Entities/`)
- `Shot` (Guid Id, Name, Notes, ShotStatus Status, int? MinimumClipsWanted, DateTime CreatedAt, ICollection<ShotClip> Clips).
- `FileEntry` (Guid Id, FileName, FilePath, Duration, Width, Height, Codec, FileSize, LastModifiedUtc, Clips).
- `ShotClip` composite key (ShotId, ClipId), Order, Note. FK Shot→ShotClip Cascade; FileEntry→ShotClip Restrict.
- `ShotStatus` enum: Missing=0, Incomplete=1, Complete=2. `ShotStatusCalculator.Calculate(clipCount, minClips)` is the single source of truth.

### ViewModels (`src/Shotlink.Core/ViewModels/`)
- `BaseViewModel : ObservableObject` — `StatusChanged` event, `RaiseStatus`.
- `MainWindowViewModel` composes `ShotListViewModel` + `FolderBrowserViewModel`. Properties: Title="ShotLink", StatusBarMessage, CanLinkClip, CanEditShot. Has `InitializeAsync()` → calls `ShotList.LoadShotsAsync()`. Commands: LinkClipAsync.
- `ShotListViewModel` — owns all DB access for shots. `LoadShotsAsync` (re-entry guard via `_loadGeneration`), `LinkClipToShotAsync`, `UnlinkClipFromShotAsync`, `CreateShotAsync`, `UpdateShotAsync`.
- `ShotItemViewModel` — wraps a Shot; ShotId, Name, Status, MinimumClipsWanted, ClipCount, LinkedClips, UnlinkClipAsync.
- `FolderBrowserViewModel` — `ScanFolderAsync`, `CancelScanAsync`, `ToggleScan` (synchronous). Uses `_scanCts` with Interlocked ownership; runs scanner on `Task.Run`.
- DI: `App.axaml.cs` constructs `MainWindowViewModel` with injected `DbContextOptions`, `IFileScannerService`, and loggers.

### Desktop / UI
- `App.axaml.cs` `OnFrameworkInitializationCompleted()`: builds DI, registers logging (Debug + FileLogger), `AddShotlinkCore()`, inits DB via `DatabaseService.InitializeAsync().GetAwaiter().GetResult()`, then creates MainWindow. Error window on DB init failure. Last-resort handlers for dispatcher/domain/task exceptions.
- **KEY OBSERVATION:** `MainWindowViewModel.InitializeAsync()` is only called by tests, **not by App.axaml.cs**. So the main window never explicitly loads shots at startup — but the shot list is empty until something triggers a load. (Need to verify whether ShotListViewModel loads on its own.)
- `MainWindow.axaml`: `Grid RowDefinitions="*,Auto"`; left pane (media files: folder path + Browse + Scan, ScannedFiles ListBox), middle Link Clip button, right pane (Shots: Add/Edit Shot toolbar, Shots ListBox with status badge, per-clip unlink). Status bar at bottom-center. No `<Menu>`/`<MenuBar>`/`<ToolBar>` currently exists.
- `MainWindow.axaml.cs`: `StartStatusBarAutoClear` (1s DispatcherTimer, 10s auto-clear), `OnBrowseFolderClicked` (folder picker), `OnAddShotClicked`, `OnEditShotClicked`, `OnUnlinkClipClicked` (walks visual tree).

### FileScannerService
- Recursively scans for `.mp4/.mov/.mxf/.avi/.mkv/.webm/.m4v`, skips reparse points, reads `FileInfo`, ffprobe JSON for first video stream, 30s/file timeout, per-file failure → null metadata + warning, never aborts scan.
- `SaveAsync`: distinguishes Add vs Update via prefetched `existingIds` set (Guid identity matched by normalized absolute path). Preserves existing Guid.

### Startup / Program
- `Program.cs` — standard Avalonia `[STAThread]` + `StartWithClassicDesktopLifetime`.

### Tests
- `DatabaseServiceTests`: verifies path under ApplicationData/Shotlink; `InitializeAsync` creates schema + seeds 1 default, idempotent on 2nd call.
- `TestDatabase` helper: temp-file DB, `Pooling=False`, `EnsureCreated`.
- 69 tests passing per PROJECT_CONTEXT (verify current count).

### Docs conventions
- `PROJECT_CONTEXT.md` references `docs/refactoring/` (5 files) but **the `docs/` directory does NOT exist** — those plans were apparently from an earlier session and the files are absent. So there is **no existing docs convention** in the repo.
- `.gitignore` / `.worktreeinclude` are standard .NET ignores (no app-specific `.shotlink` entries yet).

---

## 2. Persistence-Across-Restarts Bug — Current Diagnosis

**Symptom (stated by user):** Data is not retained when the app is closed and reopened.

**Verified facts:**
- DB path is stable: `%APPDATA%/Shotlink/shotlink.db`, created via `GetDatabasePath()` (creates the dir if missing).
- `EnsureCreatedAsync()` is called once at startup (`App.axaml.cs:56`). It creates schema+seed only if the DB does not exist.
- Writes happen via `SaveChangesAsync()` in `ShotListViewModel` and `FileScannerService`, each with its own `await using` `ProductionContext`.
- `SaveAsync` in the scanner DOES commit (SaveChangesAsync).

**Hypotheses to investigate (NOT yet confirmed):**
1. **The "Default Project" seed + empty-shotlist UX gap.** App always seeds one "Default Project" shot. The shot list *should* show it. If `InitializeAsync()` is never called from `App`, the in-memory collection starts empty and only loads when a trigger fires. This is a UI/data-loading gap, not necessarily data loss.
2. **Potential data-loss candidates to rule out:**
   - Does anything call `EnsureDeleted`/`DeleteDatabase`/`DeleteAllAsync`? **Search found none** (verified via regex across *.cs).
   - Does the seed overwrite? No — it only adds if none exist.
   - Is the connection string / path different between runs? No — deterministic.
   - WAL/temp files? Default journal mode = `DELETE`, not WAL; single file. Need to confirm.
   - Is `Pooling` causing connections to hold the file open and lose data? EF Core Sqlite default pooling keeps pooled connections; but `await using` disposes the context, releasing the connection back to the pool (not closing the file). Data is committed to the file on `SaveChangesAsync`. Unlikely to lose data.
3. **Most likely real causes to confirm by testing:**
   - `MainWindowViewModel.InitializeAsync()` is not invoked at startup → shot list never populated → user sees nothing and concludes "data is lost" (a **UX/loading defect**, not storage loss).
   - Alternatively, the app genuinely creates a fresh DB each run because of some environment issue (e.g., `%APPDATA%` not writable, temp profile, sandbox) — needs runtime verification.
   - Or the user's data was seeded into a DB that got replaced (e.g., they deleted the file, or a different profile).

**CONCLUSION (pending verification):** Cannot yet distinguish "data never persisted / never loaded" from "data lost." Root cause needs a runtime check: (a) confirm the DB file persists across runs at the known path, (b) confirm `InitializeAsync()` is wired, (c) confirm the shot list loads on startup, (d) check SQLite journal mode and that `SaveChangesAsync` commits. **Must NOT delete/reset DB to test.** Recommend a regression test that seeds a shot, disposes context, opens a *new* context on the same file, and asserts the shot is present.

---

## 3. Outstanding Investigation Items
- [ ] Confirm ShotListViewModel does not auto-load on construction (no `LoadShotsAsync` in constructor).
- [ ] Confirm SQLite journal mode (DELETE vs WAL) — affects Save As copy safety.
- [ ] Confirm whether `InitializeAsync()` is truly uninvoked from the app.
- [ ] Check git history for prior persistence behavior (optional).
- [ ] External research: Avalonia menu/toolbar patterns, `.shotlink`/SQLite-as-container strategies, EF Core 9 SQLite migration guidance, SQLite file copy safety.

---

## 4. Decisions (FINAL — user-approved)

D1=A (fix persistence first via Phase 0), D2=A (regression test first), D3=A (reopen last project + launcher for first run), D4=A (single `.shotlink` file), D5=deferred on-demand (no first-run conversion wizard; migrate individual `.shotlink` files later), D6=A (adopt EF Core migrations; new project DBs carry migration history via the pipeline; `EnsureCreated` only for brand-new DBs/tests), D7=B (no top-level Project menu — project commands live under File), D8=A (omit Undo/Redo & Copy/Paste for v1), D9=A (About + Version only), D10=A (per-op commit, no timer), D11=A (require a project before scanning), D12=A (keep WAL + Backup API for Save As), D13=A (add `RelativePathHint`).

Baseline migration: the current `Shot`/`FileEntry`/`ShotClip` schema is captured as the **first** migration (baseline history); `RelativePathHint` is added as the next migration. This makes every `.shotlink` file future-migratable without data loss.

**Startup intent:** first run → blank screen, user must create a project and choose its location; every subsequent run → last project auto-opens.

---

## 5. Next Steps

### Phase 0 — DONE (2026-10-22)
- Added `tests/Shotlink.Tests/PersistenceAcrossRestartTests.cs` (2 tests): proves a `Shot` and a `FileEntry` committed by one short-lived `ProductionContext` are visible via a fresh context on the same file. 72/72 tests pass.
- Wired `MainWindowViewModel.InitializeAsync()` into `App.axaml.cs` (non-awaited fire-and-forget after `StartStatusBarAutoClear`), so the shot list loads at startup. This closes the most likely UX cause of the "data not retained" complaint — an empty list at startup — without changing any storage/DB strategy.
- Phase 0 deliberately did NOT change the DB init strategy or schema.

### Phase 1 — DONE (2026-10-22)
- Scaffolded `src/Shotlink.Core/Migrations/`: `20261022204541_0001_Baseline` (all three entities with correct FK behavior — Cascade Shot→ShotClip, Restrict FileEntry→ShotClip) and `20261022204807_0002_FileEntry_RelativePathHint` (Phase 3 column, landed in baseline history).
- `DatabaseService.InitializeAsync` now calls `context.Database.MigrateAsync()` (idempotent; creates DB + applies pending migrations on first run) instead of `EnsureCreatedAsync()`.
- `TestDatabase` (test helper) switched from `EnsureCreated()` to `Migrate()` so temp DBs carry history. Required fix: `EnsureCreated()` records no history, so mixing it with `Migrate()` on a fresh DB raised "table already exists" (was failing one test; now 72/72).
- Added `src/Shotlink.Core/Database/ProductionContextFactory.cs` implementing `IDesignTimeDbContextFactory<ProductionContext>` so the `dotnet ef` tool can instantiate the context at design time (context has no parameterless ctor). Uses a throwaway `design-time.db`.
- `FileEntry` gained the `RelativePathHint` property (Phase 3).
- Verification: `dotnet ef migrations list` shows both migrations; full solution builds clean (0 warnings/errors); `dotnet test` = 72/72 pass.

### Next: Phase 2 (Project service core — Core)
Core-only project lifecycle abstraction (`IProjectSession`, `IProjectService`, `ProjectService`, `RecentProjectStore`), no Avalonia. Register in `AddShotlinkCore()`.
