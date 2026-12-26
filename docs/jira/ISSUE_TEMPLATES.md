# Jira issue templates

Use these for Jira-enabled projects. Use the actual issue types, field IDs and transitions mapped in
`docs/jira/CONFIG.yml`. Do not create custom fields or issue types without approval. If a field is
unavailable, use a clearly named section in the issue description, except required Scrum fields
(sprint and story points), which must be configured before Scrum can be enabled.

## All implementation issues

- Summary: short noun phrase naming the outcome, matching the squash commit title without the issue key.
- Jira type: Story, Task, Bug, Spike, or Subtask. Commit type: feat, fix, refactor, perf, style, docs, test, build, ci, chore.
- Status: Proposed until approved; priority P1 (next), P2 (soon), or P3 (someday), mapped to Jira.
- Estimate: 1, 2, 3, 5, 8, 13 story points or TBD. A 13-point or TBD item is not Ready for Scrum.
- Parent: epic or parent issue where applicable; use Jira links for dependencies and related issues.
- Target release: Jira fix version, if approved; otherwise unassigned.

Description:

```text
Outcome:
Requirements: F-1, AC-1 (or proposed spec change / decision)
Commit type:
Dependencies:
Risks:
Acceptance criteria:
- observable criterion
Verification plan:
Prior source / legacy ID: (when migrated)
```

Add test results, commands, artifact or commit/PR links, failed checks, and manual verification
instructions as dated comments. Keep earlier evidence and decisions; update estimates with reasons.
Do not paste secrets or private log data into Jira or a public repository.

## Epic

- Outcome and rationale, scope and non-goals, spec references, success criteria, dependencies.
- Link child stories/tasks and bugs. Do not count both an epic and its estimated children against capacity.

## Story

- User-facing outcome, affected user/workflow, criteria covering normal and failure cases.
- Include usability/accessibility criteria where relevant.

## Task

- Technical outcome, affected components, constraints, verification plan and acceptance criteria.

## Bug

- Observed vs expected behaviour, reproduction steps, environment/version, severity and impact.
- Acceptance criteria include a regression test where the project has tests.
- Use a sanitized evidence reference; do not paste private data or secrets.
- Search existing issues before creating a new report; link duplicates, do not erase history.
- Newly reported bugs are Proposed; recording a bug is not authorization to implement it.

## Spike

- Research question/hypothesis, time or effort bound, method, expected evidence and decision/output.
- Do not invent benchmark results. Keep research notes/specification in the repository and link them.
- A Spike may use Task plus a research label if no dedicated issue type is available.

## Subtask

- Parent issue, specific outcome and criteria. Avoid double-counting points with the parent.
