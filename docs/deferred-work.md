# Deferred Work

> Things intentionally deferred from the code-health review (2026-10-28). These are future-decision or future-performance items — do not action now.

## Deferred decisions

### D-F1 — `MediaFolderHint` relocation behavior (was B1) — **user decision pending**
- **State:** Investigate before implementing or removing.
- **Where:**
  - [`ShotlinkProjectManifest.MediaFolderHint`](src/Shotlink.Core/Entities/ShotlinkProjectManifest.cs:67) — column exists.
  - Written in [`ProjectExporter.StampManifest()`](src/Shotlink.Core/Projects/ProjectExporter.cs:172) and preserved at line 161.
  - Migration `004_ShotlinkProjectManifest_MediaFolderHint` adds the column.
- **What we know:** The field is persisted and carried across Save-As, but `PathResolver` and `FileEntry.IsMissing` never consult it — resolution is purely `projectRoot`-relative or absolute. So it is currently **written but never read**.
- **To decide when revisiting:**
  1. Was `MediaFolderHint` intended to implement "media folder lives outside the project directory" re-pointing? If yes, what is the intended resolution order (hint folder first? absolute fallback?) and how does it interact with `RelativePathHint` / `RelativeRootHint`?
  2. Or was the feature abandoned, in which case removing the column + migration + property is the clean move (a schema cleanup, separate from the other code-health items).
- **Considerations before any change:**
  - Removing the column means a new migration and updating the model snapshot.
  - If implementing, confirm behavior against existing portability guarantees (D13) and the `StampManifest` re-point logic; add a regression test.
  - No callers to break — it is purely dormant.

### D-F2 — `FindInRoot()` Save-As lookup performance (was C1)
- **State:** Defer until a perf need is observed (profiling), or before shipping a large-media-scenario.
- **Where:** [`ProjectExporter.FindInRoot()`](src/Shotlink.Core/Projects/ProjectExporter.cs:226) called from [`StampManifest()`](src/Shotlink.Core/Projects/ProjectExporter.cs:186).
- **What we know:** For each of `n` file entries that escaped the new root, `FindInRoot` does a full recursive directory walk of `m` nodes to find one by filename → O(n·m) directory scans on a Save-As where many files moved.
- **Suggested fix when revisiting:** Precompute a single `Dictionary<string, string>` (filename → absolute path) by walking the new root once, then O(1) lookups. Preserve the reparse-point (symlink/junction) skip already in `FindInRoot`.
- **Verify:** A test that Save-As re-points moved files; a scale test if a benchmark exists.

### D-F3 — Entity-as-UI-source / DTO refactor (was C2)
- **State:** Defer the broad refactor; fix concrete entity/UI lifetime issues individually as they arise.
- **Where:** `ShotItemViewModel` wraps a `Shot` (good), but EF-managed `Shot.Clips` / `FileEntry.Clips` navigation collections feed into view-model construction.
- **When to act:** Only when a concrete bug surfaces (e.g., accessing a disposed context's navigation property, or an entity/lifetime confusion). Do not expand this into a maintenance pass now.

### D-F4 — Parallelize ffprobe (was C3)
- **State:** Defer until profiling shows ffprobe latency as a bottleneck.
- **Where:** [`FileScannerService.ProcessFileAsync()`](src/Shotlink.Core/Services/FileScannerService.cs:230) → `GetMediaMetadataAsync` (sequential, off UI thread).
- **Considerations when revisiting:** bounded concurrency (avoid hammering the machine / too many ffprobe processes), cancellation propagation across the scan, and per-file timeout (30s) interactions. Evaluate before implementing.

## Notes for future sessions
- The `MediaFolderHint` decision (D-F1) was explicitly deferred by the user on 2026-10-28 with a promise to reinvestigate later. Flag it prominently when the code-health work is revisited.
- The code-health **action** plan is in [`docs/code-health-plan.md`](docs/code-health-plan.md) (Phases 1–2: A1–A4 correctness, B2–B3 dead code).
