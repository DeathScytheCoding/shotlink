# Sprint NN: <Goal in Title Case>

<!-- Markdown backend only. Jira projects use docs/jira/DELIVERY.template.md for dated evidence. -->

| Field | Value |
| --- | --- |
| Status | Planned |
| Branch | `sprint/NN-<summary>`, cut from `main` at `<commit>` |
| Planned | YYYY-MM-DD |
| Approved | not yet (record the approval as a decision: D-NNN) |
| Review passed | not yet |
| Version | vX.Y.Z → vX.Y.Z (or: no release) |
| Points | planned NN (capacity NN); completed: filled in at the review |
| Sprint goal | One or two sentences: what will be true when this sprint is done |
| Traceability | Spec IDs and decisions this sprint works toward (`F-2`, `AC-4`, `D-012`) |
| Carried in | Unfinished items and retro actions from the last sprint, or none |
| Not in this sprint | Nearby work that is deliberately left out, so the scope stays clear |

<!-- Status values: Planned → In progress → In review → Ready to merge → Released (or Merged, when there is no release). -->

## Why this sprint

A short paragraph: why these items, why now.

## Plan decisions for the user

Questions the plan depends on, each with the agent's recommendation. The user can approve them all "as recommended"
or answer each one. Record the answers as decisions.

| ID | Question | Recommendation |
| --- | --- | --- |
| SNN-Q1 | none | |

## Items

Work in this order. Status is tracked on `KANBAN.md`; this table records what proves each item is done.

| ID | Title | Type | Points | Branch | Evidence of done |
| --- | --- | --- | --- | --- | --- |
| B-000 | Example item | feat | 5 | `feat/example-item` | filled in when the item reaches Verify |

## Acceptance criteria

Copied from the backlog when the sprint is planned, then ticked during the review.

### B-000 Example item

- [ ] criterion

## Risks and dependencies

| Risk or dependency | Effect | Plan |
| --- | --- | --- |
| New dependencies | none | |

## Expected version bump

Which bump and why, using the rules in `AGENTS.md` → "Versioning".

## Verification commands

The exact commands that prove this sprint works, so the user can run them too.

```
<test, lint and run commands>
```

---

## Checkpoints

One row per working session. Keep entries short and factual.

| Date | Done since last checkpoint | Next | Blockers / decisions needed | Goal confidence |
| --- | --- | --- | --- | --- |
| YYYY-MM-DD | Sprint planned | Waiting for approval | Plan approval | Not assessed |

## Review

- **Date:** YYYY-MM-DD
- **Outcome:** Accepted / Accepted with items left to verify / Not accepted

| Check | Result | Notes |
| --- | --- | --- |
| Acceptance criteria, every item | | |
| Test suite | | |
| Formatter | | |
| Linter | | |
| Full diff read (style, debug code, secrets) | | |
| Security audit | | |
| Branch and commit rules | | |
| README and docs up to date | | |
| KANBAN.md matches reality | | |
| Checks that could not run here | | listed as known issues |

### Problems found and fixed

- none

### Left for the user to verify

- none

### Carried over

- none

## Retrospective

### What worked

- 

### What did not work

- 

### Improvement actions

Carried into the next sprint's plan.

| Action | Owner | Due | Status |
| --- | --- | --- | --- |
| none | | | |

### Added to LESSONS.md

- none
