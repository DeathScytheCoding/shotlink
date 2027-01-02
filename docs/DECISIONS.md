# Shotlink — Decisions Log

> Decisions about scope, architecture, security, data, dependencies and acceptance criteria, and every approval the user gives.
> This log is subordinate to [SPEC.md](SPEC.md): if a decision changes the spec, update the spec in the same change.
>
> **Rule:** a change that weakens an acceptance criterion always needs an entry here.

## How to use this log

- One row per decision, newest at the bottom, with the next free `D-` number. Numbers are never reused.
- **Author:** `User`, or `Agent` for a choice the agent made itself.
- **Status:** `Accepted`, `Proposed`, `Superseded by D-NNN`, `Open`.
- Never edit an old decision's meaning. Supersede it with a new one and update the old row's status.

## Decisions

| ID | Date | Decision | Rationale | Author | Status | Affects |
| --- | --- | --- | --- | --- | --- | --- |
| D-001 | 2026-12-26 | Sprint 01 plan approved, S01-Q1 to S01-Q4 as recommended, with B-007 added | Adopt dev-standards v1.4.1 and move planning to Jira Scrum | User | Accepted | Sprint 01 |
| D-002 | 2026-12-26 | Initial specification, written from the README and roadmap | The standards require a specification | Agent | Accepted | docs/SPEC.md |
| D-003 | 2026-12-26 | C# formatting enforcement and warnings as errors wait until after 1.0 | RC.3 still awaits hands-on testing | User | Accepted | B-006 |
| D-004 | 2026-12-26 | Jira import approved; old planning files may be removed and Jira becomes the planning backend | The import matched the frozen sources | User | Accepted | B-005 |
| D-005 | 2026-12-26 | Sprint "1.0 acceptance" (Jira sprint 2) holds the open 1.0 work, ending 2027-01-09 | A Scrum board only shows a started sprint | User | Accepted | Jira board 3 |
| D-006 | 2027-01-01 | 2.0 adds linking time ranges of a clip to shots; Copy to Folders cuts each range with FFmpeg (SHOT-75, SHOT-76) | A portion of a clip can belong to one shot and another portion to another | User | Accepted | docs/SPEC.md, docs/release-gates.md |
| D-007 | 2027-01-01 | Open for clip ranges: fast or frame-accurate cuts; how FFmpeg is supplied and licensed; whether one shot can hold two ranges of one clip (the last two answered by D-010) | Must be settled before the affected work is built | Agent | Superseded by D-010 | SHOT-75, SHOT-76 |
| D-008 | 2026-12-26 | PR 23, the branch cleanup workflow fix, approved for merge (SHOT-74) | Recorded here after the merge | User | Accepted | SHOT-74 |
| D-009 | 2027-01-01 | A refactor and optimization sprint goes after stable 1.0 and before 2.0, contents to be planned later | Requested in the schedule | User | Accepted | Jira sprint 9, SHOT-65 |
| D-010 | 2027-01-01 | Users install FFmpeg themselves, and the README and wiki warn that range cutting needs it. One shot can hold several ranges of one file, each its own entry; no in and out points means the full clip. Points are set on the media page | Answers to D-007 | User | Accepted | SHOT-75, SHOT-76, docs/SPEC.md |
| D-011 | 2027-01-01 | Range cut method: frame-exact without re-encoding is preferred, but stream copy can only start at a keyframe on long-GOP footage | Must be settled before range cutting is built | Agent | Superseded by D-012 | SHOT-76 |
| D-012 | 2027-01-01 | Ranges are cut by stream copy by default: exactly on the in point where it is a full frame (keyframe), otherwise from the last full frame before it, keeping the extra as a handle. An optional exact setting re-encodes. Acceptance criteria of SHOT-75 and SHOT-76 approved | Keeps quality and never loses selected footage | User | Accepted | SHOT-75, SHOT-76, docs/SPEC.md |
| D-013 | 2027-01-01 | The re-encode option has a text box for optional FFmpeg parameters. Custom parameters must not overwrite source media or write outside the shot's folder | Gives control over re-encoding while exports stay contained | User | Accepted | SHOT-76, docs/SPEC.md |
