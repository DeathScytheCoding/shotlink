# Project Context

> Last updated: 2026-10-22T06:06Z
> Session: Comprehensive codebase audit & refactoring plan — **Phases 1–5 complete; plan fully done**
> Branch: `feature/create-shot-workflow`

## What's In Progress

The comprehensive Stage 1 audit of the entire codebase is done, and the user has answered all 8 decisions (D1–D8). Stage 2 planning documents are finalized in [`docs/refactoring/`](./docs/refactoring/) (5 files per D8=B): README, current-state.md, target-architecture.md, implementation-plan.md (with embedded progress table), decisions.md.

**All 5 phases are now implemented and validated.** Build clean (0/0), 69/69 tests pass. No phases remain in the plan.

## Current State

- [x] Stage 1: full investigation — every source file in Core, Desktop, Tests read; execution paths traced across files
- [x] Stage 1: audit report presented (A–H), findings F-01…F-08 verified, performance analysis separated into confirmed/likely/speculative
- [x] User decisions recorded: D1=A, D2=B, D3=A, D4=A, D5=A, D6=A, D7=A, D8=B
- [x] Stage 2: planning docs created in `docs/refactoring/` (README.md, current-state.md, target-architecture.md, implementation-plan.md, decisions.md)
- [x] Phase 1: dead-code removal — build 0/0, 61/61 tests pass
- [x] Phase 2: DB & logging hardening — build 0/0, 62/62 tests pass
- [x] Phase 3: scanner N+1 elimination — core impl (3.1–3.4) done; test 3.5 fixed; build 0/0, 63/63 tests pass
- [x] Phase 4 — Concurrency/correctation hardening + UX gaps ✅ (done this session)
- [x] Phase 5 — Maintainability cleanup ✅ (this session)

## Build & Test Results

**Baseline (verified this session):** `dotnet build Shotlink.slnx` → SUCCEEDED 0 errors / 0 warnings; `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` → PASSED 69/69.

## Recent Decisions

### Refactoring plan (this session)
- **D1=A:** Delete dead placeholder types — `Models/Shot.cs`, `Models/ShotList.cs`, `Services/IShotListService.cs`, the empty `Models` folder, plus `ShotListViewModel.RefreshShotAsync` and its test.
- **D2=B:** File-based shot lists + EDL export are NOT near-term roadmap → no stub implementation phase; dead types deleted rather than kept as placeholders.
- **D3=A:** Skip the `FilePath` index this cycle; **no schema changes anywhere in the plan**; `EnsureCreatedAsync()` remains the init strategy; existing databases stay compatible.
- **D4=A:** FFprobe stays sequential. Bounded-parallel is a deferred follow-up that must clear the H-02 benchmark bar first.
- **D5=A:** Scan cancellation — add `IsScanning` re-entry guard, thread a `CancellationTokenSource` through `FolderBrowserViewModel.ScanFolderAsync` into the scanner, and add a Cancel button in the file list pane. Analogous load re-entry guard on `LoadShotsAsync`.
- **D6=A:** File move/rename handling (F-06 stale FileEntry rows) is out of scope this cycle; tracked as a future feature.
- **D7=A:** Remove throwaway root artifacts (`build_final.txt`, `build_output.txt`, `final_build.txt`, `test_output.txt`, `tmp_*.txt`) in Phase 5 after confirming nothing references them.
- **D8=B:** 5-file planning set (progress table inside implementation-plan.md); no separate progress.md.

### Prior session (preserved)
- One status, bottom-center only; event-based funneling via `BaseViewModel.StatusChanged` + `RaiseStatus`; timer lives in Desktop (1s DispatcherTimer, auto-clear after 10s).
- Old code removed, not left dormant. No DB changes in the prior session.

## Landmines

- **Core → Avalonia boundary:** any `DispatcherTimer` / `Avalonia.Threading` usage belongs in `Shotlink.Desktop`. Keep Core portable. The new re-entry/cancellation work must keep tokens/guards in Core and only the Cancel button/XAML in Desktop.
- **Compiled bindings** (`AvaloniaUseCompiledBindingsByDefault=true`): when adding the Cancel button, preserve existing `x:DataType` declarations; no orphaned bindings to deleted properties or the build fails.
- **FileEntry identity:** stable Guid matched by normalized absolute path (`Path.GetFullPath`). The Phase 3 batched scan must preserve in-place update + Guid preservation exactly; paths never replace IDs.
- **`SaveAsync` Add-vs-Update distinction** must be preserved (re-checks existence to avoid EF Core tracking/concurrency problems). The new in-memory classification must keep this behavior.
- **`EnsureCreatedAsync()` does not migrate existing DB schemas.** No schema change is allowed in this plan (D3=A); if a future phase needs one, it requires a new decision (see decisions.md follow-on template).
- **Per-file ffprobe failure must return null metadata + log warning without aborting the scan** — Phase 3 must not change this resilience contract.
- **`FfprobePath.cs` test helper sets a process-wide `FFPROBE_PATH` env var** — potential race if tests run in parallel classes; keep scanner changes compatible with it (or isolate per-test).
- **Short-lived DbContext per operation:** never share a context across unrelated operations or concurrent tasks.

## Resume Here (for next agent)

**All 5 refactoring phases are complete.** Plan fully executed; build clean (0/0), 69/69 tests pass.

Phase 5 (this session) — Maintainability cleanup (F-07, D7=A):
1. 5.1 Extracted `ShotFormHelper` (`src/Shotlink.Desktop/Views/Dialogs/ShotFormHelper.cs`) — shared `Validate` / `TryParseMinimum` / `HandleResult` used by both dialogs. Both `AddShotDialog.axaml.cs` and `EditShotDialog.axaml.cs` now delegate to it; behavior identical to before.
2. 5.2 Deleted throwaway root artifacts: `build_final.txt`, `build_output.txt`, `final_build.txt`, `test_output.txt`, `tmp_current_diff.txt`, `tmp_diff1.txt`, `tmp_diff2.txt`, `tmp_diff3.txt` (verified nothing references them outside the refactoring docs).

**No phases remain.** The refactoring plan is complete. If more work is desired, it's a new scope requiring a fresh decision (see the out-of-scope list at the bottom of `docs/refactoring/implementation-plan.md`).

## Environment & Setup Notes

- .NET 10, EF Core 9 (SQLite at `%APPDATA%/Shotlink/shotlink.db`), CommunityToolkit.Mvvm 8.4.2, Avalonia 12.1.3 Fluent theme.
- Build: `dotnet build Shotlink.slnx`; tests: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
- Test DB helper: `TestDatabase` with `Pooling=False` (avoids Windows file-lock issues on temp DB deletion).
