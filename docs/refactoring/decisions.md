# Shotlink — Decision Log

**Status:** Finalized (Stage 2). D1–D8 were collected in the Stage 1 audit report and answered by the user. Follow-on decisions are logged as they arise during implementation.

## Approved decisions (Stage 1, D1–D8)

| # | Decision | Options presented | **Chosen** | Rationale / effect on plan |
|---|----------|-------------------|------------|----------------------------|
| **D1** | Remove dead placeholder types now? | A) delete all three files + `Models` folder, remove `RefreshShotAsync`; B) keep as-is; C) quarantine | **A** | Phase 1 deletes [Models/Shot.cs](../../src/Shotlink.Core/Models/Shot.cs), [Models/ShotList.cs](../../src/Shotlink.Core/Models/ShotList.cs), [Services/IShotListService.cs](../../src/Shotlink.Core/Services/IShotListService.cs), the empty `Models` folder, and [RefreshShotAsync](../../src/Shotlink.Core/ViewModels/ShotListViewModel.cs:334) + its test. |
| **D2** | Roadmap: file-based shot lists + EDL export in next few sprints? (README states EDL export as unimplemented vision) | A) yes → stub impl phase, keep interface; B) no/indefinite → pair with D1=A; C) unknown → pair with D1=C | **B** | No stub implementation phase added. The dead `IShotListService` and placeholder models are deleted (paired with D1=A), not kept for future use. If the roadmap changes, re-open this decision before reintroducing the interface. |
| **D3** | Schema strategy for the `FilePath` index / future schema needs? | A) skip index this cycle; B) add index now (new-DBs only + documented one-time upgrade step); C) introduce EF migrations pipeline now | **A** | No schema change anywhere in this plan. The batched scan (Phase 3) removes the N+1 without an index. Existing databases remain compatible under `EnsureCreatedAsync()`. Any future index/migration requires a new decision — see follow-on template below and note that `EnsureCreatedAsync()` does **not** update existing DB schemas when the model changes. |
| **D4** | FFprobe parallelism in scan? | A) keep sequential (recommended default); B) bounded-parallel 2–4 workers with single-batch persistence; C) defer to follow-up after Phase 3 baseline | **A** | Sequential ffprobe retained. H-02 (bounded-parallel UX benefit on large folders) remains a deferred follow-up that must clear its benchmark bar (meaningful wall-clock reduction without unacceptable CPU spike or output corruption) before adoption. |
| **D5** | Scan cancellation UI? | A) add Cancel button + thread token through VM; B) service-level token only, no UI button; C) out of scope | **A** | Phase 4 adds an `IsScanning` re-entry guard, a `CancellationTokenSource` plumbed through `FolderBrowserViewModel.ScanFolderAsync` into `FileScannerService`, and a Cancel button in the file list pane. Also adds a load re-entry guard on `LoadShotsAsync`. |
| **D6** | File move/rename handling (F-06 — stale FileEntry rows)? | A) out of scope this cycle, track as future feature; B) include detection + update-in-place during rescan; C) add orphan-file cleanup UI | **A** | F-06 is documented in [current-state.md](./current-state.md) and the out-of-scope list. No move/rename detection or orphan cleanup this cycle. If adopted later, it interacts with FileEntry identity rules (Guid preserved by normalized absolute path) and may need a schema/data-backup decision — re-open as a new follow-on decision. |
| **D7** | Root leftover artifacts (`build_final.txt`, `build_output.txt`, `final_build.txt`, `test_output.txt`, `tmp_*.txt`)? | A) delete now (if throwaway); B) leave; C) `.gitignore` only | **A** | Phase 5 removes them after confirming none are referenced by build config or docs. |
| **D8** | Planning-document set? | A) full 6-file incl. `progress.md`; B) recommended 5-file (progress table inside implementation-plan.md); C) minimal 3-file | **B** | This directory contains exactly the 5 files: README, current-state, target-architecture, implementation-plan (with embedded progress table), decisions. No separate `progress.md`. |

## Follow-on decision template

Use this for any decision that arises during or after implementation. Each must be numbered sequentially from D9 onward and recorded here before the work begins.

```
| #  | Decision (one sentence)                                   | Options (A/B/C…) with trade-offs | Chosen | Rationale / effect on plan | Date |
|----|-----------------------------------------------------------|----------------------------------|--------|----------------------------|------|
| D9 | <e.g., Add FilePath index now that scan is batched?>      | A) … B) … C) …                   |        |                            |      |
```

### Candidates already identified (not yet decided)

1. **`FilePath` index revisit (relates to D3=A):** If the F-02 baseline shows rescan time still unacceptable at your typical library sizes, re-open D3 with a concrete measured number. Note: adding an index is a schema change — under `EnsureCreatedAsync()` it only applies to newly created databases; existing databases need a documented one-time upgrade step or migration pipeline decision.
2. **FFprobe parallelism revisit (relates to D4=A):** Only if the Phase 3 baseline shows ffprobe wall-clock dominating scan time on your typical folder sizes, AND a bounded-parallel benchmark clears the H-02 bar (wall-clock reduction without unacceptable CPU spike / output corruption).
3. **File move/rename handling (relates to D6=A):** Only if stale-row accumulation becomes an observed problem in real use.
4. **Non-blocking startup DB init:** The `GetAwaiter().GetResult()` blocking call in [App.axaml.cs](../../src/Shotlink.Desktop/App.axaml.cs:32) is left as-is; converting to awaited, non-blocking init (or moving init out of framework-init entirely) is a separate decision if desired.

## Constraints carried from the audit (do not violate)

- Core must not reference Avalonia; dependency flows only Desktop → Core.
- Short-lived `ProductionContext` per operation; no shared contexts across unrelated operations or concurrent tasks.
- FileEntry identity = stable Guid matched by normalized absolute path (`Path.GetFullPath`); paths locate/match, never replace IDs.
- ShotStatus always derived by [ShotStatusCalculator.Calculate](../../src/Shotlink.Core/Entities/ShotStatusCalculator.cs:17); never assigned manually except during seeding.
- Delete behavior: Shot → ShotClip Cascade; FileEntry → ShotClip Restrict.
- No new frameworks/packages/abstractions introduced "just because popular"; no dependency version changes merely for a clean build.
