# Code Health — Actionable Plan

> Finalized from the code-health review (`plans/code-health-review.md`) after the user approved the decisions on 2026-10-28.
> Nothing implemented yet. This doc is the implementation brief for a coding agent.

## Decisions made by the user

| Item | Decision |
|------|----------|
| **A1** Recent project history on Close | Preserve ALL recent history; keep the closed project in the list for later reopening. |
| **A2** Null project root in `IsMissing` | Guard against null/empty root; treat as unresolved/missing. Fix now. |
| **A3** Load error handling | Preserve the original exception, log it, report a readable error in the UI. Fix now. |
| **A4** EF Core tracking | Use `AsNoTracking()` on the read-only load while preserving the self-heal write. Verify the repair still persists. |
| **B1** `MediaFolderHint` | Defer. Investigate relocation behavior before implementing or removing; will be revisited later. (See `docs/deferred-work.md`.) |
| **B2** Database seeding | Remove the obsolete "Default Project" seeding after checking callers and tests; retain initialization + migrations. |
| **B3** `MarkDirty(Guid)` | Remove the unused overload after checking references, interfaces, and tests. |
| **C1** `FindInRoot` perf | Defer. (See `docs/deferred-work.md`.) |
| **C2** DTO refactor | Defer the broad refactor; fix concrete entity/UI lifetime issues individually. |
| **C3** Parallel ffprobe | Defer until profiling. |

---

## Phase 1 — Correctness fixes (A1, A2, A3, A4)

Low risk, no schema/interface changes. Run the build + full test suite after this phase.

### 1A. `ProjectService.CloseAsync()` — stop wiping recent history
- **File:** [`src/Shotlink.Core/Projects/ProjectService.cs`](src/Shotlink.Core/Projects/ProjectService.cs) `CloseAsync()` (line ~185–191).
- **Change:** Remove the `_recentStore.ClearAsync()` call. Closing a project must not touch the recent-projects list; the closed project already remains as the last recent entry.
- **Verify:** No test asserts Close clears history (confirm). If one exists, update it. Rebuild + test.

### 1B. `FileEntry.IsMissing()` — guard null project root
- **File:** [`src/Shotlink.Core/Entities/FileEntry.cs`](src/Shotlink.Core/Entities/FileEntry.cs) `IsMissing()` (line ~83–89).
- **Change:** When `RelativePathHint` is set but `projectRoot` is null/empty, return `true` (missing/unresolved) instead of calling `Path.Combine(null, ...)`. A null root means the path cannot be resolved → treat as missing.
- **Verify:** Add a unit test for `IsMissing(null)` with a relative hint present → expected `true`. Confirm existing `IsMissing` tests still pass.

### 1C. `ShotListViewModel.LoadShotsAsync()` — preserve exception, log, surface readable error
- **File:** [`src/Shotlink.Core/ViewModels/ShotListViewModel.cs`](src/Shotlink.Core/ViewModels/ShotListViewModel.cs) catch block (line ~161–165).
- **Change:** Replace `throw new System.Exception("LoadShotsAsync threw: " + ex, ex);` with:
  - Keep `_logger.LogError(ex, "Failed to load shots from the database.");` (diagnostic detail retained).
  - Add a UI-facing message via the existing transient-status channel: `RaiseStatus($"Failed to load shots: {ex.Message}", StatusBarSeverity.Error);`
  - Do **not** rethrow (the caller is `Task.WhenAll` in `MainWindowViewModel.SetProjectSessionAsync`; a throw there can abort project switch and crash the UI). If the surrounding `SetProjectSessionAsync` needs to know load failed, surface via a result/flag rather than an exception — confirm the caller contract before choosing.
- **Rationale:** `RaiseStatus(msg, StatusBarSeverity.Error)` already exists (`BaseViewModel.RaiseStatus(string, StatusBarSeverity)`) and is funneled through `MainWindowViewModel` with a held-longer error window.
- **Verify:** Build + test. Consider an integration-style test that a DB load failure raises an error-status rather than throwing.

### 1D. `ShotListViewModel.LoadShotsAsync()` — read with `AsNoTracking()`
- **File:** [`src/Shotlink.Core/ViewModels/ShotListViewModel.cs`](src/Shotlink.Core/ViewModels/ShotListViewModel.cs) query (line ~119–122).
- **Change:** Add `AsNoTracking()` to the read query that materializes shots for display.
- **Preserve the self-heal:** the status self-heal (lines ~130–143) mutates `shot.Status` and calls `SaveChangesAsync()`. `AsNoTracking` on the read means those entities are **not** tracked, so the current `SaveChangesAsync()` would persist **nothing**. To keep repair working:
  - Option A (preferred, minimal): keep the self-heal working by tracking only for the repair pass — e.g., after computing drift with the untracked query, reload the drifted shots tracked, or run the self-heal as a separate tracked query.
  - Option B: use a tracked query for the self-heal decision but apply `AsNoTracking` semantics by only calling `SaveChangesAsync()` when drift exists (already the case), accepting the tracking cost.
  - **Decision required:** Confirm which approach the user prefers. The requirement is "reads read-only with `AsNoTracking`, self-healing writes still persist." Recommend Option A (a small tracked reload of only the drifted shots) or a dedicated tracked self-heal query, and verify with a test that drift is actually persisted under the new approach.
- **Verify:** Add/confirm a test that a drifted status IS recomputed and persisted after this change (the current test `PersistenceAcrossRestartTests` + any status drift coverage).

> Note: `AsNoTracking()` is already used elsewhere (`FileScannerService.LoadFilesAsync`, `ProjectExporter`), so this is consistent with the codebase.

---

## Phase 2 — Dead-code cleanup (B2, B3)

These change public/internal surface and **touch tests**. Do after Phase 1 passes.

### 2A. Remove obsolete "Default Project" seeding (B2)
- **Files:**
  - [`src/Shotlink.Core/Database/DatabaseService.cs`](src/Shotlink.Core/Database/DatabaseService.cs) — remove the seeding block inside `InitializeAsync(DbContextOptions)` (lines ~59–69) and, if appropriate, the public `InitializeAsync()` overload (line ~39) that only exists to seed.
  - Keep: `GetDatabasePath()`, `CreateDbContextOptions()`, and the `MigrateAsync()` call (schema initialization + migration history must remain).
- **Check callers:** `DatabaseService.InitializeAsync()` is only referenced by itself and by `tests/Shotlink.Tests/DatabaseServiceTests.cs` (the seeding test). No production call site (startup no longer calls it per D15).
- **Update tests:** `tests/Shotlink.Tests/DatabaseServiceTests.InitializeAsync_CreatesSchemaAndSeedsDefaultProject` asserts a seeded "Default Project" shot. This test **must be updated/removed** since seeding is being removed.
  - If `InitializeAsync(DbContextOptions)` is kept (just without seeding), rewrite the test to assert schema is created via `Migrate()` (no default shot).
  - If the public overload is removed, delete the test that calls it.
- **Verify:** `dotnet build Shotlink.slnx` clean; `dotnet test` green.

### 2B. Remove unused `MarkDirty(Guid)` overload (B3)
- **Files:**
  - [`src/Shotlink.Core/Projects/ProjectService.cs`](src/Shotlink.Core/Projects/ProjectService.cs) — remove `MarkDirty(Guid projectId)` (line ~312–321).
  - [`src/Shotlink.Core/Projects/IProjectService.cs`](src/Shotlink.Core/Projects/IProjectService.cs) — remove `void MarkDirty(Guid projectId);` (line ~96).
  - Keep the zero-arg `MarkDirty()` (used at 5 call sites in `ShotListViewModel`).
- **Check callers:** The `Guid` overload has **no call site in `src`**. It is referenced by:
  - `tests/Shotlink.Tests/ProjectServiceTests.MarkDirty_TogglesDirtyFlagOnActiveProject` (line ~311: `svc.MarkDirty(session.ProjectId);`) — this test **must be updated/removed** (it exercises the `Guid` overload).
- **Update tests:** Either delete that test or rewrite it to assert the zero-arg overload. Confirm no other test depends on the `Guid` overload.
- **Verify:** `dotnet build Shotlink.slnx` clean; `dotnet test` green.

---

## Order of operations

1. Phase 1 (A1–A4) → build + full test suite.
2. Phase 2 (B2, B3) → build + full test suite.
3. Deferred items (B1, C1, C2, C3) are captured in `docs/deferred-work.md`; do not action now.

## Acceptance criteria
- Closing a project leaves the recent-projects list intact (closed project remains reopenable).
- `FileEntry.IsMissing(null)` with a relative hint returns `true` (no exception).
- A shot-load failure logs the exception and raises an error-status; it does not crash the UI.
- Reads use `AsNoTracking()`; self-heal drift is still persisted (per the chosen approach).
- No "Default Project" seeding remains; no `MarkDirty(Guid)` overload remains.
- Full suite green; no new warnings introduced.
