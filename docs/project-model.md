# Project Data Model & Migration Strategy

> Architecture reference. See `current-state.md` and `running-context.md` for implementation status.
> See `running-context.md` for a live working note and doc index.
> Related: `persistence.md` (lifecycle, Save As, SQLite correctness), `decisions.md` (open choices).

---

## 1. What Belongs in a Project (current entities)

The current schema already contains a self-contained project dataset. Map each:

| Current entity | Project-scoped? | Notes |
| --- | --- | --- |
| `Shot` | **Yes** | Shots, names, notes, status, minimum-clip settings. Core project data. |
| `FileEntry` | **Yes** | Clip records + extracted media metadata (duration, dims, codec, size). |
| `ShotClip` | **Yes** | Shot→Clip relationships, order, per-clip notes. |
| `ShotStatus` | **Yes** | Derived from clip count + minimum; stored on `Shot`. |
| App settings / recent projects | **No** | App-wide; must **not** live in the `.shotlink` file. |

**Rule:** `.shotlink` = { `Shots`, `FileEntries`, `ShotClips` } (+ a manifest row). Nothing app-wide.

---

## 2. File Format (default recommendation)

**Recommended default = Option A (single `.shotlink` file = SQLite DB + manifest).**

- The `.shotlink` file **is** the SQLite database.
- Add a manifest table to carry project metadata and format version:
  - `ShotlinkProjectManifest (ProjectId TEXT KEY, Name TEXT, FormatVersion INTEGER, CreatedUtc TEXT, UpdatedUtc TEXT, SourcePathHint TEXT, RelativeRootHint TEXT)`
- Video content stays **external**: store paths + metadata only (current behavior preserved).

**Alternative = Option B (folder project).** See `decisions.md` **Decision C**; keep only if sidecar assets are needed later.

---

## 3. Path Strategy

### 3.1 Keep current identity behavior

- `FileEntry.FilePath` = normalized absolute path (`Path.GetFullPath`). **Do not change.**
- Identity matching uses the absolute path. Re-scanning updates the same `FileEntry` in place and preserves its Guid.

### 3.2 Add portability support

- **New optional column** on `FileEntry`: `RelativePathHint` (string, nullable). Stores the path relative to the project's home directory at scan time.
- On open, resolve a clip's location by:
  1. Prefer `RelativePathHint` joined to the current project home (portable across moves).
  2. Fall back to stored absolute `FilePath` (original location).
  3. If both missing/unavailable → mark the clip **missing** in the UI and offer **re-point** (browse to the new location).
- Handle removable/network drives and moved/renamed files as runtime conditions: report + re-point, never silently rewrite stored paths.

### 3.3 Why relative hints

Projects copied to another directory or computer should still resolve clips. Absolute-only storage breaks portability. Relative hints are additive and non-destructive.

---

## 4. Migration of Existing Data — Deferred (D5)

### 4.1 Preserve the existing DB

- The existing `%APPDATA%/Shotlink/shotlink.db` must be **preserved**, treated as **read-only input** during migration.
- Never delete/reset/overwrite it as a troubleshooting step.
- **Scope now:** the app does **not** convert the old DB on first run (D5 deferred). The user has already deleted it; there are no production users yet.

### 4.2 Migration approach (future, per D5 deferred — see `decisions.md`)

When on-demand migration is added, a wizard converts an individual `.shotlink` file (or the old DB) into a new project:

1. Detect existing data that predates the project format (or a `.shotlink` file at an older schema version).
2. Create a new project (default or via wizard).
3. Import `Shots`, `FileEntries`, `ShotClips` from the old store into the new project's store, preserving Guids where feasible to keep relationships valid.
4. Set the new project as active; leave the old DB in place (optionally archive/rename after user confirms).

### 4.3 Rollback & safety

- Import runs in a transaction; on failure, the new project is rolled back and the old DB stays intact — user can retry.
- New projects get fresh `ProjectId`s; the old DB is never overwritten.

### 4.4 Migration infrastructure (D6 — in scope now)

The *infrastructure* (EF Core migrations, scaffolded baseline) is in scope (Phase 1); the *conversion wizard* is not. New `.shotlink` files carry `__EFMigrationsHistory` so they can be migrated later without data loss.

### 4.5 Test/doc updates (when the wizard is added)

- Update tests that assume the old single-DB behavior (e.g., `DatabaseServiceTests`).
- Update docs.

---

## 5. Transactions, Concurrency, Locking

- Keep the **short-lived context** pattern per operation. Never share a context across ops/tasks.
- Use async EF Core APIs; keep DB work off the UI thread.
- For Save As, use the Backup API on a fresh target (see `persistence.md` §5.2).
- Report lock/busy errors to the user; do not crash.

---

## 6. Separation Boundary

- **Core** holds: project model, `IProjectSession`, project service logic, path resolution logic — all Avalonia-free.
- **Desktop** holds: project dialog (New/Open/Save-As), menu/toolbar wiring, `ShowDialog` modals, file pickers.
