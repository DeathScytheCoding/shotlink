# Shotlink — Refactoring Plan (Stage 2)

This directory holds the planning documents for the **comprehensive codebase audit and refactoring plan** of Shotlink. It was produced as the deliverable of a two-stage workflow:

- **Stage 1 (done):** full investigation of the codebase, identification of findings, target architecture + ordered phased plan, and collection of decisions requiring user input.
- **Stage 2 (done — this directory):** decisions incorporated, plan finalized into these documents.

**Status:** Stage 2 complete. **No implementation has begun.** Implementation is gated on an explicit authorization from the user. The plan below is ready to execute phase-by-phase once authorized.

## How to read these docs

| Document | Purpose |
|---|---|
| [`current-state.md`](./current-state.md) | As-is architecture, entities, relationships, and every audit finding (F-01…F-08) with evidence, severity, and verified/hypothesis classification. Includes the performance analysis. |
| [`target-architecture.md`](./target-architecture.md) | Preserved principles, the target scan flow, and the explicit **out-of-scope** list derived from the user's decisions. |
| [`implementation-plan.md`](./implementation-plan.md) | Ordered phases 1–5 with per-phase validation criteria, benchmark/success criteria, and a progress table. |
| [`decisions.md`](./decisions.md) | Decision log for D1–D8 (with chosen options and rationale) plus a template for follow-on decisions. |

## Summary of approved scope

The plan **preserves** the existing sound layering (UI-independent Core, Desktop → Core only, short-lived `ProductionContext` per operation, status funneling). It changes only: remove dead types, restructure the scanner into a single-context batched flow, add re-entry/cancellation guards, and apply minor hygiene fixes. **No new frameworks, packages, or abstractions** are introduced.

## Summary of decisions (D1–D8)

| # | Decision | Chosen |
|---|---|---|
| D1 | Remove dead placeholder types now? | **A — delete all three files + `Models` folder, remove `RefreshShotAsync`** |
| D2 | Roadmap: file-based shot lists + EDL export in next few sprints? | **B — No/indefinite (pair with D1=A)** |
| D3 | Schema strategy for `FilePath` index / future schema needs? | **A — skip the index this cycle** |
| D4 | FFprobe parallelism in scan? | **A — keep sequential (recommended default)** |
| D5 | Scan cancellation UI? | **A — add Cancel button + thread token through VM** |
| D6 | File move/rename handling (F-06)? | **A — out of scope this cycle; track as future feature** |
| D7 | Root leftover artifacts? | **A — delete now (if throwaway)** |
| D8 | Planning-document set? | **B — recommended 5-file set (progress table inside implementation-plan.md)** |

## Next step

Awaiting explicit authorization to begin **Phase 1**. Once authorized, work proceeds phase-by-phase; each phase ends with its validation criteria (clean build + all tests pass) and the progress table in [`implementation-plan.md`](./implementation-plan.md) is updated.
