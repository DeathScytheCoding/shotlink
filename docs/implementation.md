# Implementation Phases, File Changes, Testing, Risks

> Phase: Planning only. No source, config, DB, or tests are modified.
> See `running-context.md` for a live working note and doc index.
> Related: `menu-bar.md`, `persistence.md`, `project-model.md`, `decisions.md`.

This document splits the work into small, independently implementable and testable phases. Each phase can be handed to a coding agent.

---

## Phase 0 — Diagnose the persistence bug (preliminary, recommended first)

Goal: fix the high-priority "data not retained across restarts" defect **without** the project architecture, so the app is usable before the larger change.

### Steps
1. **Add a regression test** (`tests/Shotlink.Tests/`): seed a `Shot` via one `ProductionContext` on a temp file, dispose it, open a **new** `ProductionContext` on the **same** file, assert the shot persists. Proves storage works; if it fails, the environment/path is the cause.
2. **Wire startup load**: call `MainWindowViewModel.InitializeAsync()` from `App.axaml.cs` after DB init (or trigger `ShotList.LoadShotsAsync()`), so the shot list populates on startup. This addresses the most likely UX cause (empty list at startup).
3. If the regression test fails, investigate the environment (writable `%APPDATA%`) before changing storage.

### Acceptance
- New-shot then reopen → shot present.
- Existing tests still pass (69/69 expected).

### File changes (Phase 0)
| File | Change | Why |
| --- | --- | --- |
| `App.axaml.cs` | Call `vm.InitializeAsync()` after DB init | Load shots at startup |
| `tests/.../PersistenceAcrossRestartTests.cs` | New regression test | Prove cross-run persistence |

> This phase does **not** change the DB init strategy or schema.

---

## Phase 1 — EF Core migrations infrastructure (foundational)

**Goal: guarantee that future schema changes to a `.shotlink` project file can be applied without data loss.** This is the prerequisite that makes D6=A real. Per the user's requirement, a newly created project file must carry EF Core migration history so the app can migrate it later; it must NOT be created with `EnsureCreated()` (which records no history and cannot be combined with `Migrate()`).

### Steps
1. **Scaffold the `Migrations/` folder** for `ProductionContext` from the current model (all entities: `Shot`, `FileEntry`, `ShotClip`).
2. **Configure the DbContext to run migrations** wherever a project DB is opened/created: call `context.Database.Migrate()` on open. Keep `EnsureCreated()` **only** for brand-new DBs created outside the pipeline and for the test `TestDatabase` helper (temp files, no persistence needed).
3. **Add a migration for `RelativePathHint`** now (nullable `FileEntry.RelativePathHint`) so it lands in the same history as the scaffolded baseline. Do this in Phase 3.
4. **Verify:** a project DB opened via the pipeline shows `__EFMigrationsHistory` rows and `context.Database.CanMigrate()` is meaningful.

### Acceptance
- A fresh project DB created through the pipeline has migration history (not `EnsureCreated`).
- Future migrations can be added and applied via `Migrate()` without data loss.
- Existing tests still pass.

### File changes (Phase 1)
| File | Change | Why |
| --- | --- | --- |
| `src/Shotlink.Core/Migrations/*.cs` | New | Scaffolded migration history |
| `src/Shotlink.Core/Database/DatabaseService.cs` | Add `Migrate()` on open; keep `EnsureCreated` for brand-new DBs/tests | Apply history per project DB |
| `tests/.../TestDatabase.cs` | Keep `EnsureCreated` (temp, ephemeral) | No migration needed for temp DBs |

> This is the foundational phase: no project service or UI exists yet, but it changes how project DBs are created and makes every later phase's schema safe to evolve.

---

## Phase 2 — Project service core (Core)

Goal: a project/lifecycle abstraction with no Avalonia dependency.

### Steps
1. Define `IProjectSession` interface (Core): `ProjectId`, `ProjectPath`, `Name`, scoped `DbContextOptions<ProductionContext>`, `IsDirty`, `IsUnsaved`.
2. Define `IProjectService` (Core): `CreateAsync`, `OpenAsync`, `CloseAsync`, `SaveAsync`, `SaveAsAsync`, `SaveAsTempAsync`, `LoadRecentAsync`, `SetActiveAsync`, `PendingChange` tracking, error reporting.
3. Implement `ProjectService` (Core):
   - Manages active `IProjectSession`.
   - Coordinates short-lived contexts per op.
   - Transactional persistence (each op commits on success).
   - Pending-op / dirty tracking.
   - Recent-history management (app-wide store).
4. Register in `AddShotlinkCore()`.

### Acceptance
- Unit tests: create/open/close/save/save-as against temp DBs; switching projects shows no data leakage; failed open leaves previous project active.

### File changes (Phase 2)
| File | Change | Why |
| --- | --- | --- |
| `src/Shotlink.Core/Projects/IProjectSession.cs` | New | Project session contract |
| `src/Shotlink.Core/Projects/IProjectService.cs` | New | Lifecycle API |
| `src/Shotlink.Core/Projects/ProjectService.cs` | New | Implementation |
| `src/Shotlink.Core/Projects/RecentProjectStore.cs` | New | App-wide recent history |
| `src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs` | Register new services | DI wiring |

---

## Phase 3 — Project file format & Save As (Core)

Goal: `.shotlink` file format, path portability, safe copy.

### Steps
1. Add manifest table + `ShotlinkProjectManifest` entity (Core): `ProjectId`, `Name`, `FormatVersion`, `CreatedUtc`, `UpdatedUtc`, `SourcePathHint`, `RelativeRootHint`.
2. Add `RelativePathHint` column to `FileEntry` (migration/convert — see `decisions.md` migration decision).
3. Implement path resolution (relative hint → absolute fallback → missing/re-point).
4. Implement Save As via the **Backup API / `VACUUM INTO`** (verify exact EF Core 9 API surface first). Copy to a fresh target; switch session to it.
5. Validate format version on open; reject incompatible versions.

### Acceptance
- Save As produces an independent `.shotlink`; editing it does not affect the original.
- Missing/moved clip reported; re-point works.
- SQLite consistency verified (no corruption after copy).

### File changes (Phase 3)
| File | Change | Why |
| --- | --- | --- |
| `src/Shotlink.Core/Entities/ShotlinkProjectManifest.cs` | New | Manifest entity |
| `src/Shotlink.Core/Entities/FileEntry.cs` | Add `RelativePathHint` | Portability |
| `src/Shotlink.Core/Entities/ProductionContext.cs` | Register manifest, wire relative hint | Schema |
| `src/Shotlink.Core/Projects/ProjectExporter.cs` | New | Save As / copy logic |
| `src/Shotlink.Core/Projects/PathResolver.cs` | New | Path resolution |

---

## Phase 4 — Project bar view model (Core)

Goal: the command surface for menu/toolbar.

### Steps
1. `ProjectBarViewModel` (Core): `NewProjectCommand`, `OpenProjectCommand`, `SaveCommand`, `SaveAsCommand`, `CloseProjectCommand`, `ExitCommand`, recent-project handling. All `[RelayCommand]` with `CanExecute` reflecting dirty/project-open state.
2. `MainWindowViewModel`: compose `ProjectBarViewModel`; expose `IsProjectOpen`, `IsDirty`, active project identity; update window `Title`.
3. Dirty tracking integration with existing shot/clip ops.

### Acceptance
- Commands enabled/disabled correctly with/without a project.
- Menu/toolbar share the same command.

### File changes (Phase 3)
| File | Change | Why |
| --- | --- | --- |
| `src/Shotlink.Core/ViewModels/ProjectBarViewModel.cs` | New | Project commands |
| `src/Shotlink.Core/ViewModels/MainWindowViewModel.cs` | Compose ProjectBarViewModel; title/dirty state | Composition |

---

## Phase 5 — Desktop project dialogs (Desktop)

Goal: New/Open/Save-As UI.

### Steps
1. `NewProjectDialog` (modal): name + location picker.
2. `OpenProjectDialog` (modal): browse + recent list.
3. `SaveAsDialog` (modal): location picker.
4. Wire dialogs to `ProjectBarViewModel` commands in `MainWindow.axaml.cs`.
5. Handle loading/switching UI state (loading indicator, disabled project commands).

### Acceptance
- Dialogs open; cancel leaves state unchanged; failures reported.

### File changes (Phase 5)
| File | Change | Why |
| --- | --- | --- |
| `src/Shotlink.Desktop/Views/Dialogs/NewProjectDialog.axaml(.cs)` | New | New project UI |
| `src/Shotlink.Desktop/Views/Dialogs/OpenProjectDialog.axaml(.cs)` | New | Open project UI |
| `src/Shotlink.Desktop/Views/Dialogs/SaveAsDialog.axaml(.cs)` | New | Save As UI |
| `src/Shotlink.Desktop/IDesktopProjectDialogService.cs` | New | Desktop dialog service contract |
| `src/Shotlink.Desktop/DesktopProjectDialogService.cs` | New | Dialog orchestration (New/Open/Save-As) |
| `src/Shotlink.Core/ViewModels/ProjectBarViewModel.cs` | New flow: create then open | New command now creates the store |
| `src/Shotlink.Desktop/App.axaml.cs` | Register service + wire dialogs | Startup wiring |

---

## Phase 6 — Menu bar + toolbar (Desktop)

Goal: the visible menu bar and toolbar.

### Steps
1. Add `<Menu DockPanel.Dock="Top">` to `MainWindow.axaml` with File/Edit/View/Help (and Project if chosen) per `menu-bar.md`.
2. Add a `<ToolBar>` below the menu with high-frequency buttons.
3. Bind all menu/toolbar items to the Core commands (shared implementation).
4. Add `InputGesture`, `Separator`, `ToggleType` for View toggles.
5. **Verify every `x:DataType`** (compiled bindings on).

### Acceptance
- Every menu/submenu opens and shows expected commands.
- Menu + toolbar share implementation; shortcuts work and don't conflict.
- Disabled states correct; no project → project commands disabled.
- Build clean.

### File changes (Phase 6)
| File | Change | Why |
| --- | --- | --- |
| `src/Shotlink.Desktop/MainWindow.axaml` | Add Menu + Toolbar | Menu bar UI |
| `src/Shotlink.Desktop/MainWindow.axaml.cs` | Handle menu actions if needed | Fallback handling |

---

## Phase 7 — Startup behavior & last-activity (Desktop)

> **Schema-migration warning (D14):** When the app updates and a project file's schema version no longer matches the running app, surface a **modal** warning the user that the project needs migration. Detect the mismatch in the open path (`ProjectService.OpenAsync` / `IProjectSession.NeedsMigration`) and host the modal from the Desktop layer; Core stays dialog-free. Do not migrate without explicit user action. The actual per-file migration remains the on-demand operation deferred in D5.
>
> **Modal specifics:** the modal body says something like, "This project file is from an older version and will need to be upgraded. By doing this you will not be able to open this project file in older versions of ShotLink." It has exactly **two buttons**:
> - **Upgrade** (primary) — migrates the project file the user is trying to open, then proceeds to open it. This is the only action that mutates the file.
> - **Cancel** — closes the modal and does nothing; the project is left unopened and the file is left untouched.

Goal: open to a blank (unsaved) project on startup; the app never auto-opens the last project.

### Steps
1. On startup, leave no project open — the UI starts at the "create a project" state.
2. Create a `Projects` folder under `%APPDATA%/Shotlink/` (`%APPDATA%/Shotlink/Projects`) to host default projects and serve as the default save location for new/Save-As projects. Figure out the exact path resolution (reuse the app-data location the app already uses for its database/logs).
3. Wire the default save location into the Save/Save-As flow so new projects land in `Projects` by default.

### Acceptance
- App starts with no project open every run (no last-project auto-reopen).
- New/Save-As projects default to the `Projects` folder under `%APPDATA%/Shotlink/`.
- Users still create a project by choosing New/Open; no first-run conversion wizard.

> **Deferred (not in scope now):** on-demand migration of an individual `.shotlink` file to a newer schema version. Defer until old data actually needs migrating; the migration infra (Phase 1) will make this possible without data loss.

---

## File-Level Change List (consolidated)

**New Core files:** `IProjectSession`, `IProjectService`, `ProjectService`, `RecentProjectStore`, `ProjectExporter`, `PathResolver`, `ShotlinkProjectManifest` entity, EF Core `Migrations/` scaffold (Phase 1).
**New Desktop files:** `NewProjectDialog`, `OpenProjectDialog`, `SaveAsDialog`, test file `PersistenceAcrossRestartTests`.
**Modified:** `ServiceCollectionExtensions` (DI), `MainWindowViewModel` (compose ProjectBarViewModel), `App.axaml.cs` (startup load), `DatabaseService` (run `Migrate()` on open), `ProductionContext` + `FileEntry` (manifest + relative hint), `MainWindow.axaml` (Menu + Toolbar), tests/docs.

> **Deferred (not in scope):** on-demand migration of an individual `.shotlink` file to a newer schema version. Defer until old data actually needs migrating; the Phase 1 migration infra makes it possible without data loss.

---

## Testing Plan

### Automated
- **Persistence regression** (Phase 0): seed → dispose → new context on same file → assert present.
- **Migration infra (Phase 1):** a project DB created through the pipeline carries `__EFMigrationsHistory` (not `EnsureCreated`); `Migrate()` applies cleanly.
- **Project lifecycle**: create/open/close/reopen; switch projects (no data leakage); save-as independence (edit both projects independently).
- **Save As SQLite consistency**: no corruption after copy; original unchanged.
- **Invalid/corrupt/incompatible project files**: rejected gracefully.
- **Missing/moved media**: reported; re-point works.
- **Failed writes/inaccessible locations**: reported; previous state preserved.
- **Recent history**: add/validate/skip invalid entries.
- **Menu/toolbar**: each command invokes correct behavior; menu+toolbar share implementation; shortcuts work/no conflicts; enabled/disabled reflect state; destructive actions confirm; no-project state correct; switching/long-running ops don't strand UI; usable at supported sizes; existing workflows still function.
- **Regression**: the persistence-across-restarts defect (Phase 0).

### Manual
- Full end-to-end: new project → scan → link → close → reopen → verify.
- Save As → edit both files → verify independence.
- Menu/toolbar at min/max window sizes; every shortcut.
- Power-loss simulation (if feasible): commit then kill process → data present.

---

## Risks & Mitigations

| Risk | Mitigation |
| --- | --- |
| Data loss / DB corruption | Backup API for Save As; never copy-and-overwrite an open DB |
| WAL/journal copy safety | Verify actual mode; use Backup API or full three-file handling |
| Connection lifetime | Short-lived contexts; no sharing across ops/tasks |
| Path portability | Relative hints + resolution + missing/re-point reporting |
| Migrations vs `EnsureCreated` | Adopt EF Core migrations for project DBs (Phase 1); scaffold baseline so new `.shotlink` files are future-migratable; `EnsureCreated` only for brand-new DBs/tests |
| Migration history not captured | Scaffold baseline migration from current model; add `RelativePathHint` as next migration; `Migrate()` per open project DB |
| UI state during switch | Keep old project loadable until new loads; disable project commands mid-op |
| Compiled bindings break build | Verify every new `x:DataType`; build after Phase 6 |
| EF Core 9 Save As API surface | Verify exact API before coding; don't assume a method exists |
| Existing data loss in migration | Deferred (D5); no first-run conversion wizard now; on-demand migration of individual files is a future phase |

---

## Acceptance Criteria (aggregate)

- Data persists across restarts (regression test green).
- New project DBs carry EF Core migration history (Phase 1); `Migrate()` applies per open project DB; baseline scaffolded from current model; future migrations possible without data loss.
- New/Open/Save/SaveAs/Close/Recent/Exit behave per `menu-bar.md`.
- Save As creates an independent copy; original unchanged; no corruption.
- Menu/toolbar share commands; shortcuts work; states correct.
- Existing clip/shot workflows still function.
- First run → blank screen; last project auto-reopens.
- Build clean; tests pass.
