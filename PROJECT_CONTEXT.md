# Project Context

> Last updated: 2026-10-21T01:00Z
> Session: Comprehensive codebase audit & refactoring plan — **Stage 2 complete (planning docs finalized); awaiting explicit implementation authorization**
> Branch: `feature/create-shot-workflow`

## What's In Progress

The comprehensive Stage 1 audit of the entire codebase is done, and the user has answered all 8 decisions (D1–D8). Stage 2 planning documents are finalized in [`docs/refactoring/`](./docs/refactoring/) (5 files per D8=B): README, current-state.md, target-architecture.md, implementation-plan.md (with embedded progress table), decisions.md.

**No implementation has begun.** The plan is ready to execute phase-by-phase from **Phase 1**, but requires explicit user authorization before any application code changes.

## Current State

- [x] Stage 1: full investigation — every source file in Core, Desktop, Tests read; execution paths traced across files
- [x] Stage 1: audit report presented (A–H), findings F-01…F-08 verified, performance analysis separated into confirmed/likely/speculative
- [x] User decisions recorded: D1=A, D2=B, D3=A, D4=A, D5=A, D6=A, D7=A, D8=B
- [x] Stage 2: planning docs created in `docs/refactoring/` (README.md, current-state.md, target-architecture.md, implementation-plan.md, decisions.md)
- [ ] Implementation — **blocked on explicit authorization** from the user

## Build & Test Results

**Prior-session baseline (second-hand for this session — not re-verified here):** `dotnet build Shotlink.slnx` → SUCCEEDED 0 errors / 0 warnings; `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` → PASSED 62/62.

This session was planning-only: no code changes, so the baseline is expected to still hold. Re-establish it as part of Phase 1 validation.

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

1. **Wait for explicit user authorization to implement.** Do not start Phase 1 without it. The plan is in [`docs/refactoring/implementation-plan.md`](./docs/refactoring/implementation-plan.md); decision rationale in [`docs/refactoring/decisions.md`](./docs/refactoring/decisions.md).
2. **Phase 1 (first, on authorization):** delete dead code per the task table in implementation-plan.md §Phase 1:
   - Delete `src/Shotlink.Core/Models/Shot.cs`, `src/Shotlink.Core/Models/ShotList.cs` and the now-empty `Models` folder.
   - Delete `src/Shotlink.Core/Services/IShotListService.cs`.
   - Remove `RefreshShotAsync` from `src/Shotlink.Core/ViewModels/ShotListViewModel.cs` (line ~334) and its test in `tests/Shotlink.Tests/ShotLinkViewModelTests.cs`… i.e. `ShotListViewModelTests.cs`.
3. **Validate:** `dotnet build Shotlink.slnx` → 0 errors / 0 new warnings; `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` → all pass. Mark the task row done in the implementation-plan.md progress table.
4. Then proceed Phase 2 → 5 in order, each ending with its validation criteria. Before Phase 3, establish F-02/F-03 performance baselines (fixed 500/1k/5k temp folders, fake ffprobe) per current-state.md.

## Environment & Setup Notes

- .NET 10, EF Core 9 (SQLite at `%APPDATA%/Shotlink/shotlink.db`), CommunityToolkit.Mvvm 8.4.2, Avalonia 12.1.3 Fluent theme.
- Build: `dotnet build Shotlink.slnx`; tests: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
- Test DB helper: `TestDatabase` with `Pooling=False` (avoids Windows file-lock issues on temp DB deletion).
