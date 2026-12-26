# Jira migration record

A one-time audit of the move from Markdown planning to Jira. It is not a live list; Jira is authoritative.

- Date: 2026-12-26
- Approval: D-004
- Frozen source commit: `8e36afc`
- Sources: `PROJECT-PLANNING-KEEP/shotlink-kanban.md`, `PROJECT-PLANNING-KEEP/shotlink-roadmap.md`, the R5 and R7
  sections of `plans/v1-public-release.md` (now `docs/v1-public-release.md`), and item B-006 from sprint 01
- Target: project `SHOT` (id 10002), board 3, team-managed Scrum
- Totals: 73 issues (15 Done, 41 Verify, 1 In Progress, 8 Ready, 8 Deferred), read back and matched on title, type,
  status, priority, fix version, story points and description
- Versions: 1.0.0-rc.1 (10001), 1.0.0-rc.2 (10002), 1.0.0-rc.3 (10003) released; v1.0.0 (10004) and v2.0.0 (10005)
  unreleased
- Links: SHOT-38 (V1-28) blocks SHOT-55 (V1-32)
- After verification: sprint 2, "1.0 acceptance", started with SHOT-16 to SHOT-59 and SHOT-64 (D-005)
- Identity: each issue has the label `legacy-<ID>` (`legacy-SH-16-SH-21` for the grouped record)

Exceptions:

- Relative file links inside descriptions are kept as written, so they do not open from Jira.
- SH-16 to SH-21 were never named individually and are one issue.
- Priorities P1, P2 and P3 are High, Medium and Low.
- GitHub Projects were not checked. There were no open GitHub issues.

## Mapping

| Legacy ID | Jira key | Status |
| --- | --- | --- |
| SH-01 | SHOT-1 | Done |
| SH-02 | SHOT-2 | Done |
| SH-03 | SHOT-3 | Done |
| SH-04 | SHOT-4 | Done |
| SH-05 | SHOT-5 | Done |
| SH-06 | SHOT-6 | Done |
| SH-07 | SHOT-7 | Done |
| SH-08 | SHOT-8 | Done |
| SH-09 | SHOT-9 | Done |
| SH-10 | SHOT-10 | Done |
| SH-11 | SHOT-11 | Done |
| SH-12 | SHOT-12 | Done |
| SH-16–SH-21 | SHOT-13 | Done |
| V1-01 | SHOT-14 | Done |
| V1-03 | SHOT-15 | Done |
| SL-03 | SHOT-16 | Verify |
| SL-05 | SHOT-17 | Verify |
| SL-06 | SHOT-18 | Verify |
| SL-07 | SHOT-19 | Verify |
| SL-09 | SHOT-20 | Verify |
| R2 | SHOT-21 | Verify |
| R3 | SHOT-22 | Verify |
| R4 | SHOT-23 | Verify |
| SL-01 | SHOT-24 | Verify |
| SL-04 | SHOT-25 | Verify |
| SL-08 | SHOT-26 | Verify |
| SH-13 | SHOT-27 | Verify |
| SH-14 | SHOT-28 | Verify |
| SH-15 | SHOT-29 | Verify |
| V1-06 | SHOT-30 | Verify |
| V1-20 | SHOT-31 | Verify |
| V1-21 | SHOT-32 | Verify |
| V1-22 | SHOT-33 | Verify |
| V1-02 | SHOT-34 | Verify |
| V1-05 | SHOT-35 | Verify |
| V1-26 | SHOT-36 | Verify |
| V1-27 | SHOT-37 | Verify |
| V1-28 | SHOT-38 | Verify |
| V1-29 | SHOT-39 | Verify |
| V1-30 | SHOT-40 | Verify |
| V1-31 | SHOT-41 | Verify |
| V1-04 | SHOT-42 | Verify |
| V1-07 | SHOT-43 | Verify |
| V1-10 | SHOT-44 | Verify |
| V1-11 | SHOT-45 | Verify |
| V1-12 | SHOT-46 | Verify |
| V1-13 | SHOT-47 | Verify |
| V1-14 | SHOT-48 | Verify |
| V1-15 | SHOT-49 | Verify |
| V1-16 | SHOT-50 | Verify |
| V1-17 | SHOT-51 | Verify |
| V1-18 | SHOT-52 | Verify |
| V1-19 | SHOT-53 | Verify |
| V1-25 | SHOT-54 | Verify |
| V1-32 | SHOT-55 | Verify |
| R5 | SHOT-56 | Verify |
| R6 | SHOT-57 | In progress |
| V1-23 | SHOT-58 | Ready |
| V1-24 | SHOT-59 | Ready |
| V1-08 | SHOT-60 | Ready |
| V1-09 | SHOT-61 | Ready |
| FUT-06 | SHOT-62 | Ready |
| FUT-05 | SHOT-63 | Ready |
| R7 | SHOT-64 | Ready |
| B-006 | SHOT-65 | Ready |
| FUT-01 | SHOT-66 | Deferred |
| FUT-02 | SHOT-67 | Deferred |
| FUT-03 | SHOT-68 | Deferred |
| FUT-04 | SHOT-69 | Deferred |
| FUT-07 | SHOT-70 | Deferred |
| FUT-08 | SHOT-71 | Deferred |
| FUT-09 | SHOT-72 | Deferred |
| FUT-10 | SHOT-73 | Deferred |
