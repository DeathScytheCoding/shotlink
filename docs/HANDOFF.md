# Handoff

_Last updated: 2026-12-26T16:35+00:00 · Tool: Claude Code · Branch: sprint/01-standards-migration_

## Active task

Follow-up to the merged standards migration (PR 21). The open product sprint is "1.0 acceptance" (Jira sprint 2) on
[board 3](https://deathscythecoding.atlassian.net/jira/software/projects/SHOT/boards/3).

## Current state

Planning lives in Jira project `SHOT`. See [the migration record](jira/MIGRATION.md).

## In flight

A small pull request with the specification acceptance, which was pushed after PR 21 merged.

## Tried and rejected

- Nothing.

## Next steps

1. After the user merges, confirm that the sprint branch was deleted. Jira planning is unlocked since PR 21 merged.

## Pending container publication (registry profile only)

- None.

## Pending Jira reconciliation (Jira mode only)

- None.

## Waiting on the user

- Merge the follow-up pull request.

## RC.4 review follow-up

The maintainer authorized the code and security review fixes and preparation of
`v1.0.0-rc.4`. The changes are on `sprint/02-rc4-hardening`. Jira access was
unavailable in this session. When it returns, match the changes to the existing
1.0 acceptance issues, record verification evidence, and reconcile the
candidate Fix Version before recording it as released. Use the Windows
acceptance workflow and test the exact ZIP from the merged revision.
