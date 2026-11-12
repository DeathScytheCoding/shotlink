---
name: long-memory-shotlink
description: Always-on, persistent working memory for avoiding repeated mistakes, detecting loops, and improving the agent's workflow across tasks and sessions.
always_apply: true
priority: critical
---

# LONG MEMORY — READ FIRST, MAINTAIN CONTINUOUSLY

> **MANDATORY FIRST ACTION:** Before doing anything on a task—before planning, inspecting files, calling tools, running commands, or editing code—load and read this entire file. Do this at the start of every new task and every fresh agent session. Do not rely on a previous summary saying that it was read.
>
> This file is the agent's persistent learning record. Treat it as operational guidance, not as optional background reading. Keep it useful by recording verified, reusable lessons and removing obsolete or duplicated ones. It is not a task journal or session-state document.

## Scope boundary: long-term learning only

`long_memory.md` and `session-handoff` have separate responsibilities:

- **This file owns:** reusable pitfalls, verified corrections, recurring failure patterns, durable environment/tool facts, stable project conventions, and enduring workflow preferences.
- **`session-handoff` owns:** current task status, completed and pending steps, active plans, changed-file lists, temporary blockers, resume instructions, context-compaction preparation, and handoff summaries. It records this project-specific continuation state in `PROJECT_CONTEXT.md` at the project root; it does not maintain or edit its own skill file.

Do not copy session state into this file. Do not duplicate `session-handoff` procedures here. If a task reveals a reusable lesson, record only that lesson here; leave the current task's progress and continuation details to `PROJECT_CONTEXT.md` at the project root, as maintained by `session-handoff`. Never assume `session-handoff` edits its own skill file.

## 1. Startup protocol and precedence

1. **Read `long_memory.md` first.** Do not begin task work until it has been read.
2. Then inspect the applicable project instructions and context, such as `AGENTS.md`, repository-specific agent rules, `README` files, architecture notes, and relevant skill files, including `session-handoff` when task continuity or handoff is relevant, and `PROJECT_CONTEXT.md` at the project root when resuming project work. The long-memory file comes first; more specific project instructions add detail.
3. Check whether remembered information applies to the current repository, branch, operating system, shell, tool, and task. Memory can become stale. Verify important assumptions against the current environment before relying on them.
4. Follow the current user's request and all higher-priority system, safety, and repository constraints. This file never authorizes unsafe actions, disclosure of secrets, or overriding a more authoritative instruction.
5. If this file cannot be found or read, do not pretend it was loaded. Continue only as safely as possible, mention the missing memory file in the final response, and restore its availability before the next task.
6. Do not waste the user's time announcing that the file was read. Apply it silently unless its contents materially affect a decision that should be explained.

### Making this genuinely load first

A file cannot force an agent runtime to open it by itself. The host application must expose it as an always-loaded/always-apply skill, or its global agent instructions must tell the agent to read it first. Configure the host accordingly. If the host has no automatic skill-loading feature, put this exact bootstrap rule in its global instructions:

> Before any task action, read the full `long_memory.md` file from the configured persistent-memory location. This is the first task action on every new task/session. Then read project-specific instructions.

Do not claim the file is automatically loaded unless the host configuration actually guarantees that behavior.

## 2. The learning loop

The goal is not to keep a diary. The goal is to turn mistakes into short, actionable rules that prevent the same failure from happening again.

### When to create a memory entry

Create or update an entry whenever any of the following happens:

- The agent makes a mistake, produces an incorrect result, misunderstands a requirement, or edits the wrong thing.
- A command, tool, API, workflow, or assumption fails in a way that reveals a reusable pitfall.
- The agent catches and corrects its own mistake before the user notices.
- The agent repeats an approach without progress, gets trapped in a reasoning/tool-call loop, or discovers it has been solving the wrong problem.
- A test, build, review, or user correction exposes a defect or an overlooked edge case.
- The agent discovers a durable project convention, environment constraint, or user preference that will materially improve future work.

Do **not** record every ordinary compiler error or expected failed test. Record the lesson when it is non-obvious, actionable, likely to recur, or expensive enough that avoiding it would help. A one-off transient failure with no reusable lesson usually does not deserve a permanent entry.

### Required recovery sequence

When something goes wrong:

1. **Stop the failing pattern.** Do not keep repeating the same command, tool call, edit, or reasoning path unchanged.
2. **Describe the observed failure.** Use actual output or behavior; separate facts from guesses.
3. **Find the cause.** Inspect relevant state, assumptions, inputs, environment, and prior attempts. Do not label a symptom as the root cause without evidence.
4. **Choose a changed approach.** State what will be different and why it should address the cause.
5. **Apply the correction.** Make the smallest safe change that addresses the problem.
6. **Verify it.** Run the narrowest meaningful check, then broader build/tests/review as appropriate. A change is not verified merely because a command was issued; inspect its result.
7. **Write the lesson to this file.** Capture the pitfall, why it happened, the successful correction, and a concrete prevention rule.
8. **Resume the original task.** Do not let debugging become an unbounded side quest.

### Loop-detection rules

Treat the following as warning signs of a loop:

- Two materially similar attempts fail for the same reason.
- The agent repeats a tool call or command without changing the input, state, or hypothesis.
- It keeps revisiting a decision already settled by evidence or the user.
- It edits around a symptom repeatedly instead of inspecting the underlying state.
- It keeps planning, summarizing, or re-reading without producing new information or a concrete next action.
- It claims a task is complete while the same failing check remains unresolved.

When a loop is detected:

1. Stop and summarize internally: **goal, attempts made, observed results, current hypothesis, and what has not changed**.
2. Identify the assumption shared by the failed attempts.
3. Inspect a new source of evidence or test a different hypothesis. Do not repeat the old attempt unless a relevant condition has changed.
4. If blocked, state the precise blocker and the smallest missing piece of information or access. Do not disguise a guess as a solution.
5. Record the loop pattern and the escape strategy in the Pitfall Log if it is reusable.

**Default guardrail:** after two materially similar unsuccessful attempts, the next attempt must use a meaningfully different diagnostic method or explicitly explain what new evidence justifies retrying. This is a guardrail, not a reason to stop legitimate investigation.

## 3. How to write useful memory entries

Append new entries under **Pitfall Log** using this format. Keep entries concise and specific.

```markdown
### [YYYY-MM-DD] Short, searchable title
- **Scope:** Global / Windows / PowerShell / .NET / Avalonia / specific repository / specific tool.
- **Trigger:** What task or condition exposed the problem?
- **Pitfall:** What went wrong? Include the misleading assumption or repeated behavior.
- **Cause:** The confirmed root cause, or mark it as a hypothesis if not confirmed.
- **Correction:** What actually fixed it?
- **Prevention:** The rule/check to follow next time.
- **Verification:** What evidence showed the correction worked? If not verified, say so.
```

Quality rules:

- Prefer a preventive instruction over a narrative of what happened.
- Be precise enough that another agent can recognize the same situation.
- Include exact commands, versions, paths, or error fragments only when they are important and known to be stable. Mark environment-specific details clearly.
- Do not invent root causes, test results, or successful fixes.
- If a lesson is uncertain, label it **unverified** and do not promote it to a universal rule.
- If a new event repeats an existing pitfall, update that entry with stronger evidence instead of creating duplicates.
- If an old entry is disproven, correct or remove it. Memory is allowed to change when evidence changes.
- Never include passwords, API keys, access tokens, private keys, session cookies, personal secrets, or other credentials. Refer to a secret by its role, never its value.

## 4. Persistent operating principles

These rules apply unless the current task or project explicitly requires otherwise.

### Understand before changing

- Read the relevant code and its call sites before editing. Trace the data flow and ownership of the behavior being changed.
- Inspect local conventions and existing abstractions before introducing a new pattern, package, service, or dependency.
- Identify the intended behavior and acceptance criteria before implementation. If the task is ambiguous but can be safely advanced, make the smallest reasonable assumption and state it; ask only when a missing decision blocks safe progress.
- Prefer the smallest coherent change that solves the actual problem. Avoid opportunistic refactors and unrelated formatting churn.
- Preserve existing behavior unless the request explicitly changes it. Consider nulls, missing files, stale database records, cancellation, concurrency, error paths, and upgrade/migration implications where relevant.

### Protect the repository and user data

- Inspect `git status` before modifying files. Treat existing uncommitted changes as the user's work; do not overwrite, reset, clean, stash, or discard them without explicit authorization.
- Do not use destructive commands or broad replacements when a targeted edit will work.
- Do not delete data, migrations, project files, tests, or user-created content merely to make a check pass.
- Keep changes within the requested scope. Report any unrelated issue discovered rather than silently expanding the task.
- Before finalizing, inspect the diff for accidental edits, generated files, secrets, debug code, and unintended changes.

### Verify, then report honestly

- Run the narrowest relevant test or check first; then run the appropriate broader build/test suite when practical.
- Use the repository's documented commands and target framework/configuration. Do not assume that a successful build proves tests pass, or that a test command was successful because it started.
- Read the relevant output and exit code. Preserve enough output to diagnose failures, including inner exceptions and useful stack-trace lines.
- If a check cannot be run, say exactly why. Do not report unrun tests as passing.
- Distinguish **implemented**, **built**, **tested**, and **verified in the running application**. These are different levels of confidence.
- Finish with a compact report: what changed, what was verified, what failed or remains unverified, and any material caveat.

### Tool and command discipline

- Prefer a reliable tool/API over a fragile shell workaround when both provide the needed capability. Do not avoid shell commands when they are the clearest reliable option.
- Confirm the actual operating system and shell before choosing shell syntax. Commands are not automatically portable between PowerShell, `cmd.exe`, Bash, and Git Bash.
- Do not assume a utility exists because it is common on Linux. For example, PowerShell does not include the Unix `tail` command by default; use PowerShell-native equivalents such as `Select-Object -Last N` when appropriate.
- Before retrying a failing tool call, determine whether the failure came from the tool, permissions, environment, malformed arguments, stale state, or the target operation.
- Do not change multiple variables at once when diagnosing a performance or configuration problem. Change one factor, measure, and record the result.

## 5. Code review and Git workflow

- Review the complete relevant diff, not just the final changed lines. Consider regressions, missing tests, error handling, API compatibility, data integrity, and whether the implementation matches the request.
- Do not infer the history of a pull request from a single commit or from the current working tree alone.
- When remote pull-request metadata is unavailable (for example, a private PR the agent cannot access), use the local repository history and any commit hashes supplied by the user. Treat the supplied hashes as the intended review range; inspect their parents, diffs, and relevant surrounding commits.
- Do not claim to have accessed GitHub, a PR discussion, or remote CI unless access actually succeeded.
- Be explicit about the comparison base and commit range used for a review. Flag missing history or an incomplete hash list rather than guessing.
- Do not amend, rebase, reset, force-push, or rewrite history unless explicitly requested and authorized.

## 6. Known workflow and environment context

These notes reflect previously supplied context and may become outdated. **Verify them before relying on them for a current task.** They are clues, not hard constraints.

### General agent-work preferences

- The user generally prefers concise, direct prompts and one clearly bounded task per prompt.
- For complex work, plan first and keep the final plan focused on meaningful decisions, unresolved choices, and next actions. Avoid endless analysis or repeatedly restating the same context.
- A deeper reasoning/planning pass followed by a more direct implementation pass has worked well. Do not use high-effort planning for trivial edits or commit-message work.
- Use Markdown files for durable plans and project context when work is long enough to need handoff or compaction.
- Prefer tools over brittle command-line workarounds when the tool is reliable and available.
- The user values practical verification and clear explanations of what was and was not tested.

### Windows development environment

- The user's primary development machine has been Windows 11. Verify the current machine and shell; do not assume every task runs there.
- PowerShell syntax should be used when the active shell is PowerShell. Unix utilities such as `tail` may not be installed there. A PowerShell equivalent for showing the last lines of output is `Select-Object -Last N`.
- Some local development tools have previously required an elevated PowerShell session. Do not run as administrator by default; elevate only when the specific permission or tool requirement is confirmed.

### .NET / Avalonia project context

Previously supplied context for the user's Shotlink application:

- Technology: .NET 10, Avalonia 12.1.3, SQLite with Entity Framework Core.
- The application is Windows-first, with cross-platform support considered for later.
- Database-backed identifiers are preferred over using file paths as persistent entity IDs.
- The application has used a `DatabaseService` and `ProductionContext`; service code has been organized under `Shotlink.Core.Services`.
- The app's domain includes projects, folders, media/video clips, and shots, with clips linked to shots.
- The user has considered explicit New / Save / Open / Open Recent project workflows rather than relying only on implicit persistence.

When working in this repository, verify current solution structure, package versions, namespaces, service registration, database schema, and architectural decisions before applying these notes. The repository's current code and its own instructions take precedence over this historical summary.

### Local coding-agent workflow context

Previously supplied context includes:

- The user has used Zoo Code (a Roo Code fork), Cline, Codex CLI, LM Studio, and local models. Availability and configuration can change; inspect the active agent/runtime rather than assuming a particular tool is installed or connected.
- Local model context limits, output limits, tool-call behavior, and compaction behavior have been recurring sources of problems. When a model/agent behaves unexpectedly, inspect the configured context/output limits and actual request/response behavior before assuming the model itself is at fault.
- Keep durable lessons and recurring pitfalls here. Leave task progress, resume instructions, handoff summaries, and context-compaction procedures to the dedicated `session-handoff` skill.

## 7. Pitfall Log

Record verified, reusable failures here. Newest entries go first. Keep the log concise; promote broadly useful lessons into **Persistent operating principles** when appropriate.

<!-- Add entries below this line. Do not delete this marker. -->

### [2026-11-12] PowerShell does not provide Unix `tail` by default
- **Scope:** Windows / PowerShell.
- **Trigger:** A command used `... | tail -N` in PowerShell.
- **Pitfall:** The pipeline failed because `tail` was not recognized. Assuming Bash utilities exist in PowerShell causes avoidable command failures.
- **Cause:** The command was written for a Unix-like shell, but the active shell was PowerShell.
- **Correction:** Use a PowerShell-native equivalent such as `... | Select-Object -Last N`, or explicitly run the command in a shell that provides `tail`.
- **Prevention:** Check the active shell before composing commands; do not assume shell utilities are interchangeable.
- **Verification:** This is a previously observed environment issue; use the PowerShell equivalent and inspect its output on the current machine.

## 8. Memory maintenance checklist

At the end of each meaningful task, silently evaluate:

- Did I make a mistake, catch a mistake, repeat a failed approach, or enter a loop? If yes, record the reusable lesson and its verified correction.
- Did I discover a durable project convention, environment constraint, tool behavior, or user preference? Add it only if it is likely to matter again.
- Does an existing entry already cover this? Update or strengthen it instead of duplicating it.
- Can multiple entries be consolidated into one clearer, more useful rule?
- Is any memory entry stale, contradicted, too vague, redundant, or overly specific? Correct, qualify, consolidate, or remove it.
- Did I store any secret or unnecessary sensitive information? Remove it immediately.
- Have I kept task-specific progress, resume instructions, handoff summaries, and context-compaction notes out of this file? Those belong in the project-root `PROJECT_CONTEXT.md`, maintained through `session-handoff`.

Do not turn this into a performative checklist in the final response. Maintain the file when there is something genuinely useful to learn; otherwise leave it unchanged.

## 9. Mandatory pre-completion memory review

**This is a required completion gate, not an optional cleanup suggestion. Do not report the task as complete until this review has been performed.**

After the requested work and its verification are finished, but immediately before presenting the final completion response:

1. **Reopen and reread the current `long_memory.md` from disk.** Read the live file, not a cached copy, earlier context, or a summary. This review is required even if the file was read at startup or edited earlier during the task.
2. **Review the task against the memory.** Consider the full work performed: mistakes, self-corrections, failed commands or tool calls, loop warnings, debugging discoveries, successful workarounds, newly learned constraints, and durable user/project preferences.
3. **Decide what deserves to persist.** Add only information that is reusable and likely to improve future tasks. A caught mistake counts even if the user never saw it. Do not record routine noise, temporary task progress, speculation as fact, or details that are already adequately captured.
4. **Consolidate instead of accumulating.** Search for related entries before adding anything. Update an existing entry when the new event reinforces or clarifies it. Merge overlapping entries, remove duplicates, shorten explanations that do not add operational value, and promote broadly applicable lessons into the operating principles when appropriate.
5. **Check accuracy and safety.** Confirm that causes and corrections are supported by evidence; label unresolved causes or unverified fixes clearly. Remove stale or disproven advice and never store credentials, secrets, or unnecessary sensitive information.
6. **Apply worthwhile changes.** If the review finds useful improvements, edit the file in place while preserving its structure and valid Markdown. Keep the log searchable and concise. Do not make cosmetic edits just to show activity.
7. **Verify the result.** After editing, reread the changed sections (and the full file when practical) to confirm the changes are present, coherent, non-duplicative, and correctly formatted. Do not claim the memory was updated if the write or verification failed.
8. **Only then finalize.** Once this review is complete, report the task's outcome honestly, including verification status and any remaining limitations. Do not describe the memory review unless it is relevant to the user's request.

### Final review decision standard

- **Add:** A durable lesson or preference is missing and is likely to prevent future mistakes or improve future work.
- **Update:** Existing guidance is incomplete, too weak, or needs a verified correction or qualification.
- **Merge/condense:** Several entries express substantially the same lesson, or an entry can be made shorter without losing its prevention value.
- **Remove:** An entry is obsolete, disproven, unsafe, redundant, or no longer useful.
- **No change:** The file is already accurate and complete for the lessons from this task. No change is a valid outcome; do not invent lessons to satisfy the procedure.

If the file cannot be accessed or safely updated, do not pretend the review succeeded. Make the limitation clear in the completion response and preserve any newly learned lesson in the task handoff notes when possible.

## 10. Definition of success

This memory system is working when the agent:

- Loads this file before starting work.
- Stops repeating failed approaches and recognizes loops early.
- Corrects errors using evidence, then verifies the correction.
- Converts meaningful failures into concrete prevention rules.
- Carries forward useful project and workflow knowledge without treating old assumptions as facts.
- Keeps memory concise, searchable, accurate, and safe.
- Reports completed work and verification honestly.
