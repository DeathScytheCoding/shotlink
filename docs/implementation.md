# Implementation Phases, File Changes, Testing, Risks

> Status: Phases 0–6 are complete; Phase 7 is the remaining implementation work.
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
2. **Configure the DbContext to run migrations** wherever a project DB is opened/created: call `context.Database.Migrate()` on open and for `TestDatabase`. Do not use `EnsureCreated()` for either.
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
| `src/Shotlink.Core/Database/DatabaseService.cs` | Use `Migrate()` for initialization | Apply history per project DB |
| `tests/.../TestDatabase.cs` | Use `Migrate()` so test DBs carry migration history | `EnsureCreated()` cannot be combined with `Migrate()` |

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
5. Validate format version on open; reject unsupported future versions and route older project versions to the D14 warning flow.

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
2. **Open Project** file picker: browse for and select one `.shotlink` file. Recent projects are accessed separately from File → Open Recent and from the startup launcher.
3. `SaveAsDialog` (modal): location picker.
4. Wire New/Open/Save-As through `DesktopProjectDialogService` to `ProjectBarViewModel` commands.
5. Handle loading/switching UI state (loading indicator, disabled project commands).

### Acceptance
- New/Save-As dialogs and the Open Project picker work; cancel leaves state unchanged; failures are reported.
- Open Project only allows `.shotlink` selections.

### File changes (Phase 5)
| File | Change | Why |
| --- | --- | --- |
| `src/Shotlink.Desktop/Views/Dialogs/NewProjectDialog.axaml(.cs)` | New | New project UI |
| `src/Shotlink.Desktop/Views/Dialogs/SaveAsDialog.axaml(.cs)` | New | Save As UI |
| `src/Shotlink.Desktop/IDesktopProjectDialogService.cs` | New | Desktop dialog service contract |
| `src/Shotlink.Desktop/DesktopProjectDialogService.cs` | New; orchestrate New/Open/Save-As, with Open filtered to `.shotlink` | Dialog orchestration |
| `src/Shotlink.Core/ViewModels/ProjectBarViewModel.cs` | New flow: create then open | New command now creates the store |
| `src/Shotlink.Desktop/App.axaml.cs` | Register service + wire dialogs | Startup wiring |

---

## Phase 6 — Menu bar + toolbar (Desktop)

Goal: the visible menu bar and toolbar.

### Steps
1. Add `<Menu DockPanel.Dock="Top">` to `MainWindow.axaml` with File/Edit/View/Help per `menu-bar.md`. File contains Open Project (file picker) and Open Recent (a submenu with one item per recent project).
2. Add a toolbar below the menu with high-frequency buttons.
3. Bind all menu/toolbar items to the Core commands (shared implementation).
4. Add `InputGesture`, `Separator`, `ToggleType` for View toggles.
5. **Verify every `x:DataType`** (compiled bindings on).

### Acceptance
- Every menu/submenu opens and shows expected commands.
- Menu + toolbar share implementation; shortcuts work and don't conflict.
- Disabled states correct; project-dependent commands are disabled with no project.
- Build clean.

### File changes (Phase 6)
| File | Change | Why |
| --- | --- | --- |
| `src/Shotlink.Desktop/MainWindow.axaml` | Add Menu + Toolbar | Menu bar UI |
| `src/Shotlink.Desktop/MainWindow.axaml.cs` | Handle menu actions if needed | Fallback handling |

---

## Phase 7 — Startup launcher & older-project warning (Desktop)

> **Older-project warning (D14):** When a user tries to open an older project, show a Desktop modal explaining that upgrading makes the file unavailable to older ShotLink versions. For these phases, show **Upgrade** disabled; wire **Cancel** to close the modal and leave the file unchanged and unopened. Implement the upgrade/migration operation later. Core stays dialog-free.
>
> **Modal specifics:** exactly two buttons. **Upgrade** is visible but disabled for now. **Cancel** closes the modal; the project remains unopened and untouched.

Goal: show the project launcher on every startup. Never auto-open the last project; let the user choose a recent project, open another project, create a project, or continue with no project open.

### Steps
1. At each app startup, leave no project open and show the launcher once. Populate its recent-project list from `IRecentProjectStore`; enable New/Open actions after their handlers are wired. A successful New/Open closes the launcher and activates the project. The launcher does not reopen during that run; File menu commands handle subsequent project changes. Closing the launcher continues to the main window with no project open.
2. Create a `Projects` folder under `%APPDATA%/Shotlink/` (`%APPDATA%/Shotlink/Projects`) to host default projects and serve as the default save location for new/Save-As projects. Figure out the exact path resolution (reuse the app-data location the app already uses for its database/logs).
3. Wire the default save location into the Save/Save-As flow so new projects land in `Projects` by default.

### Acceptance
- App shows the launcher once on every startup; recent projects are selectable and no project auto-opens. After New/Open, the launcher stays closed for that run.
- File → Open Project filters to `.shotlink`; File → Open Recent exposes individual recent projects in a submenu.
- The D14 older-project modal warns about backward incompatibility and offers an **enabled Upgrade** + **Cancel**. Confirming Upgrade runs `ProjectService.UpgradeAsync()`, which migrates the file in place (re-stamps the manifest at the current format version and applies pending migrations) while the project stays open. Cancel reverts to the previous project.
- New/Save-As projects default to the `Projects` folder under `%APPDATA%/Shotlink/`.
- Users still create a project by choosing New/Open; no first-run conversion wizard.

> **Deferred:** the operation behind Upgrade (migrating an individual `.shotlink` file). Keep Upgrade disabled until that operation is implemented.

---

## File-Level Change List (consolidated)

**New Core files:** `IProjectSession`, `IProjectService`, `ProjectService`, `RecentProjectStore`, `ProjectExporter`, `PathResolver`, `ShotlinkProjectManifest` entity, EF Core `Migrations/` scaffold (Phase 1).
**New Desktop files:** `NewProjectDialog`, `SaveAsDialog`, startup launcher and older-project warning modals (Phase 7); test file `PersistenceAcrossRestartTests`.
**Modified:** `DesktopProjectDialogService` (filter Open Project picker to `.shotlink`), `ServiceCollectionExtensions` (DI), `MainWindowViewModel` (compose ProjectBarViewModel), `App.axaml.cs` (startup launcher), `DatabaseService` (run `Migrate()` on open), `ProductionContext` + `FileEntry` (manifest + relative hint), `MainWindow.axaml` (Menu + Toolbar), tests/docs.

---

## Testing Plan

### Automated
- **Persistence regression** (Phase 0): seed → dispose → new context on same file → assert present.
- **Migration infra (Phase 1):** a project DB created through the pipeline carries `__EFMigrationsHistory` (not `EnsureCreated`); `Migrate()` applies cleanly.
- **Project lifecycle**: create/open/close/reopen; switch projects (no data leakage); save-as independence (edit both projects independently).
- **Save As SQLite consistency**: no corruption after copy; original unchanged.
- **Invalid/corrupt/future-version project files**: rejected gracefully; older-version projects show the D14 warning modal.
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
| Migrations vs `EnsureCreated` | Adopt EF Core migrations for project DBs and tests (Phase 1); scaffold baseline so new `.shotlink` files are future-migratable |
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
- Every run → launcher; user chooses a recent project, opens/creates a project, or continues with none open. No last-project auto-open.
- Build clean; tests pass.
