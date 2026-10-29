# Project Context

> Last updated: 2026-10-26 (launcher modal redesign)
> Session: Launcher modal redesign — dimmed backdrop + no auto-open default project
> Branch: main (working from `e:/Software Projects/shotlink`)

## What's In Progress

The launcher modal redesign completed this session (2026-10-26). It converts
[`LauncherModal`](src/Shotlink.Desktop/Views/Dialogs/LauncherModal.axaml.cs) into a true modal with a
dimmed, unclickable `#CC101010` backdrop and removes DB init/seed from app startup so the launcher is the
first thing shown on every launch. See **Current State** and **Recent Decisions** for details.

Nothing outstanding. All phases 0–7 are complete. Full-plan inspection on 2026-10-25 found the plan
implemented, but with one functional gap (recent-submenu never populated/enabled at runtime) and a
few minor cosmetic concerns (see **Inspection Review 2026-10-25** below). No phase is unimplemented;
the gap is a runtime wiring omission, not a missing phase.

On 2026-10-28 a code-health review ran and the user approved a set of fixes. Action plan is in
[`docs/code-health-plan.md`](docs/code-health-plan.md) (nothing implemented yet); deferred items live in
[`docs/deferred-work.md`](docs/deferred-work.md).

## Current State

- [x] **Phase 0** — persistence diagnosis: regression test + startup-load wiring (see below)
- [x] **Phase 1** — EF Core migrations scaffolded + applied via pipeline
- [x] **Phase 2** — project lifecycle (Core only)
- [x] **Phase 3** — `.shotlink` portability (media resolves relative to project file dir)
- [x] **Phase 4** — project bar view model (Core)
- [x] Phase 5 — Desktop project dialogs
- [x] Phase 6 — menu bar + toolbar
- [x] Phase 7 — startup launcher + older-project warning

Phases 5–7 are the Desktop project UI block; all are complete.

### Launcher Modal Redesign (DONE — 2026-10-26)
- [`LauncherModal`](src/Shotlink.Desktop/Views/Dialogs/LauncherModal.axaml.cs) is now a **true modal**: a
  semi-transparent `#CC101010` full-window backdrop sits behind a centered, opaque card, so the app
  behind it is dimmed and unclickable. (Avalonia 12.1.3 has no built-in dimmable backdrop, so this is a
  custom full-overlay window.)
- App startup no longer calls
  [`DatabaseService.InitializeAsync()`](src/Shotlink.Core/Database/DatabaseService.cs), so no
  `shotlink.db` or "Default Project" is auto-created on launch. The launcher is now the first thing
  shown on every startup.
- The production DB is created lazily by [`ProjectService.CreateAsync`/`OpenAsync`](src/Shotlink.Core/Projects/ProjectService.cs)
  (which already call `MigrateAsync`).
- Launcher layout: recent projects list (main content) + **New Project** (launches the create-new-project
  dialog) and **Open Existing Project** (opens the file browser limited to `.shotlink` files) below the
  list; clicking a recent project opens it.
- [`RecentProjectStore`](src/Shotlink.Core/Projects/RecentProjectStore.cs) persists to
  `%APPDATA%/Shotlink/recent-projects.json` and is already DB-independent — it returns an empty list when
  the file doesn't exist, which is verified safe for first run.

### Phase 0 (DONE)
- `tests/Shotlink.Tests/PersistenceAcrossRestartTests.cs` (2 tests): proves a `Shot`/`FileEntry`
  committed by one short-lived `ProductionContext` is visible via a fresh context on the same
  temp-file DB. The failing-app concern was a **startup-load gap**, not storage loss.
- Phase 0 initially wired a startup shot load. The project-session refactor now loads the chosen
  project's shots on project change; Phase 7 still needs to finish launcher startup/recent wiring.
- Did NOT change the DB init strategy or schema.

### Phase 1 (DONE)
- `src/Shotlink.Core/Migrations/20261022204541_0001_Baseline.cs` — captures current schema
  (Shot/FileEntry/ShotClip), FK behavior: Cascade Shot→ShotClip, Restrict FileEntry→ShotClip.
- `src/Shotlink.Core/Migrations/20261022204807_0002_FileEntry_RelativePathHint.cs` — adds Phase 3
  column so it lands in baseline history.
- `DatabaseService.InitializeAsync` now calls `context.Database.MigrateAsync()` (was
  `EnsureCreatedAsync`).
- `ProductionContextFactory` (`IDesignTimeDbContextFactory<ProductionContext>`) added so `dotnet ef`
  can instantiate the context at design time.

### Phase 2 (DONE)
- `src/Shotlink.Core/Projects/IProjectSession.cs` + `ProjectSession.cs` — session snapshot (id,
 path, name, DbContextOptions, dirty state). `ProjectPath` can be null (unsaved draft).
- `src/Shotlink.Core/Projects/IProjectResult.cs` + `ProjectResult.cs` — success/failure result with
 `Ok(...)` / `Fail(...)` factories (renamed from Success/Failure to avoid a name/type clash).
- `src/Shotlink.Core/Projects/IProjectService.cs` + `ProjectService.cs` — singleton owning the active
 session; `CreateAsync`, `OpenAsync`, `CloseAsync`, `SaveAsync`, `SaveAsAsync`, `SaveAsTempAsync`,
 `LoadRecentAsync`, `RemoveRecentAsync`, `ClearRecentAsync`, `MarkDirty`. Successive projects are
 isolated (each opens its own `ProductionContext`); failure never leaks data between stores.
- `src/Shotlink.Core/Projects/IRecentProjectStore.cs` + `RecentProjectStore.cs` — capped (10) JSON
 history under `%APPDATA%/Shotlink/recent-projects.json`; injectable `storePath` for test isolation.
- `AddShotlinkCore()` registers `IRecentProjectStore` and `IProjectService` as singletons.
- `MainWindowViewModel` injects `IProjectService`, subscribes to `ProjectChanged`, and reflects the
 active project name in the window title.
- `tests/Shotlink.Tests/ProjectServiceTests.cs` — 14 project-service + 6 recent-store tests.
  Full suite: 95 passed / 0 failed. Full solution builds with 0 warnings / 0 errors.
- `TestDatabase` helper switched from `EnsureCreated()` → `Migrate()` (required fix; see landmine).
- `FileEntry.RelativePathHint` property added.
- Verify: `dotnet build Shotlink.slnx` clean; `dotnet test` = 95/95.

### Phase 3 (DONE) — portability
Media path resolution anchored to the directory containing the `.shotlink` file.
- `IProjectSession.ProjectRoot` + `ProjectSession.ProjectRoot` — the project directory (dir of the `.shotlink` file; null when unsaved).
- `FileEntry.IsMissing(projectRoot)` — on-demand existence check (relative hint expanded against root, else absolute `FilePath`).
- `FileScannerService.ScanFolderAsync(..., projectRoot)` — new optional 3rd param; `SaveAsync` stamps `RelativePathHint` via `PathResolver.UpdateRelativeHint` so clips resolve relative to the project file even after a move.
- `IFileScannerService.ScanFolderAsync` — added optional `projectRoot` (2-arg callers still fine; NSubstitute matches).
- `PathResolver.UpdateRelativeHint` already existed — reused it rather than reimplementing.
- `FolderBrowserViewModel.ScanFolderWithHintAsync` — hint-aware scan (used by the relink rescan flow).
- `MainWindowViewModel` — `ProjectRoot` bound from the active session; `ToggleScanCommand` threads it to the scanner.
- `FileScannerServiceTests` — 2 new tests (hint populated when root supplied; null when not); full suite 110 passed.
- Verify: `dotnet build Shotlink.slnx` clean (0/0); `dotnet test` = 110/110.

### Phase 4 (DONE) — project bar view model (Core)
- `src/Shotlink.Core/ViewModels/ProjectBarViewModel.cs` — Core-only, Avalonia-free command surface
  with `NewProject()`, `OpenProject()`, `Save()`, `SaveAs()`, `CloseProject()`, `Reload()`, `Exit()`.
  All are `[RelayCommand]` with `CanExecute` reflecting dirty/project-open state; `New`/`Open`/`Save-As`
  delegate to Desktop-supplied handlers (`NewProjectHandler`, `OpenProjectHandler`,
  `SaveAsProjectHandler`) so the Core layer stays dialog-free.
- `MainWindowViewModel` composes `ProjectBarViewModel` alongside `ShotListViewModel` and
  `FolderBrowserViewModel`; window `Title` and `IsDirty`/`IsProjectOpen` reflect the active session.
- Dirty tracking already wired: `ShotListViewModel.Link/Unlink/Create/Update` ops call
  `_projectService.MarkDirty()`; `ProjectBarViewModel` + `MainWindowViewModel` both subscribe to
  `IProjectService.DirtyChanged`.
- `tests/Shotlink.Tests/ProjectBarViewModelTests.cs` — 13 Core-only tests (title/dirty/open-state
  bookkeeping, dialog-hook wiring, command behavior, transient status). Full suite: 126 passed /
  0 failed. Build: 0 warnings / 0 errors.
- Verify: `dotnet build Shotlink.slnx` clean (0/0); `dotnet test` = 126/126.

### Phase 7 (DONE) — startup launcher + older-project warning
- Startup launcher: `App.axaml.cs` shows [`LauncherModal`](src/Shotlink.Desktop/Views/Dialogs/LauncherModal.axaml.cs) once per launch (no auto-open of the last project). The launcher reads the recent store, offers New/Open/Cancel, and on New/Open creates/opens the project and closes itself.
- Older-project warning (D14): [`ProjectService.OpenAsync()`](src/Shotlink.Core/Projects/ProjectService.cs) calls [`ProjectExporter.DetectLegacyProject()`](src/Shotlink.Core/Projects/ProjectExporter.cs), returns `IProjectResult.OkLegacy(...)` when the store's manifest predates the current format version (or has no manifest). [`ProjectBarViewModel`](src/Shotlink.Core/ViewModels/ProjectBarViewModel.cs) surfaces [`OlderProjectWarningModal`](src/Shotlink.Desktop/Views/Dialogs/OlderProjectWarningModal.axaml) (Upgrade disabled, Cancel closes without changing the file) and reverts via `RevertToPrevious()` on cancel.
- **Bug fixed:** `CreateAsync` previously called `CopyAndStamp(path, path, ...)` (same source/destination). The `Copy` step (`File.Delete` then `VACUUM INTO`) deleted the freshly created file before writing it back, leaving a store with migration history but 0 shots and 0 manifest rows — so `DetectLegacyProject` misfired as legacy on brand-new projects. Fixed by stamping the manifest directly on the new file via a new public [`ProjectExporter.StampManifest()`](src/Shotlink.Core/Projects/ProjectExporter.cs:147) (the prior private implementation extracted into the public method). `CreateAsync` now calls `_exporter.StampManifest(path, projectId, DisplayName(path))`.
- Tests: [`DetectLegacyProject_*`](tests/Shotlink.Tests/ProjectExporterTests.cs) (missing-manifest = legacy, fresh store = not legacy, older format version = legacy) and [`OpenAsync_*` legacy flags](tests/Shotlink.Tests/ProjectServiceTests.cs). Full suite: 138 passed / 0 failed. Build: 0 warnings / 0 errors.
- Migration remains later work (Upgrade stays disabled in the modal).

## Recent Decisions
- **D15 (2026-10-26):** the launcher is now a **true modal** with a dimmed/unclickable backdrop — a
  custom full-overlay window with a `#CC101010` backdrop (Avalonia 12.1.3 has no built-in dimmable
  backdrop). Startup no longer initializes/seeds the DB: [`DatabaseService.InitializeAsync()`](src/Shotlink.Core/Database/DatabaseService.cs)
  is no longer called on launch, so no `shotlink.db` or "Default Project" is auto-created. The production
  DB is created lazily by [`ProjectService`](src/Shotlink.Core/Projects/ProjectService.cs) (`CreateAsync`/`OpenAsync`
  already call `MigrateAsync`).
- **File menu:** Open Project opens a file picker filtered to `.shotlink`; Open Recent is a submenu
  with individual recent projects. The startup launcher also offers recent projects and New/Open.
- **D6 = A** (already recorded in `docs/decisions.md`): adopt EF Core migrations for project DBs;
  baseline scaffolded from current model; `RelativePathHint` is the next migration; use `Migrate()`
  for project and test databases.
- **D14:** eventually support opening older project files. Phase 7 adds the warning modal; Upgrade
  is visible but disabled for now, and Cancel closes without opening or changing the file. Migration
  is later work.
- **dotnet-ef 10.0.13** installed as a global tool to scaffold migrations.

## Landmines
- **`EnsureCreated` + `Migrate` cannot coexist** on the same DB: `EnsureCreated()` records no
  migration history, so running `Migrate()` on top raises "table already exists". This was failing
  one test until `TestDatabase` switched to `Migrate()`. Do NOT reintroduce `EnsureCreated()` in
  `DatabaseService` or `TestDatabase`.
- `ProductionContext` has **no parameterless ctor** (it takes `DbContextOptions<T>`), so the
  `dotnet ef` tool needs the `IDesignTimeDbContextFactory` in `ProductionContextFactory`. Don't
  remove it or scaffolding breaks.
- **`CopyAndStamp(path, path)` self-overlap (fixed in Phase 7):** stamping the manifest on a
  freshly created file must not use a same-source/destination `CopyAndStamp` — `Copy` deletes the
  destination before `VACUUM INTO` writes it, which destroyed the source and left 0 manifest rows.
  Stamp directly on the new file with [`ProjectExporter.StampManifest()`](src/Shotlink.Core/Projects/ProjectExporter.cs:147).

## Resume Here

1. **DONE (2026-10-26): Launcher modal now shows on startup.** Root cause was that `App.OnFrameworkInitializationCompleted()` called `ShowLauncherAsync(mainWindow, vm)` before `mainWindow` was shown — Avalonia's `ShowDialog` needs a visible owner, so it threw `InvalidOperationException: Cannot show window with non-visible owner`, which was swallowed by the try/catch in `ShowLauncherAsync`. Fixed by adding `mainWindow.Show()` before `ShowLauncherAsync` in `src/Shotlink.Desktop/App.axaml.cs` (lines 107–109). Build clean, 141 tests pass.
2. Manual verification: confirm on a fresh install (no DB, no recent-projects.json) the launcher shows the dimmed modal with an empty recent list + New Project / Open Existing Project buttons.
3. (Optional) Refactor `App.ShowLauncherAsync`'s switch into an `internal static` helper + `InternalsVisibleTo` to make the launcher wiring unit-testable (the recommended launcher-wiring test is still skipped for this reason).

## Code Health (2026-10-28)

A code-health review identified issues; the user approved fixes. **Both phases implemented and green (2026-10-29).**
- Action plan: [`docs/code-health-plan.md`](docs/code-health-plan.md) — Phase 1 = A1–A4 correctness fixes; Phase 2 = B2–B3 dead-code cleanup.
- Deferred: [`docs/deferred-work.md`](docs/deferred-work.md) — B1 `MediaFolderHint` (user will reinvestigate), C1 `FindInRoot` perf, C2 DTO refactor, C3 parallel ffprobe.

### Implemented — Phase 1 (A1–A4)
- **1A** `ProjectService.CloseAsync()` no longer wipes recent history (removed `_recentStore.ClearAsync()`); added `ProjectServiceTests.CloseAsync_KeepsRecentProjectHistory`.
- **1B** `FileEntry.IsMissing()` guards a null/empty `projectRoot` when a relative hint is present (returns `true`); added `FileEntryIsMissingTests` (null-root → `true`, existing file → `false`).
- **1C** `ShotListViewModel.LoadShotsAsync()` catch no longer rethrows (the caller awaits it directly, so a throw would abort a project switch / crash the UI). It logs via `ILogger` and raises a `StatusChanged` Error status instead. Updated `LoadShotsAsync_ResetsIsLoading_Finally_WhenLoadThrows` to assert no-throw + error status.
- **1D** `LoadShotsAsync()` reads with `AsNoTracking()` (VM display) and self-heals status drift by persisting via a separate tracked reload of only the drifted shots. Guarded against the stale-VM bug by updating `.Status` on the untracked copy in the first loop.

### Implemented — Phase 2 (B2–B3)
- **2A (B2)** Removed obsolete "Default Project" seeding: the inline seeding block and the no-arg `DatabaseService.InitializeAsync()` overload are gone; migration-driven `InitializeAsync(DbContextOptions)` is the sole entry point. Renamed `DatabaseServiceTests.InitializeAsync_CreatesSchemaAndSeedsDefaultProject` → `InitializeAsync_CreatesSchemaViaMigration_NoSeeding` (verifies the "Shots" table exists via the SQLite schema + 0 seeded rows; a second call is a no-op).
- **2B (B3)** Removed the unused `MarkDirty(Guid projectId)` overload from `IProjectService` and `ProjectService`; the zero-arg `MarkDirty()` on `ProjectSession` is retained. Updated `ProjectServiceTests.MarkDirty_TogglesDirtyFlagOnActiveProject` to call the zero-arg overload.

### Test status
Baseline: 117 passing. After phases: **120 passing, 0 failing**, 3 pre-existing nullable warnings (unchanged, unrelated to this work).

## Inspection Review 2026-10-25 (full-plan verification)

Verified every Phase 0–7 file against implementation.md, menu-bar.md, persistence.md, project-model.md,
decisions.md, and running-context.md. The plan is implemented: migrations plus Migrate(), project
service/session/exporter/recent store, `.shotlink` portability via `RelativePathHint`, project bar VM,
all Desktop dialogs, menu/toolbar, launcher, and the D14 warning modal are present and wired correctly.
The test suite is consistent with the plan (138 tests). No phase is missing or unimplemented.

Two issues surfaced while inspecting:

- **GAP-1 (functional) — Open Recent submenu is never populated/enabled at runtime.**
  `File → Open Recent` (`MainWindow.axaml` lines 47–66) binds its `IsEnabled` to
  `ProjectBar.HasRecentProjects` and its items to `ProjectBar.RecentProjects`, each invoking
  `ProjectBar.OpenRecentProjectCommand`. But `ProjectBar.LoadRecentAsync()` (which reads
  `IProjectService.LoadRecentAsync()` and sets `HasRecentProjects`) has **no runtime call site**, and
  `MainWindowViewModel.LoadRecentAsync()` (a passthrough) is likewise never invoked.
  `ProjectBar.OpenRecentProjectHandler` is declared but **never assigned** in
  `DesktopProjectDialogService.WireProjectDialogs` (lines 33–43), so `CanOpenRecent()` is always false.
  Net effect: the Open Recent submenu is always disabled. Contradicts `menu-bar.md` §2.4. Fix = assign
  the handler and call `LoadRecentAsync()` on window show. A unit test asserts `LoadRecentAsync()`
  populates the list, but none asserts the wiring is actually attached.

- **CONCERN-2 (cosmetic) — OlderProjectWarningModal text diverges from the D14 modal spec.**
  `decisions.md` §14 specifies an **Upgrade (disabled)** + **Cancel** modal whose body says the upgrade
  makes the file incompatible with older ShotLink versions. The implemented modal
  (`OlderProjectWarningModal.axaml`) shows **Open Anyway** + **Cancel** with "upgraded in place" text
  and no disabled Upgrade button. It matches the runtime behavior (advisory warning, Cancel reverts via
  `ProjectService.RevertToPrevious()`), but not the documented wording. Decide whether to align.

- **CONCERN-3 (cosmetic) — Launcher cancel button reads "Close"** vs the "Cancel" label used by the D14
  modal. Acceptable; low priority.

- **Note:** `dotnet build` / `dotnet test` were NOT re-run during this review; confirm the green state.

## Resolved 2026-10-25

All three open items were implemented and covered by tests; the suite is green (141 tests, 0 warnings).

- **GAP-1 (resolved):** `File → Open Recent` is live. `WireProjectDialogs` assigns `OpenRecentProjectHandler`; `App.axaml.cs` calls `ProjectBar.LoadRecentAsync()` on startup. Added test coverage.
- **CONCERN-2 (resolved):** the D14 modal now uses the exact user wording and offers an **enabled Upgrade** + **Cancel**. `ProjectService.UpgradeAsync()` migrates the file in place by re-stamping the manifest at the current format version. The modal's `proceed` outcome now drives Open vs. Upgrade.
- **CONCERN-3 (resolved):** the launcher lost its Cancel button and is now uncloseable — it shows only New/Open plus the recent list and disappears once a project is opened.

## Environment & Setup
- .NET 10, EF Core 9 (Sqlite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx`. Test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`
  (138 tests).
- SQLite CVE-2025-6965 patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` native-only swap (in csproj).
- Global tool needed for migrations: `dotnet-ef` (installed 10.0.13).
