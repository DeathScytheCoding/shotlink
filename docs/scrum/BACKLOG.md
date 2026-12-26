# Shotlink Backlog

Temporary staging for sprint 01 only. The product backlog stays in `PROJECT-PLANNING-KEEP/`, frozen until it is
imported into Jira.

## Index

| ID | Title | Type | Priority | Points | Requirements |
| --- | --- | --- | --- | --- | --- |
| B-001 | Dev standards setup | chore | P1 | 3 | none (standards setup) |
| B-002 | Project documents | docs | P1 | 5 | none (standards setup) |
| B-003 | README layout | docs | P1 | 2 | none (standards setup) |
| B-004 | Changelog | docs | P1 | 2 | none (standards setup) |
| B-007 | Merged branch cleanup | ci | P1 | 2 | none (user request) |
| B-005 | Jira cutover | chore | P1 | 5 | none (standards setup) |

## Items

### B-001 Dev standards setup

- **Type:** chore
- **Priority:** P1
- **Estimate:** 3
- **Requirements:** none (standards setup)
- **Acceptance criteria:**
  - `AGENTS.md` is built from dev-standards v1.4.1 and keeps the stack, commands, architecture rules and gotchas
  - `.editorconfig`, `.gitattributes`, commit hook, PR template and `.env` ignores are in place
  - The hook rejects a bad message and accepts a good one

### B-002 Project documents

- **Type:** docs
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** none (standards setup)
- **Acceptance criteria:**
  - `docs/SPEC.md` (Proposed), `DECISIONS.md`, `KNOWN_ISSUES.md`, `LESSONS.md` and `HANDOFF.md` exist
  - The three `plans/` files live under `docs/` and every link to them works

### B-003 README layout

- **Type:** docs
- **Priority:** P1
- **Estimate:** 2
- **Requirements:** none (standards setup)
- **Acceptance criteria:**
  - `README.md` follows the dev-standards layout and keeps its content, including the AI disclosure

### B-004 Changelog

- **Type:** docs
- **Priority:** P1
- **Estimate:** 2
- **Requirements:** none (standards setup)
- **Acceptance criteria:**
  - `CHANGELOG.md` has a section for each of 1.0.0-rc.1, rc.2 and rc.3

### B-005 Jira cutover

- **Type:** chore
- **Priority:** P1
- **Estimate:** 5
- **Requirements:** none (standards setup)
- **Acceptance criteria:**
  - Every record in the dry run has exactly one Jira issue, verified by re-reading Jira
  - The user approves the reconciliation before any old planning file is removed
  - `docs/jira/` is installed, `AGENTS.md` selects Jira Scrum and no active Markdown planning files remain

### B-007 Merged branch cleanup

- **Type:** ci
- **Priority:** P1
- **Estimate:** 2
- **Requirements:** none (user request)
- **Acceptance criteria:**
  - A GitHub workflow deletes a pull request's branch after it is merged
  - `main`, `development`, fork branches and branches with new commits or open pull requests are never deleted
