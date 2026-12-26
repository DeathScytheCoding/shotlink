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
| D-002 | 2026-12-26 | Initial specification, written from the README and roadmap | The standards require a specification | Agent | Proposed | docs/SPEC.md |
| D-003 | 2026-12-26 | C# formatting enforcement and warnings as errors wait until after 1.0 | RC.3 still awaits hands-on testing | User | Accepted | B-006 |
| D-004 | 2026-12-26 | Jira import approved; old planning files may be removed and Jira becomes the planning backend | The import matched the frozen sources | User | Accepted | B-005 |
| D-005 | 2026-12-26 | Sprint "1.0 acceptance" (Jira sprint 2) holds the open 1.0 work, ending 2027-01-09 | A Scrum board only shows a started sprint | User | Accepted | Jira board 3 |
