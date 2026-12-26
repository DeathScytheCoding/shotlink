# Sprint 01: Standards Migration

| Field | Value |
| --- | --- |
| Status | In progress |
| Branch | `sprint/01-standards-migration`, cut from `main` at `8e36afc` |
| Planned | 2026-12-26 |
| Approved | 2026-12-26 (D-001) |
| Review passed | not yet |
| Version | no release (stays 1.0.0-rc.3) |
| Points | planned 19 (capacity 20); completed: filled in at the review |
| Sprint goal | Shotlink follows dev-standards v1.4.1 and its planning lives in Jira |
| Traceability | dev-standards v1.4.1 |
| Carried in | none |
| Not in this sprint | Formatter and linter enforcement, code reformatting, warnings as errors (B-006, after 1.0) |

## Why this sprint

The user asked to adopt their development standards and to move planning to Jira.

## Plan decisions for the user

| ID | Question | Recommendation |
| --- | --- | --- |
| S01-Q1 | Scrum or Kanban? | Scrum, matching how the project has worked |
| S01-Q2 | Board has no R5 or R7, but the release plan has open boxes for both | Import both |
| S01-Q3 | V1-01 is Done on the board but "awaiting packaged verification" in the roadmap | Keep Done; the board records status |
| S01-Q4 | Are the proposed estimates in the dry run acceptable? | Yes; Ready items need points for Scrum |

Already decided by the user on 2026-12-26: keep 1.0.0-rc.3, create no tags, keep the old agent instructions,
move the `plans/` files to `docs/`, FUT items not planned for 2.0 are Deferred, code changes wait until after 1.0,
planning moves to Jira, and no AI attribution.

## Items

| ID | Title | Type | Points | Branch | Evidence of done |
| --- | --- | --- | --- | --- | --- |
| B-001 | Dev standards setup | chore | 3 | `chore/dev-standards-setup` | Hook rejects a bad message and accepts a good one |
| B-002 | Project documents | docs | 5 | `docs/project-documents` | Files exist; moved files and their links checked |
| B-003 | README layout | docs | 2 | `docs/readme-layout` | All previous sections kept, including the AI disclosure |
| B-004 | Changelog | docs | 2 | `docs/changelog` | One section per published release candidate |
| B-007 | Merged branch cleanup | ci | 2 | `ci/merged-branch-cleanup` | Script run against a stub API: deletes only an unchanged, unused branch |
| B-005 | Jira cutover | chore | 5 | `chore/jira-cutover` | |

## Acceptance criteria

### B-001 Dev standards setup

- [ ] `AGENTS.md` is built from dev-standards v1.4.1 and keeps the stack, commands, architecture rules and gotchas
- [ ] `.editorconfig`, `.gitattributes`, commit hook, PR template and `.env` ignores are in place
- [ ] The hook rejects a bad message and accepts a good one

### B-002 Project documents

- [ ] `docs/SPEC.md` (Proposed), `DECISIONS.md`, `KNOWN_ISSUES.md`, `LESSONS.md` and `HANDOFF.md` exist
- [ ] The three `plans/` files live under `docs/` and every link to them works

### B-003 README layout

- [ ] `README.md` follows the dev-standards layout and keeps its content, including the AI disclosure

### B-004 Changelog

- [ ] `CHANGELOG.md` has a section for each of 1.0.0-rc.1, rc.2 and rc.3

### B-005 Jira cutover

- [ ] Every record in the dry run has exactly one Jira issue, verified by re-reading Jira
- [ ] The user approves the reconciliation before any old planning file is removed
- [ ] `docs/jira/` is installed, `AGENTS.md` selects Jira Scrum and no active Markdown planning files remain

### B-007 Merged branch cleanup

Added by the user when approving the plan.

- [ ] A GitHub workflow deletes a pull request's branch after it is merged
- [ ] `main`, `development`, fork branches and branches with new commits or open pull requests are never deleted

## Jira dry run

Nothing has been written to Jira. Site `deathscythecoding.atlassian.net`, new team-managed Scrum project,
suggested key `SHOT` (`SL` would collide with the legacy `SL-` IDs). Statuses mirror the Household Hub project.

- Sources, frozen at `8e36afc`: `PROJECT-PLANNING-KEEP/shotlink-kanban.md` and `shotlink-roadmap.md`, plus the
  R5 and R7 sections of `plans/v1-public-release.md`. No open GitHub issues or PRs. GitHub Projects not checked.
- 73 issues: Done 15, Verify 41, In progress 1, Ready 8, Deferred 8.
- Versions: `1.0.0-rc.1`, `rc.2`, `rc.3` as released (matching their tags); `v1.0.0` and `v2.0.0` unreleased.
- Priority: P1 for 1.0 work, P2 for 2.0, P3 for Deferred.
- Each issue gets a label `legacy-<ID>` and keeps its original wording and acceptance criteria.
- `SH-16–SH-21` stays one issue because its six items were never named.
- After verification: remove `PROJECT-PLANNING-KEEP/`, archive this file under `docs/archive/scrum/`, remove the
  other `docs/scrum/` files. Keep the `plans/` files as records under `docs/`. The roadmap's product definition
  goes to `docs/SPEC.md` and its release gates to `docs/release-gates.md`.
- Rollback: until the pull request merges, the old files stay the source of truth in Git.
- Path references in `.github/workflows/windows-acceptance.yml` and the acceptance test project are comments and
  get the new path.

| Legacy ID | Title | Type | Status | Points | Fix version |
| --- | --- | --- | --- | --- | --- |
| SH-01 | Create, edit, and delete shots | Story | Done |  |  |
| SH-02 | Import shots from CSV | Story | Done |  |  |
| SH-03 | Scan folders for video files | Story | Done |  |  |
| SH-04 | Read clip metadata with FFprobe | Story | Done |  |  |
| SH-05 | Link and unlink clips to shots | Story | Done |  |  |
| SH-06 | Show shot completion status | Story | Done |  |  |
| SH-07 | Organize work across Shot, Link, and Transfer pages | Story | Done |  |  |
| SH-08 | Create, open, save, and save-as project files | Story | Done |  |  |
| SH-09 | List and reopen recent projects | Story | Done |  |  |
| SH-10 | Resolve media paths after project moves | Story | Done |  |  |
| SH-11 | Export Shotlink JSON bin manifest | Story | Done |  |  |
| SH-12 | Copy linked media to a per-shot folder tree | Story | Done |  |  |
| SH-16–SH-21 | Implemented visual design, migrations, and logging | Story | Done |  |  |
| V1-01 | Search shots by name and notes | Story | Done |  |  |
| V1-03 | Filter shots by status (multi-select dropdown) | Story | Done |  |  |
| SL-03 | Keep project sessions consistent across async operations | Task | Verify |  | v1.0.0 |
| SL-05 | Distinguish stale metadata and probe outcomes | Task | Verify |  | v1.0.0 |
| SL-06 | Offer private and full JSON export presets | Task | Verify |  | v1.0.0 |
| SL-07 | Keep logging failures from blocking startup | Task | Verify |  | v1.0.0 |
| SL-09 | Recover safely from project replacement failures | Task | Verify |  | v1.0.0 |
| R2 | Validate projects before activation and gate media access | Task | Verify |  | v1.0.0 |
| R3 | Bound imports, history, project reads and probe processes | Task | Verify |  | v1.0.0 |
| R4 | Make exports private, contained and recoverable | Task | Verify |  | v1.0.0 |
| SL-01 | Preserve intended footage across Save As | Task | Verify |  | v1.0.0 |
| SL-04 | Preserve first headerless CSV shot | Task | Verify |  | v1.0.0 |
| SL-08 | Keep stored status unchanged during inspection | Task | Verify |  | v1.0.0 |
| SH-13 | Validate video preview player | Story | Verify |  | v1.0.0 |
| SH-14 | Validate Transfer page clip details | Story | Verify |  | v1.0.0 |
| SH-15 | Validate project save/reopen and portability | Story | Verify |  | v1.0.0 |
| V1-06 | Preserve and edit shot order | Story | Verify |  | v1.0.0 |
| V1-20 | Run end-to-end editor workflow acceptance | Task | Verify |  | v1.0.0 |
| V1-21 | Verify video player on real media | Task | Verify |  | v1.0.0 |
| V1-22 | Verify Transfer page metadata | Task | Verify |  | v1.0.0 |
| V1-02 | Search linked clips by filename | Story | Verify |  | v1.0.0 |
| V1-05 | Show per-shot linked clip count | Story | Verify |  | v1.0.0 |
| V1-26 | Surface a visible Delete Shot action | Story | Verify |  | v1.0.0 |
| V1-27 | Fix new/imported shots hidden until a filter is toggled (bug) | Bug | Verify |  | v1.0.0 |
| V1-28 | Fix video player not replaying after end (bug) | Bug | Verify |  | v1.0.0 |
| V1-29 | Linked/unlinked indicator on Link-page media files | Story | Verify |  | v1.0.0 |
| V1-30 | Filter media files by linked/unlinked | Story | Verify |  | v1.0.0 |
| V1-31 | Remove button for media files on Link page | Story | Verify |  | v1.0.0 |
| V1-04 | Filter shots with missing media | Story | Verify |  | v1.0.0 |
| V1-07 | Open a linked clip's containing folder | Story | Verify |  | v1.0.0 |
| V1-10 | Add “Relink Missing Media” action | Story | Verify |  | v1.0.0 |
| V1-11 | Preview relink matches | Story | Verify |  | v1.0.0 |
| V1-12 | Refresh metadata after relink | Story | Verify |  | v1.0.0 |
| V1-13 | Explain project file versus source media | Story | Verify |  | v1.0.0 |
| V1-14 | Document a safe manual project backup | Story | Verify |  | v1.0.0 |
| V1-15 | Publish the JSON manifest schema | Story | Verify |  | v1.0.0 |
| V1-16 | Explain Copy to Folders behavior | Story | Verify |  | v1.0.0 |
| V1-17 | Document FFprobe setup and fallback | Story | Verify |  | v1.0.0 |
| V1-18 | Correct README product and export claims | Story | Verify |  | v1.0.0 |
| V1-19 | Distinguish the two export workflows | Story | Verify |  | v1.0.0 |
| V1-25 | Set release version from one source | Story | Verify |  | v1.0.0 |
| V1-32 | Media browser tab | Story | Verify |  | v1.0.0 |
| R5 | Windows startup, privacy and playback validation | Task | Verify |  | v1.0.0 |
| R6 | Refresh and lock release dependencies | Task | In progress |  | v1.0.0 |
| V1-23 | Validate Windows v1 distribution | Task | Ready | 3 | v1.0.0 |
| V1-24 | Smoke-test first run and upgrade | Task | Ready | 3 | v1.0.0 |
| V1-08 | Optional preferred-take marking | Story | Ready | 5 | v2.0.0 |
| V1-09 | Optional per-clip note | Story | Ready | 3 | v2.0.0 |
| FUT-06 | Add safe batch clip operations | Story | Ready | 8 | v2.0.0 |
| FUT-05 | Add keyboard shortcuts | Story | Ready | 5 | v2.0.0 |
| R7 | Final acceptance, documentation and release decision | Task | Ready | 5 | v1.0.0 |
| B-006 | C# style and warnings as errors | Task | Ready | 8 |  |
| FUT-01 | Add Linux build and support | Story | Deferred |  |  |
| FUT-02 | Add AAF export | Story | Deferred |  |  |
| FUT-03 | Revisit DaVinci Resolve DRB export | Story | Deferred |  |  |
| FUT-04 | Add other NLE interchange formats | Story | Deferred |  |  |
| FUT-07 | Add proxy generation | Story | Deferred |  |  |
| FUT-08 | Add timeline editing | Story | Deferred |  |  |
| FUT-09 | Add cloud collaboration and permissions | Story | Deferred |  |  |
| FUT-10 | Add automatic updates | Story | Deferred |  |  |

## Risks and dependencies

| Risk or dependency | Effect | Plan |
| --- | --- | --- |
| Jira project does not exist yet | Cutover cannot start | User creates it |
| New dependencies | none | |

## Expected version bump

None. Nothing a user would notice changes.

## Verification commands

```
dotnet build Shotlink.slnx
dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj
```

---

## Checkpoints

| Date | Done since last checkpoint | Next | Blockers / decisions needed | Goal confidence |
| --- | --- | --- | --- | --- |
| 2026-12-26 | Sprint planned | Waiting for approval | Plan approval, Jira project | Not assessed |
