# Persistence Architecture & Project Model

> Phase: Planning only. No source, config, DB, or tests are modified.
> See `running-context.md` for a live working note and doc index.
> Related: `current-state.md` (findings), `project-model.md` (data model & file format), `decisions.md` (open choices).

---

## 1. Guiding Principles

- **Smallest robust change.** Do not rewrite the DB layer or introduce new frameworks. Reuse `ProductionContext`, the short-lived-context pattern, and `CommunityToolkit.Mvvm`.
- **Explicit save is never removed.** Automatic persistence ≠ automatic backup/undo/versioning. Keep explicit Save / Save As.
- **Never silently discard or overwrite.** Every project switch, save, and close preserves user data and reports errors.
- **Separate project data from app-wide state.** Shot/clip data belongs inside a project; preferences, recent history, and settings belong outside it.

---

## 2. Project Lifecycle

### 2.1 Lifecycle states

```mermaid
stateDiagram-v2
    [*] --> NoProject
    NoProject --> ProjectCreated: New Project
    NoProject --> ProjectOpened: Open Project
    ProjectCreated --> Active
    ProjectOpened --> Active
    Active --> ProjectSaved: Save / Save-As
    Active --> ProjectSwitched: Open New / New
    ProjectSwitched --> Active
    Active --> ProjectClosed: Close Project
    ProjectClosed --> NoProject
    Active --> NoProject: Exit (save last)
```

- **NoProject**: app started, no project open. Menu/toolbar disabled; UI shows a "no project" state.
- **Active**: a project is open and loaded.
- **ProjectSwitched**: a switch/cancel is in progress — disable project commands, show a loading indicator, keep the old project loadable until the new one loads (so a failed open does not strand the user).

### 2.2 A `ProjectService` (Core)

Owns the active-project identity, lifecycle, and persistence coordination. Lives in Core (no Avalonia). Responsibilities:

- Track `IProjectSession` (see 2.3).
- Create / open / close / save-as projects.
- Coordinate transactional persistence (see 2.4) and pending-operation tracking.
- Report persistence errors through the existing `RaiseStatus` funnel.

`IProjectSession` (new interface in Core):

- `Guid ProjectId`
- `string? ProjectPath` (physical `.shotlink` file, if any)
- `string Name`
- `DbContextOptions<ProductionContext>` scoped to that project's store (see 2.5)
- `bool IsDirty` / pending-op tracking
- `bool IsUnsaved` (new, not yet saved to a path)

### 2.3 Startup behavior (initial decision needed)

Two viable options; see **Decision D (startup)** in `decisions.md`:

- **Option A (recommended default):** reopen the last active project from a small, app-wide recent-project list. Leaves room for a project launcher later.
- **Option B:** start at `NoProject` and show a launcher/splash on first run.

### 2.4 Automatic persistence

- **When to persist:** after each successful mutating operation that touches the DB (create/edit/delete shot, link/unlink clip, scan), persist via a short-lived context — i.e., the **current** per-op `SaveChangesAsync` already persists. The risk is only *uncommitted work if the app crashes between the op and the next run*.
- **Recommended improvement (small):** after each successful op, ensure the context's `SaveChangesAsync` completed (it already does). No extra periodic timer needed for v1.
- **Do NOT** add auto-backup, undo stacks, or version history here. Those are explicitly separate (see 2.6).

### 2.5 Persistence error reporting

- Wrap each op; on failure, log via existing `ILogger` and surface a user-facing message via `ShowTransientStatus`.
- Never let a failed op abort the scan or throw to the UI dispatcher unhandled.

---

## 3. Separation of Project vs App-Wide State

| Belongs in a **project** | Belongs **app-wide** (outside the project file) |
| --- | --- |
| Shots, notes, status, minimum-clip settings | User preferences / app settings |
| FileEntry records (paths + extracted metadata) | Recent-project history |
| Shot→Clip relationships, order, notes | Last-active-project pointer |
| Project-specific config, future take data | (future) backups, crash recovery |

**Design rule:** the `.shotlink` file contains **only** the project's relational data (the equivalent of `Shots`, `FileEntries`, `ShotClips`). App-wide state lives in a small app-wide store (e.g., `%APPDATA%/Shotlink/appsettings.json` or a separate app DB), **not** inside the project file.

---

## 4. File Format & Isolation

### 4.1 The `.shotlink` file

Recommended default: a `.shotlink` file that is **a SQLite database at rest** plus a small **manifest** describing the project. Two concrete shapes (see **Decision C** in `decisions.md`):

- **Option A (recommended default):** a single `.shotlink` file that is itself the SQLite database, with an embedded manifest table (`ShotlinkProjectManifest`) holding `ProjectId`, `Name`, `FormatVersion`, `CreatedUtc`, `SourcePathHint`. Simplest, one file, portable.
- **Option B:** a folder containing `project.db` + `manifest.json`. More room for sidecar assets; more moving parts.

**Do not** embed video content. Store paths + metadata only (already the case).

### 4.2 Path strategy — absolute vs relative

- **Store absolute paths** (current behavior via `Path.GetFullPath`) — matches existing `FileEntry.FilePath` identity and `FileScannerService` matching. Do **not** change this.
- **Also store a project-relative "original path"** (relative to the project's home directory) so projects remain portable when copied to another directory/computer. Provide a migration/resolution step when a clip is missing/moved; the UI reports missing media and lets the user re-point. See `project-model.md`.
- Handle moved/renamed/missing files, removable/network drives, and projects moved elsewhere as **runtime conditions** (report + re-point), not by rewriting stored paths.

### 4.3 Project-format versioning

- Embed `FormatVersion` in the manifest. On open, validate it; reject incompatible versions with a clear message. Leaves room for future schema evolution.

---

## 5. SQLite Correctness (verified external facts)

### 5.1 Journal mode & durability

- **EF Core's `Microsoft.EntityFrameworkCore.Sqlite` sets WAL mode by default** (confirmed: EF Core issue #36513 contributor response). WAL is **persistent** across reopen.
- With `synchronous=FULL` (SQLite default) in WAL mode, commits are durable across app crashes; cross-power-loss durability depends on `synchronous`.
- The current `UseSqlite($"Data Source={dbPath}")` string sets **no** `PRAGMA` keywords, so it relies on EF Core's default (WAL). This is **material for Save As** (see 5.2).

### 5.2 Save As copy safety (critical)

**A plain file copy is NOT safe** when the database is open in WAL mode, because:

- WAL mode keeps a separate `-wal` file and a `-shm` file. A copy of only the main `.db`/`.shotlink` file can miss the latest committed frames that are still in the `-wal` file → a **corrupt/incomplete copy**.
- External sources (SQLite blog, HN discussion of the SQLite docs) confirm: a copy is only safe if (a) no transaction is in progress, or (b) the WAL is fully checkpointed and the `-wal`/`-shm` are included/removed consistently.

**Safe strategies (in priority order):**

1. **SQLite Online Backup API** (`sqlite3_backup`) / `VACUUM INTO` — the officially recommended, race-free way to produce a coherent copy. Prefer this for Save As.
2. **Checkpoint then copy all three files** (`-db`, `-wal`, `-shm`) together while holding a read lock, OR checkpoint to zero and remove `-wal`/`-shm` before copying only the main file.
3. **Copy while fully closed** — open a throwaway context, run a checkpoint, close, then copy the main file only.

**Recommendation:** implement Save As via the Backup API (`VACUUM INTO` or `sqlite3_backup`) on a fresh target file. This avoids the whole `-wal`/`-shm` problem and is race-free. See `implementation.md` for the phase.

> NOTE TO IMPLEMENTER: verify the exact EF Core SQLite API surface available in EF Core 9 (e.g., `context.Database.ExecuteSqlRaw("VACUUM INTO ...")` or the backup API via the underlying connection) before coding. Do not assume a specific method exists.

### 5.3 `EnsureCreated` vs migrations

- `EnsureCreated()` **bypasses migrations** and creates schema directly; it **cannot** be combined with later `Migrate()`. If the project format requires a schema change, migrations (or a one-time conversion) are needed. Do **not** silently switch to migrations without a plan for existing DBs — see `decisions.md` **Decision (migration)**.

---

## 6. Save As & Isolation

- **Save As = create an independent copy**, not a rename. After Save As, the app works in the new project; the original is unchanged.
- **Implementation:** produce a new `.shotlink` (new file, new `ProjectId`) via the Backup API (5.2), then switch the active session to it.
- **Ownership & lifetime:** the new session owns a new scoped `DbContextOptions<ProductionContext>`; the old session's contexts are disposed before switching.
- **Failure handling:** if copy/open/switch fails, keep the previous project active, report the error, and leave the original untouched.
- **Command/UI state:** disable project commands during the operation; restore state on success or failure; never leave the UI mid-switch with no active project.
- **Data leakage:** switching projects must not carry in-memory `Shots`/`ScannedFiles` between sessions — each session loads its own data.

---

## 7. Existing Data Migration — Deferred (D5)

- **Scope now:** no first-run conversion wizard. The app opens new `.shotlink` projects and does **not** import the old `%APPDATA%/Shotlink/shotlink.db`. The user has already deleted that DB; there are no production users to preserve yet.
- **Preserve the existing DB principle (for later):** when on-demand migration is added, never delete/reset/overwrite it; treat it as read-only input; keep it in place after import (optionally archive/rename after user confirms).
- **Migration = import existing rows into a new project**, not a silent rewrite of the existing file (future work, per D5 deferred). Options for that future wizard:
  - First-run conversion wizard that creates a new project and copies `Shots`/`FileEntries`/`ShotClips` from the old DB into it.
  - Or auto-create a "Default Project" containing the existing rows on first run after the change.
- **Preserve** shots, clips, relationships, metadata, and status (future wizard).
- **Prevent overwriting/deletion**: new projects get a fresh `ProjectId`; the old DB is read-only during import (future wizard).
- **Rollback on partial failure**: if import fails partway, the old DB stays intact and the user can retry (future wizard).
- **Update** affected tests/fixtures/docs when the future wizard is added.

### 7.1 Migration infrastructure (D6 — in scope now)

The migration *infrastructure* is in scope (Phase 1); the *conversion wizard* is not.

- Adopt **EF Core migrations** for project DBs created through the pipeline. The current baseline schema (`Shot`, `FileEntry`, `ShotClip`) is scaffolded as the **first** migration so new `.shotlink` files carry `__EFMigrationsHistory`; `RelativePathHint` is added as the next migration.
- `EnsureCreated()` is used **only** for brand-new DBs created outside the pipeline and for the test `TestDatabase` helper.
- Because each project is its own SQLite file, `Migrate()` runs on open (per-DB) — not on a shared context. This is what makes a `.shotlink` file migrateable in the future without data loss.

---

## 8. Risks & Mitigations (summary — see `implementation.md` for the full table)

- **Data loss / DB consistency** → Backup API for Save As; never copy-and-overwrite an open DB.
- **WAL/journal** → verify actual mode; use Backup API or full three-file handling.
- **Connection lifetime** → keep short-lived contexts; no sharing across ops/tasks.
- **Paths** → keep absolute identity; add relative hint for portability; report missing media.
- **Migrations** → decide migration strategy before schema changes; never force `EnsureCreated` onto an existing DB.
- **UI state during switch** → keep old project loadable until new loads; disable project commands mid-op.
- **Compiled bindings** → every new `x:DataType` must be correct or the build fails.
