# Outstanding Decisions

> Phase: Planning only. No source, config, DB, or tests are modified.
> See `running-context.md` for a live working note and doc index.
> Every decision below has a recommended default, alternatives, and trade-offs.

---

## D1 — Scope: fix persistence bug now, or fold into project architecture?

**Context:** The "data not retained across restarts" bug is high priority. It may be a startup-load wiring gap (likely) rather than true storage loss.

- **A (recommended):** Fix it as a **preliminary change** (Phase 0) before the project architecture, so the app is usable immediately.
- **B:** Fix it as part of the new project architecture (later phases), instead of a separate Phase 0.

**Trade-off:** A gives a fast, low-risk win and de-risks whether storage is the real cause. B bundles risk and delays the fix. **Recommend A.**

---

## D2 — What is the actual persistence failure? (diagnosis first)

**Context:** Cannot distinguish "data never loaded (startup-load gap)" from "true storage loss."

- **A (recommended):** Run the Phase 0 regression test (seed → dispose → new context on same file → assert) to determine the real cause before choosing a fix.
- **B:** Assume it's the startup-load gap and fix directly.

**Trade-off:** A avoids changing the wrong thing and avoids risky storage changes if storage is fine. **Recommend A.**

---

## D3 — Startup behavior: reopen last project or show a launcher?

**Status: DECIDED — B (revised).**

**Context:** The app now opens to a blank (unsaved) project every run; it never auto-opens the last project. New projects default to a `Projects` folder under `%APPDATA%/Shotlink/`, which also serves as the default save location.

- **A (recommended):** Reopen the last active project from a small app-wide recent/last store; keep a launcher available for first run / `NoProject`.
- **B:** Always start at a launcher (`NoProject`), no auto-reopen.

**Trade-off:** A is convenient but conflicts with the desired "start blank" behavior. B is simpler and matches the intent. **Recommend B.**

---

## D4 — Project file format: single `.shotlink` file vs project folder?

**Context:** "Each Shotlink project should be an independent SQLite-backed project file, potentially using the `.shotlink` extension."

- **A (recommended):** Single `.shotlink` file = SQLite DB + embedded manifest table. Simplest, portable, one file.
- **B:** Project folder containing `project.db` + `manifest.json`. More room for sidecar assets.

**Trade-off:** A is simplest and matches "a project file." B adds moving parts for little current benefit. **Recommend A.**

---

## D5 — Migration strategy for old project data?

**Status: DECIDED — deferred / on-demand.**

**Context:** The user will delete the existing `%APPDATA%/Shotlink/shotlink.db`; the app has no production users, so converting old data is not needed now.

- **A (chosen):** **No first-run conversion wizard.** The app opens new `.shotlink` projects and does not import the old DB. Add an on-demand **"Migrate project file…"** command later (per individual `.shotlink` file) only when old data actually needs migrating.

**Trade-off:** Removes dead code and a wizard for a scenario that doesn't exist yet. Migration is re-added on-demand if/when old data must be preserved. This is a deliberate scope reduction, not an oversight.

---

## D6 — Migration vs `EnsureCreated`: adopt migrations for project DBs?

**Status: DECIDED — A.**

**Context:** `EnsureCreated()` bypasses migrations and cannot be combined with `Migrate()` later. The project format adds a manifest + `FileEntry.RelativePathHint` (schema change). Each project is its own SQLite file (D4=A), so migrations run against each open project's DB, not a shared context.

- **A (chosen):** Adopt **EF Core migrations** for project DBs created through the pipeline. The current baseline schema (`Shot`, `FileEntry`, `ShotClip`) is scaffolded as the first migration so new `.shotlink` files carry migration history; `RelativePathHint` is added as the next migration. Keep `EnsureCreated()` **only** for brand-new DBs created outside the pipeline and for tests.

**Trade-off:** Migrations give a durable, auditable schema history and safe evolution. Because each project is a separate DB, `Migrate()` runs on open (per-DB), not on a shared context. This is what makes a `.shotlink` file migrateable in the future without data loss.

**Baseline migration detail (user-approved):** Scaffold `Migrations/` from the current model as the baseline migration; add `RelativePathHint` as the next migration. The old `%APPDATA%/Shotlink/shotlink.db` (deleted by the user) is not converted; D5 defers on-demand migration of individual files.

---

## D7 — Menu shape: include a top-level **Project** menu?

**Status: DECIDED — B.**

**Context:** Starting categories are File/Edit/View/Help. A Project menu groups project-centric commands that don't fit File cleanly.

- **B (chosen):** Keep only File/Edit/View/Help; place project commands (New, Open, Open Recent, Save, Save As, Close Project) under **File**.

**Trade-off:** Fewer top-level menus. Project commands live under File, so the project bar VM still groups them logically even though the menu tree is flat.

---

## D8 — Edit menu: include Undo/Redo and/or Copy/Paste/Cut?

**Context:** The current architecture has no undo subsystem; Copy/Paste/Cut have no clear meaning for the shot/clip model.

- **A (recommended):** Omit Undo/Redo and Copy/Paste/Cut for v1; mark Undo/Redo as a future enhancement. Include Delete/Remove (with confirm) and Select All.
- **B:** Add a minimal Undo/Redo now.

**Trade-off:** A avoids a substantial, separate architecture and partial/placeholder features. B adds scope and risk. **Recommend A.**

---

## D9 — Help menu: which links?

**Context:** Do not invent URLs or claim documentation exists.

- **A (recommended):** About + Version only.
- **B:** About + Version + a Documentation link to a **verified** resource (e.g., Avalonia docs) after the user confirms the URL.

**Trade-off:** A is safe and complete enough. B is more useful only if a real, verified link exists. **Recommend A**, then B if the user supplies a URL.

---

## D10 — Persistence: automatic persistence scope (v1)?

**Context:** "Automatic persistence must not be confused with automatic backup, undo, or version history."

- **A (recommended):** Persist on each successful mutating op (current per-op `SaveChangesAsync` already does this). No periodic timer for v1.
- **B:** Add a periodic auto-save timer as well.

**Trade-off:** A is simple and correct; each op is already committed. B adds complexity with little benefit (crash recovery is separate). **Recommend A.**

---

## D11 — Scan gating with no project open: allow scanning before a project is open?

**Context:** The media scan currently adds `FileEntry` rows to the DB. With projects, rows must belong to a project.

- **A (recommended):** Require a project open before scanning (disable scan / show "open a project first").
- **B:** Allow scanning into a "scratch"/default project until the user creates a real one.

**Trade-off:** A enforces the project model cleanly. B is more convenient but muddies ownership. **Recommend A**.

---

## D12 — Journal mode for project DBs: keep EF Core default (WAL) or set explicitly?

**Context:** EF Core's Sqlite provider defaults to WAL (persistent). Save As must handle WAL correctly regardless.

- **A (recommended):** Keep EF Core's default (WAL) and implement Save As via the Backup API (`VACUUM INTO` / backup), which sidesteps `-wal`/`-shm` issues.
- **B:** Force `journal_mode=DELETE` and copy the single file.

**Trade-off:** A is the officially recommended, race-free approach. B is simpler but less durable and copy-unsafe while open. **Recommend A**.

---

## D13 — Relative path hints: add a `RelativePathHint` column?

**Context:** Projects copied to another directory/computer should still resolve clips.

- **A (recommended):** Add a nullable `FileEntry.RelativePathHint` (relative to project home); resolve relative-hint → absolute fallback → missing/re-point.
- **B:** Keep absolute-only; report moved clips as missing with no re-point.

**Trade-off:** A improves portability with a small, additive change. B is simpler but less useful. **Recommend A**.

---

## D14 — App update warns users who need to migrate their project file?

**Context:** Each `.shotlink` project is its own SQLite file carrying EF Core migration history (D6=A). When the app updates and the schema evolves, a project created by an older app version may need to be migrated before it can open. The user wants a **modal** that warns such users rather than silently opening or failing.

- **A (recommended):** On open, detect a schema-version mismatch between the app and the project file and surface a **modal warning** with an explicit upgrade option. Do not perform the migration without an explicit user action.
- **B:** Migrate silently on open with no warning.

**Trade-off:** A is transparent and lets the user choose when to run a (potentially lossy or long) migration; it matches the "warn, don't surprise" expectation for app updates. B is smoother for well-behaved files but hides the fact that the file changed and can strand the user if a migration fails. **Recommend A**.

### Modal content (explicit)
- **Body text:** tell the user the project was created by an older version and must be upgraded before it can open, and that upgrading is irreversible in the sense that the file will no longer open in older ShotLink versions. Suggested wording:

  > "This project file is from an older version and will need to be upgraded. By doing this you will not be able to open this project file in older versions of ShotLink."
- **Two buttons only:**
  - **Upgrade** (primary): migrates the project file the user is trying to open, then proceeds to open it. This is the only action that mutates the file.
  - **Cancel**: closes the modal and does nothing — the project is left unopened and the file is left untouched.

### Notes for later phases
- Detection belongs in the open path (`ProjectService.OpenAsync` / `IProjectSession`): compare the project's stored manifest format version (or the DB's applied-migration marker) against the app's expected version and expose an `NeedsMigration` flag.
- The modal itself is Desktop-only (Phase 5/6): `ProjectBarViewModel` exposes a command/handler that the Desktop layer hosts as a modal; Core stays dialog-free.
- The **Upgrade** button maps to the on-demand per-file migration (the operation deferred in D5); **Cancel** simply abandons the open attempt. D14 covers *warning* and the choose-to-migrate UX; the actual migration command is implemented when the per-file migration path is built.
