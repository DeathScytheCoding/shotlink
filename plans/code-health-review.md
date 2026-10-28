# Code Health Review — Issues & Optimizations

> Read-only analysis. Nothing implemented. This is a findings list plus a decisions list for the user to approve before any work is scoped.

## Scope

Comb through the current Shotlink codebase for things that could become a **future problem** or that could be **easily optimized in a refactor**. Prioritized: confirmed bugs → correctness risks → code smells → performance → architecture.

Each item lists: **What**, **Where**, **Why it matters**, **Suggested fix** (proposed, not committed).

---

## A. Confirmed bugs / correctness risks

### A1. `CloseAsync()` wipes ALL recent history
- **Where:** [`ProjectService.CloseAsync()`](src/Shotlink.Core/Projects/ProjectService.cs:185)
- **What:** Closing the *active* project calls `_recentStore.ClearAsync()`, deleting the entire recent-projects list, not just the closed project.
- **Why it matters:** The user loses their whole recent-projects history with one Close. This is a data-losing UX regression, not a no-op.
- **Suggested fix:** Remove the `ClearAsync()` call, or replace it with `_recentStore.RemoveAsync(_activeProject.ProjectId)` if the intent was to drop the closed project. Decide intended behavior.

### A2. `FileEntry.IsMissing()` can NullReferenceException
- **Where:** [`FileEntry.IsMissing()`](src/Shotlink.Core/Entities/FileEntry.cs:83)
- **What:** When `RelativePathHint` is set, it runs `Path.Combine(projectRoot!, RelativePathHint!)`. If `projectRoot` is `null` (possible when no project is open / unsaved), the `!` suppresses the warning but `Path.Combine(null, ...)` throws `NullReferenceException`.
- **Why it matters:** Relink/missing-media checks can throw instead of reporting "missing".
- **Suggested fix:** Guard for a null/empty `projectRoot` (treat as no relative hint → fall back to `FilePath`).

### A3. `LoadShotsAsync` rethrows a hand-built exception
- **Where:** [`ShotListViewModel.LoadShotsAsync()`](src/Shotlink.Core/ViewModels/ShotListViewModel.cs:164)
- **What:** `throw new System.Exception("LoadShotsAsync threw: " + ex, ex);` — a generic, non-specific exception type that masks the real failure and is an anti-pattern.
- **Why it matters:** Hard to catch/inspect; `System.Exception` is not meant to be thrown.
- **Suggested fix:** Rethrow the original (`throw ex;`) or rethrow with `throw;`, or surface via the transient-status / `IProjectResult` channel. Decide how deeply the caller wants the error.

### A4. `LoadShotsAsync` uses tracked queries for a read-only load
- **Where:** [`ShotListViewModel.LoadShotsAsync()`](src/Shotlink.Core/ViewModels/ShotListViewModel.cs:119)
- **What:** `context.Shots.Include(...).ToListAsync()` tracks entities that are then only read to build view models. The self-heal persists drift via `SaveChangesAsync`.
- **Why it matters:** Unneeded change-tracking overhead on every load; the manager never updates these entities.
- **Suggested fix:** Use `AsNoTracking()` on the read query (the self-heal needs tracked writes — keep tracking there, or snapshot+re-apply). Confirm the self-heal still works with the chosen approach.

---

## B. Incomplete / dead / dormant code

### B1. `MediaFolderHint` is written but never read
- **Where:** [`ShotlinkProjectManifest.MediaFolderHint`](src/Shotlink.Core/Entities/ShotlinkProjectManifest.cs:67); written in [`ProjectExporter.StampManifest()`](src/Shotlink.Core/Projects/ProjectExporter.cs:172) (and preserved at line 161); column added in migration `004_ShotlinkProjectManifest_MediaFolderHint`.
- **What:** The field is persisted and carried across Save-As, but `PathResolver` and `FileEntry.IsMissing` never consult it — resolution is purely `projectRoot`-relative or absolute.
- **Why it matters:** Either a half-implemented feature (media-folder-outside-project re-pointing declared but not wired) or dead schema. Affects maintainability and schema clarity.
- **Suggested fix:** Two paths — (a) implement the intended re-pointing behavior against `MediaFolderHint`, or (b) remove the column + migration + property if the feature was abandoned. Decide which.

### B2. `DatabaseService.InitializeAsync()` still seeds a "Default Project"
- **Where:** [`DatabaseService.InitializeAsync()` (overload)](src/Shotlink.Core/Database/DatabaseService.cs:39) → seeds a `Shot` named "Default Project".
- **What:** Startup no longer calls this method (per D15 — launcher is the first screen, no auto DB/seed). The public `InitializeAsync()` and its seeding core are now dormant.
- **Why it matters:** Dead code that can confuse a future dev into re-enabling a "Default Project" that contradicts the current launcher model.
- **Suggested fix:** Remove the dormant seeding method (and the public overload that calls it), or leave it clearly marked. Decide.

### B3. `ProjectService.MarkDirty(Guid)` — declared but never called in `src`
- **Where:** [`ProjectService.MarkDirty(Guid projectId)`](src/Shotlink.Core/Projects/ProjectService.cs:312) and its interface declaration [`IProjectService.MarkDirty(Guid)`](src/Shotlink.Core/Projects/IProjectService.cs:96).
- **What:** The zero-arg `MarkDirty()` is used (5 call sites in `ShotListViewModel`); the `Guid`-overload is declared in the interface but has no call site in `src`.
- **Why it matters:** Dead interface method; a maintenance surface that implies a usage that doesn't exist.
- **Suggested fix:** Confirm nothing external (tests, future code) needs it; if not, remove both. Verify tests don't rely on it.

### B4. (Verified — NOT dead) `ShotItemViewModel.UnlinkClipAsync`
- **Where:** [`ShotItemViewModel.UnlinkClipAsync()`](src/Shotlink.Core/ViewModels/ShotItemViewModel.cs:108), called from [`MainWindow.axaml.cs:180`](src/Shotlink.Desktop/MainWindow.axaml.cs:180).
- **Note:** Flagged for review but confirmed actively used; do **not** remove.

---

## C. Code smells / maintainability

### C1. `StampManifest` re-points `FileEntry` hints via an O(n·m) filesystem walk
- **Where:** [`ProjectExporter.StampManifest()`](src/Shotlink.Core/Projects/ProjectExporter.cs:186) → [`FindInRoot()`](src/Shotlink.Core/Projects/ProjectExporter.cs:226)
- **What:** For each of `n` file entries that escaped the new root, `FindInRoot` does a full recursive directory walk of `m` nodes to find one by filename. On a large media library with many missing/moved files this is O(n·m) directory scans.
- **Why it matters:** Save-As on a project with many moved files can be slow.
- **Suggested fix:** Precompute a name→path map once (`Dictionary<string, string>` by filename), then O(1) lookups. Low risk.

### C2. Entities used directly as UI binding sources
- **Where:** `ShotItemViewModel` wraps a `Shot` (good), but `Shot.Clips` and `FileEntry.Clips` collections are materialized by EF and used in the same context as UI reads.
- **What:** EF-managed graphs flow into view-model construction; the parent `ShotListViewModel` is the sole DB owner but `ShotItemViewModel` holds a detached `Shot` with a lazy-loaded `Clips`.
- **Why it matters:** Potential for accessing a disposed context's navigation properties, or confusion between entity lifetime and view-model lifetime.
- **Suggested fix:** Consider lightweight DTOs/records for the load path so entities never cross into the UI. Larger refactor; low urgency.

### C3. `FileScannerService` ffprobe calls are sequential per file
- **Where:** [`FileScannerService.ProcessFileAsync()`](src/Shotlink.Core/ViewModels/FileScannerService.cs:230) → `GetMediaMetadataAsync`
- **What:** Each file's ffprobe runs sequentially (though off the UI thread via `Task.Run`).
- **Why it matters:** Large scans scale linearly with file count; ffprobe latency (up to 30s/file) dominates.
- **Suggested fix:** Parallelize with a bounded degree of parallelism (concurrency-limited). Adds cancellation/thread-safety considerations — evaluate before doing.

---

## D. Decisions for the user

Please decide which of these to action. Approving the list lets me finalize a concrete, implementable plan.

1. **A1 — CloseAsync recent history:** Fix? If so, should Close remove *only* the closed project from history, or leave history untouched?
2. **A2 — IsMissing NRE:** Fix the null guard? (I'd recommend yes — low risk.)
3. **A3 — LoadShotsAsync exception:** Rethrow the original / surface via status, instead of a generic `System.Exception`?
4. **A4 — LoadShotsAsync AsNoTracking:** Adopt for the read query while preserving the self-heal write?
5. **B1 — MediaFolderHint:** Implement the intended re-pointing feature, or remove the column/migration/property entirely?
6. **B2 — Dormant DatabaseService seeding:** Remove the dead `InitializeAsync` seeding + public overload?
7. **B3 — MarkDirty(Guid):** Remove the unused interface method + implementation (after confirming tests don't need it)?
8. **C1 — StampManifest FindInRoot:** Optimize to a single name→path map?
9. **C2 — Entity-as-UI-source:** Defer (low urgency) or scope a DTO refactor?
10. **C3 — Parallelize ffprobe:** Defer or proceed with a bounded-parallelism design?

> Recommended minimal first pass: **A1, A2, A3, B3** (correctness + dead-code cleanup, all low risk), then **C1** (performance), then decide on **B1** (feature vs. removal).
