# AGENTS.md — Shotlink

<!-- dev-standards: v1.4.1 -->
<!--
This file was built from the dev-standards template.
FIXED sections are copied exactly from the template and must not be edited in this project.
FILL sections are written for this project and may be edited as the project changes.
To change a FIXED section, change dev-standards and run UPGRADE.md.
-->

Every AI agent working in this repository must read this whole file before doing anything,
and must follow it exactly. When a rule here conflicts with your own habits or defaults, this file wins.

<!-- BEGIN FILL: project -->
## Project

- **Name:** Shotlink
- **Description:** Windows x64 organizer that connects a shot list to source footage and reviews coverage. A `.shotlink` project is an SQLite database with shot data and references to external media. The handoffs are the Shotlink JSON manifest and Copy to Folders. Installed VLC enables optional video preview, and external FFprobe provides optional media metadata.
- **Languages and stack:** .NET 10 (`net10.0`, desktop targets `net10.0-windows`), Avalonia 12.2.1 with Fluent, EF Core 10.0.16 with SQLitePCLRaw and SourceGear SQLite, and CommunityToolkit.Mvvm 8. DI uses `Microsoft.Extensions.DependencyInjection` 10.0.16. `global.json` pins SDK 10.0.405, and NuGet dependency lock files are enforced.
- **Version is stored in:** `Directory.Build.props` (`<Version>`)
- **Repository:** https://github.com/DeathScytheCoding/shotlink
- **Planning backend:** jira (markdown or jira)
- **Planning methodology:** scrum (scrum or kanban; Markdown retains the Scrum process)
- **Container publishing:** none (none or registry)

## Commands

| Task | Command |
| --- | --- |
| Install dependencies | `dotnet restore Shotlink.slnx --locked-mode` |
| Run the project | `dotnet run --project src/Shotlink.Desktop` |
| Run tests | `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` and `dotnet run --project tests/Shotlink.Desktop.SmokeTests -c Release` |
| Format | `dotnet format Shotlink.slnx` |
| Lint | `dotnet format Shotlink.slnx --verify-no-changes && dotnet build Shotlink.slnx` |
| Security audit | `dotnet list Shotlink.slnx package --vulnerable --include-transitive` |

More commands:

- The solution is `Shotlink.slnx`, not `.sln`.
- Release RID restore before publish: `dotnet restore src/Shotlink.Desktop/Shotlink.Desktop.csproj -r win-x64 --locked-mode`.
- Single test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj --filter "FullyQualifiedName~ShotListViewModelTests.LoadShotsAsync"`.

## Layout

- `src/` — `Shotlink.Core` (entities, services, view models) and `Shotlink.Desktop` (Avalonia UI)
- `tests/` — Core tests, headless desktop smoke tests and the Windows acceptance runner
- `tools/` — PowerShell packaging, verification and signing scripts
- `licenses/` — third-party notices and license texts shipped in the ZIP
- `docs/` — user guides, release records and Jira evidence
<!-- END FILL: project -->

<!-- BEGIN FIXED: session-start -->
## Start of every session

Do these in order before any other work.

If container publishing is registry, first read `docs/docker/WORKFLOW.md` and `docs/docker/CONFIG.yml`.
That profile overrides implementation base/PR target, release preparation, merge acceptance and
post-merge release checks: use development for integration, main for stable promotion. Check the
actual CI and registry results before recording Done or released. The selected planning backend,
approval, review, testing, security and Git history rules still apply.

If the planning backend is Jira, read and follow `docs/jira/WORKFLOW.md` and `docs/jira/CONFIG.yml`
instead of the Markdown-specific session, Scrum and release tagging steps below. Verify the
connector and project mapping, reconcile pending changes and inspect current Jira work. The
shared specification, decisions, Git, Definition of Done, review checks, style, testing and security rules still apply.
A missing Jira connection is a blocker, not permission to rebuild the Markdown board.

For Markdown projects:

1. Read this file, then `docs/HANDOFF.md`, `docs/LESSONS.md`, `docs/KNOWN_ISSUES.md`, `docs/scrum/KANBAN.md`
   and the newest file in `docs/scrum/sprints/`. Read the parts of `docs/SPEC.md` and `docs/scrum/BACKLOG.md` that the current work touches.
2. Run `git fetch --all --tags` and `git status`. Do not start work with uncommitted changes you did not make; ask the user about them.
3. Run the **release tagging check** (see "Releases and tags").
4. Work out where the project is in the scrum cycle from the newest sprint file's `Status` and the handoff, and continue from there.
   If the status is `Planned`, the plan is waiting for approval: do not start work.

## End of every session

For Jira projects, follow the checkpoint and handoff requirements in `docs/jira/WORKFLOW.md`,
including any pending/uncertain Jira updates. Do not mirror the board in a file.

For Markdown projects, before you stop working, whenever a sprint branch exists:

1. Add a row to the sprint file's **Checkpoints** table.
2. Rewrite `docs/HANDOFF.md` so another agent, in any tool, can carry on without asking.
3. Record any new decisions in `docs/DECISIONS.md` and any new problems in `docs/KNOWN_ISSUES.md`.
4. Commit `docs: sprint NN checkpoint` on the sprint branch and push.

When no sprint branch exists, skip this: the newest sprint file's status already says where things stand.
<!-- END FIXED: session-start -->

<!-- BEGIN FIXED: agent-rules -->
## Rules for agents

- Only do work that belongs to an approved sprint or delivery item, or that the user asks for directly.
  In Jira mode, record and respect the issue and approved scope.
- New ideas, bugs or improvements you notice go into `docs/scrum/IDEAS.md` in Markdown mode, or Jira as Proposed issues in Jira mode.
  Do not build them unasked.
- Ask the user before: adding a new dependency that was not in the sprint plan, deleting files you did not create in this sprint,
  changing public interfaces, changing build or CI setup, changing Jira administration or approved scope,
  or anything that cannot be undone.
- Ask only when a choice materially affects scope, what the user sees, security, stored data, or the spec.
  Otherwise choose the simplest option that follows the spec and this file, record it as a decision with Author `Agent`, and carry on.
- `docs/SPEC.md` is authoritative. Never silently build something different from it: record a decision and update the spec in the same change.
- Never fake completion. Do not stub, mock or hard-code something so it only looks done. If it cannot be done properly,
  split it, keep what works, and report exactly what is missing.
- Report anything you could not check (a missing toolchain, no network, a UI you cannot see) in `docs/KNOWN_ISSUES.md`
  and in your summary. In Jira mode report product bugs in Jira and local environment limitations in KNOWN_ISSUES.md.
  Never claim a check passed unless you ran it and saw it pass.
- Preserve history: add dated notes instead of erasing decisions, review outcomes, estimates or acceptance criteria.
- Never commit secrets, keys, tokens, passwords or `.env` files.
- Never commit to `main` or, for the container profile, `development`. Never force-push `main` or any `sprint/` or `delivery/` branch (or protected `development`). Never rewrite history that has been pushed.
- Never delete, move or rename an existing git tag.
- Never add AI attribution to commits, PRs or files. No `Co-Authored-By` trailers, no "Generated with" lines, no emoji signatures.
  Commits and PRs must look like the user wrote them.
- Prove your work by running it. Run tests, the formatter and the linter before every squash merge. Never claim something works without having run it.
- If you break one of these rules by accident, stop and tell the user exactly what happened.
- Before planning or starting a sprint, read `docs/LESSONS.md` and avoid every pitfall listed there.
<!-- END FIXED: agent-rules -->

<!-- BEGIN FIXED: scrum -->
## Planning process

For registry-publishing Docker projects, apply the container profile first: sprint/delivery branches
start from development; implementation PRs target development; a separate approved development-to-main
promotion PR triggers a stable build only when the version increases. Complete the chosen Markdown/Jira planning steps with those
substitutions. Development CI publishes the configurable prerelease channel, not latest. An issue
is Done after verified development merge and successful prerelease publication, not before.
See `docs/docker/WORKFLOW.md` for versioning and release overrides.

Jira projects use `docs/jira/WORKFLOW.md` for Scrum or Kanban; Jira alone owns live planning,
issue tracking and release status. Do not create IDEAS.md, BACKLOG.md, KANBAN.md or SPRINT_TEMPLATE.md
in Jira mode. The following Scrum process applies to Markdown projects only.

### Scrum process

All planning lives in `docs/scrum/`:

- `IDEAS.md` — raw ideas from the user, unsorted.
- `BACKLOG.md` — what each item is: description, acceptance criteria, priority, estimate. No status.
- `KANBAN.md` — where each item stands. The only place status is recorded. Every item is on the board exactly once.
- `SPRINT_TEMPLATE.md` — the layout every sprint file is copied from.
- `sprints/sprint-NN.md` — one plan, log, review and retro per sprint (two-digit number: `sprint-01.md`, `sprint-02.md`).

Keep the board current: move an item's row the moment its state changes, and commit the move with the work it belongs to.
Ideas and backlog changes that come up while no sprint branch exists are written down and committed
with the next sprint's plan.

### 1. Backlog

When the user gives ideas (in chat or in `IDEAS.md`):

1. Turn each idea into one or more items in `BACKLOG.md` using the item format in that file, meeting its
   **Definition of Ready**, with a story point estimate. Split any item estimated at 13 points or more before it becomes Ready.
   If an idea is not covered by `docs/SPEC.md`, also propose the spec change and a `Proposed` decision for it.
2. New items get the next free `B-` ID (`B-001`, `B-002`, ...). IDs are never reused or renumbered.
3. The item title is a short noun phrase naming the feature or fix (`Login page`, `Crash on empty export`).
   It becomes the branch name and the commit title, so write it carefully.
4. Add each new item to **Proposed** on `KANBAN.md`, and mark the processed ideas in `IDEAS.md` with the IDs they became.
5. **Stop and show the user the new and changed items. Wait for approval.** Move approved items to **Ready**, in priority order,
   and mark any approved spec change and its decision `Accepted`. Move rejected items to **Dropped** with the user's reason,
   or to **Deferred** if the user wants them kept for later.

### 2. Sprint planning

1. Create the sprint branch from the latest `main`: `git switch main && git pull && git switch -c sprint/NN-<summary>`.
   If the previous sprint was merged into `main` without a release, set its `Status` to `Merged` as part of this plan.
2. Pick **Ready** items in priority order until the sprint's points reach its capacity: the average points completed in the
   last three sprints, or about 20 points until there are three. Never pull in an item estimated at 13 points or more; split it first.
   Items still in **Verify** from earlier sprints that the user has now checked move to **Done** first.
3. Copy `docs/scrum/SPRINT_TEMPLATE.md` to `docs/scrum/sprints/sprint-NN.md` and fill everything above the line:
   goal, traceability, what is carried in (unfinished items and the last retro's improvement actions), what is not in this sprint,
   items, acceptance criteria, risks, new dependencies, the expected version bump and the verification commands.
   `NN` is the next number after the newest file in `sprints/`.
   Put every open question the plan depends on in **Plan decisions for the user**, each with your recommendation.
4. Move the chosen items to **Sprint planned** on `KANBAN.md`. Set the sprint `Status` to `Planned`.
5. Commit on the sprint branch: `docs: sprint NN plan` (bullet body as normal). Push the sprint branch.
6. **Stop and show the user the plan. Do not write any code until the user approves it.**
   If they ask for changes, update the plan, commit `docs: sprint NN plan changes`, and ask again.
7. On approval, add a decision to `docs/DECISIONS.md` (for example `Sprint 04 plan approved; S04-Q1 to S04-Q3 as recommended`,
   Author `User`), record its ID and the date in the sprint file, set `Status` to `In progress`, and commit `docs: sprint NN approved`.

### 3. Working the sprint

For each sprint item, in the planned order:

1. Move the item to **In progress** on `KANBAN.md` and commit `docs: sprint NN progress` on the sprint branch.
2. Create a local task branch from the sprint branch: `git switch sprint/NN-<summary> && git switch -c <type>/<item-title-kebab>`.
3. Do the work. Commit as often as you like on the task branch (titles still use `<type>: <title>`; body optional).
4. Make sure the item meets the **definition of done** (below).
5. Squash merge it into the sprint branch with a commit message in the exact format under "Commits":

   ```
   git switch sprint/NN-<summary>
   git merge --squash <type>/<item-title-kebab>
   git commit -F <message-file>
   git branch -D <type>/<item-title-kebab>
   git push
   ```

   Always write the message yourself with `-F` or `-m`. Never keep git's default squash message.
6. Move the item to **Verify** with what still needs checking, and fill its **Evidence of done** in the sprint file
   (the tests, commands or results that prove it).
   Commit `docs: sprint NN progress`. (Bookkeeping commits like this go straight on the sprint branch; code never does.)

If an item cannot continue without a decision from the user, move it to **Blocked / needs decision** with the exact question,
ask the user, and work on the next item meanwhile. If an item turns out much bigger than planned, ask whether to split it or carry it over.

Task branches stay local. Only `main` and `sprint/` branches are pushed.

### Definition of done

This definition is shared by both backends; in Jira mode read the criteria from the issue.

An item may leave **In progress** only when all of these are true:

- Every acceptance criterion in the sprint file (Markdown) or Jira issue (Jira) is met, as far as the agent can check it.
- New or changed behaviour has tests, and a bug fix has a test that fails without the fix (where the project has tests).
- The full test suite, formatter and linter pass.
- Public functions, classes and modules you added or changed have doc comments.
- `README.md` is updated if a user would notice the change.
- `docs/SPEC.md`, `docs/DECISIONS.md` and `docs/KNOWN_ISSUES.md` are updated wherever the work changed or found something.
- There is no debug output, commented-out code, or `TODO` without a backlog ID.

### 4. Sprint review

When every sprint item is in **Verify**, **Blocked**, or explicitly carried over:

1. Set the sprint `Status` to `In review`.
2. Fill the review section of the sprint file by actually checking each point:
   - Each item against each of its acceptance criteria, by running the project or tests, not by reading code.
   - Full test suite, formatter and linter on the sprint branch.
   - `git diff main...HEAD`, read in full, for style rules, leftover debug code, secrets and security problems (see "Security").
   - Security audit command from "Commands".
   - Branch and commit history (`git log --oneline main..HEAD`) against the git rules in this file.
   - `KANBAN.md` matches reality: every sprint item is in the right table.
3. For each problem found: fix it on a `fix/<title>` task branch and squash merge it like any other item, then check again.
4. Move each item that passed every check to **Done** with the sprint number (container profile: defer Done until development merge and verified prerelease CI). Items with a check only the user can do
   (real hardware, a packaged build, how something looks) stay in **Verify** with exact steps for the user.
5. Unfinished items go back to **Ready** and are listed under "Carried over".
6. Checks that could not run in this environment are listed in the review and recorded in `docs/KNOWN_ISSUES.md`.
7. The review passes only when every check the agent can run passes. Record the outcome and date in the sprint file:
   `Accepted`, or `Accepted with items left to verify` when some items are waiting on the user. Fill in the points completed
   (items in Done or Verify), which sets the capacity for later sprints. Exception: container projects count only verified
   Done points after development merge and successful prerelease CI; record the reconciliation on the next approved branch.
   If an acceptance criterion had to be weakened, that needs a decision the user approved; never weaken one quietly.

### 5. Retrospective

Right after the review passes:

1. Fill the retro section of the sprint file: what worked, what did not, and **improvement actions** with an owner.
   Open improvement actions are carried into the next sprint's plan.
2. Add every pitfall and lesson worth remembering to `docs/LESSONS.md`, using the format in that file.
   A lesson is anything a future agent would get wrong again without being told (a tricky API, a flaky test,
   a command that needs a flag, a wrong assumption about the code).
3. Commit `docs: sprint NN review and retro`.

### 6. Release prep

1. Decide the version bump using "Versioning". If nothing user-facing changed, skip the bump and say so in the sprint file.
2. Update the version in the place listed under "Project", and add a section to `CHANGELOG.md`.
3. Commit `chore: release vX.Y.Z` with a bullet body. Push.
4. Set the sprint `Status` to `Ready to merge`, commit `docs: sprint NN ready to merge`, push.

### 7. Hand-off

1. Give the user the final summary in chat (format under "Sprint summary"). List every item still in **Verify**
   with its steps, and every item in **Blocked** with its question, under "Needs your attention".
2. Open the pull request from `sprint/NN-<summary>` into `main` using "Pull requests". If you cannot open PRs, give the user the title and body to paste.
3. Stop. The user reviews and merges the PR themselves with a merge commit. Never merge it yourself.
<!-- END FIXED: scrum -->

<!-- BEGIN FIXED: git -->
## Branches

For container publishing = registry, the two long-lived branches and merge destinations defined in
`docs/docker/WORKFLOW.md` replace the table's main-only integration rules. The user merges both the
integration PR to development and the promotion PR to main. Never commit directly to development
or main (except initial setup), force-push either branch, or delete a protected branch. Review the
integration diff against development; review promotion against main. Otherwise use this table:

| Branch | Comes from | Merges into | How | Pushed |
| --- | --- | --- | --- | --- |
| `main` | — | — | — | yes |
| `sprint/NN-<summary>` | `main` | `main` | PR, merge commit, by the user only | yes |
| `delivery/NN-<summary>` (Jira Kanban) | `main` | `main` | PR, merge commit, by the user only | yes |
| `<type>/<title>` (Markdown) / `<type>/<JIRA-KEY>-<title>` (Jira) | sprint/delivery branch | sprint/delivery branch | squash merge, by the agent | no |

- `NN` is the two-digit sprint or delivery number, the same as its evidence record. Jira sprint IDs need not match NN.
- `<summary>` and `<title>` are lowercase kebab-case, at most 5 words: `sprint/07-login-and-accounts`, `feat/login-page`, `fix/crash-on-empty-export`.
- The task branch name is the backlog item title in kebab-case. In Jira mode prefix it with the exact uppercase issue key; the key does not count toward the five-word title limit.
- Task branch types are the same as commit types: `feat`, `fix`, `refactor`, `perf`, `style`, `docs`, `test`, `build`, `ci`, `chore`.
- A task branch never lives inside the sprint or delivery name (`sprint/07-login/feat-x` is not allowed).

## Commits

Format (the scope is optional):

```
<type>(<scope>): <title>

- <past tense change>
- <past tense change>
```

Example:

```
feat: login page

- added login form with email and password fields
- added server-side validation for both fields
- changed header to show a sign-in link
```

Title rules:

- `<type>` is one of: `feat` (new feature), `fix` (bug fix), `refactor` (code change with no behaviour change),
  `perf` (faster or lighter), `style` (formatting only), `docs`, `test`, `build` (build system, dependencies), `ci` (CI configuration),
  `chore` (everything else, releases).
- `(<scope>)` is optional: a short lowercase name for the part of the project the change is in (`feat(auth): login page`).
  Use a scope when the project has clear areas, and reuse the same scope names; list them under "Project notes".
  Leave it out for changes that span the whole project.
- Add `!` before the colon for a breaking change: `feat!: new settings format`, `feat(api)!: new settings format`.
- `<title>` names the thing, it does not describe the action. Write `feat: login page`, not `feat: add login page`.
  For fixes, name the problem that was fixed: `fix: crash on empty export`.
- For squash commits of sprint or delivery items, the title is the backlog item title, lowercase except for proper nouns. In Jira mode suffix it with the exact Jira key, e.g. `feat: context folding (CAT-42)` (inside the 72-character limit); include keys in task-branch commits where practical.
- At most 72 characters. No period at the end.

Body rules:

- Required on every squash commit and every commit made on a sprint or delivery branch. The hook also requires a body on development. Optional on task-branch work commits.
- One blank line after the title, then a bulleted list using `- `.
- Each bullet starts with a lowercase past-tense verb: `added`, `changed`, `fixed`, `removed`, `moved`, `renamed`, `updated`.
- One change per bullet, no period at the end, no other text in the body.
- Mark breaking changes in a bullet ending with `(breaking)`.
- Write the message from the actual staged diff (`git diff --cached`), never from the task description.
  Do not describe files that are not part of the commit.

The `.githooks/commit-msg` hook checks this format. Keep it installed with `git config core.hooksPath .githooks`.
<!-- END FIXED: git -->

<!-- BEGIN FIXED: versioning -->
## Versioning

The project uses semantic versioning: `MAJOR.MINOR.PATCH`.

Registry-publishing projects follow `docs/docker/WORKFLOW.md` for candidate and prerelease
versions: development publishes a unique prerelease version and configurable channel alias;
main promotions publish that version and latest only if SemVer increases. A same-version main
merge skips the image build, push and release; a lower/invalid version fails. Internal-only work
does not force a bump. Development may still publish its prerelease without changing the source
version. Determine the candidate from release-worthy changes since the last stable release.

From `1.0.0` on, for each sprint or delivery batch:

- Any breaking change (`!` commits) → bump MAJOR, reset the others to 0.
- Otherwise, any `feat` → bump MINOR, reset PATCH to 0.
- Otherwise, any `fix` or `perf` → bump PATCH.
- Only `docs`, `test`, `style`, `refactor`, `build` or `chore` → no bump and no release.

Before `1.0.0` (`0.y.z`): breaking changes and features bump MINOR, fixes bump PATCH.
Moving to `1.0.0` is the user's decision only.

Pre-releases (`1.0.0-rc.1`, `1.0.0-rc.2`, ...) are used only when the user asks for them. Each sprint before the
real release bumps only the last number (`-rc.2` → `-rc.3`). Dropping the suffix is the user's decision.

`CHANGELOG.md` follows the format in that file: newest version first, with `Added`, `Changed`, `Fixed`, `Removed` sections
written for a user of the project, not a developer.

## Releases and tags

For non-container projects, the user merges sprint/delivery PRs, so tags are made after the merge, in a later session.
For registry-publishing projects, use the Docker profile's post-merge reconciliation instead
of the Markdown or Jira standalone tagging check: stable Git tag, GitHub release and Jira version
(if enabled) wait for confirmed stable main merge and published image/digest. Development builds
never create a stable Git tag or release.
For non-container Jira projects follow the release planning, prep and post-merge reconciliation in
`docs/jira/WORKFLOW.md` instead of the Markdown tagging check below. Only mark a Jira version
released once the matching GitHub release is confirmed and release gates pass.

**Release tagging check** (every session start):

1. `git fetch --all --tags`, then list existing tags: `git tag --list --sort=-v:refname`.
2. Read the versions in the `## [X.Y.Z]` (or `## [X.Y.Z-rc.N]`) headings of `CHANGELOG.md` on `origin/main` (`git show origin/main:CHANGELOG.md`).
3. For each version in the changelog with no matching `vX.Y.Z` tag, find the merge commit on `main` that brought it in:
   `git log origin/main --first-parent --merges --format="%H %s"`, and confirm that commit contains that version.
4. Create an annotated tag on that merge commit: `git tag -a vX.Y.Z <commit> -m "vX.Y.Z"`, then `git push origin vX.Y.Z`.
5. Create a GitHub release for the tag with that version's changelog section as the notes
   (for example `gh release create vX.Y.Z --title "vX.Y.Z" --notes-file <file>`).
6. Set the matching sprint file `Status` to `Released`. Since nothing is committed to `main`, make this change
   on the next sprint branch, as part of its `docs: sprint NN plan` commit.
7. If you cannot push tags or create releases, give the user the exact commands to run instead.

Never create a tag that already exists, and never touch a tag that is not in `vX.Y.Z` or `vX.Y.Z-<pre-release>` form.
List any odd tags for the user instead. Mark GitHub releases of pre-release versions as pre-releases (`gh release create --prerelease`).
<!-- END FIXED: versioning -->

<!-- BEGIN FIXED: pull-requests -->
## Pull requests

For registry-publishing Docker projects, implementation PRs come from sprint/delivery branches
into development; stable promotion PRs come only from development into main. The user personally
merges both. Include CI build, channel, image/digest and promotion evidence as applicable.

For other projects, PRs into `main` come only from `sprint/NN-<summary>` or Jira Kanban `delivery/NN-<summary>`, opened by the agent after review passes, merged by the user.

**Title:** `Sprint NN: <Sprint goal in title case> (vX.Y.Z)`.
For Jira Kanban use `Delivery NN: <Goal in title case> (vX.Y.Z)`. Leave out the version in brackets if there is no release. Example: `Sprint 03: Login and Accounts (v1.3.0)`.

**Body:** use `.github/pull_request_template.md` exactly. Fill every section; write `None` for an empty section, never delete one.
Remove the template's guidance comments.
For Jira projects list all associated Jira keys and links in the template and link the PR in each issue. Write in plain, short sentences. No emoji, no marketing language, no AI attribution.

## Sprint summary

The summary given to the user in chat at hand-off (use Delivery NN in Kanban; include Jira board/sprint and issue links in Jira mode):

```
Sprint NN — <goal> is ready for your review.

Version: vX.Y.Z (or: no release)
Done: <n> items — <comma-separated item titles>
Carried over: <items, or none>
Review: all checks passed
Lessons added: <count, one-line gist each>
Needs your attention: <items to verify with steps, blocked items with questions, or nothing>

PR: <link or "text below to paste">
```
<!-- END FIXED: pull-requests -->

<!-- BEGIN FIXED: style -->
## Code style

### Braces

Every block uses braces, and every opening brace goes on its own line, lined up with the statement that starts the block.
`else`, `else if`, `catch` and `finally` start on a new line after the closing brace.

```
if (isReady)
{
    start();
}
else if (isWaiting)
{
    wait();
}
else
{
    stop();
}
```

- Always use braces, even for a one-line body.
- This applies to functions, classes, loops, `switch`, `try` and every other block.
- Exceptions are listed in the language section below, only where the language or its only formatter does not allow this style.

### Formatting

- 4 spaces per indent, never tabs (unless the language section says otherwise).
- Lines at most 120 characters.
- UTF-8, LF line endings, one newline at the end of every file, no trailing whitespace.
- One blank line between functions. No more than one blank line in a row.
- The formatter and linter configs in the repo are the final word. Run them; do not format by hand.

### Code

- Follow the naming conventions of the language (see the language section).
- Names say what something is or does. No single-letter names except loop counters and well-known math.
- Keep functions short and doing one thing. Prefer early returns over deep nesting.
- No magic numbers or strings: give them a named constant.
- Never swallow errors. Handle them, or pass them up with context.
- No commented-out code. No debug output left behind.
- `TODO` comments must name a backlog item: `TODO(B-012): handle expired tokens` in Markdown mode or `TODO(CAT-42): handle expired tokens` in Jira mode.
- Match the patterns already used in the project before adding a new one.
<!-- END FIXED: style -->

<!-- BEGIN FILL: language-style -->
## Language rules

### C#

- Braces on their own line is the normal .NET style; `dotnet format` with the `.editorconfig` settings enforces it.
- Always use braces, even around a single statement.
- Classes, methods, properties, events and public fields: `PascalCase`. Interfaces start with `I`.
  Parameters and local variables: `camelCase`. Private fields: `_camelCase`. Constants: `PascalCase`.
- One type per file, named after the type. File-scoped namespaces (`namespace MyApp.Services;`).
- Nullable reference types on (`<Nullable>enable</Nullable>`). Treat warnings as errors.
- Every public type and member gets an XML doc comment (`/// <summary>`, `<param>`, `<returns>`, `<exception>`).
- Use `async`/`await` all the way down; never `.Result` or `.Wait()`.
- Use parameterized queries or an ORM; never build SQL with string interpolation.
- The version lives in the main `.csproj` (`<Version>X.Y.Z</Version>`), or in `Directory.Build.props` for multi-project solutions.
- Tests use xUnit in a separate `<Project>.Tests` project.
<!-- END FILL: language-style -->

<!-- BEGIN FIXED: docs -->
## Comments and documentation

- Every public function, method, class and module gets a doc comment in the language's normal format
  (docstrings, JSDoc, PHPDoc, XML doc comments, Doxygen, Go doc comments). Say what it does, its parameters,
  what it returns, and what errors it can raise.
- Every source file starts with a one-line comment saying what the file is for.
- Inline comments explain *why*, never *what*. If code needs a comment to explain what it does, rename or simplify it first.
- `README.md` follows the dev-standards README layout and is kept current at the end of every sprint.

### Project documents

| File | What it holds | Who updates it, and when |
| --- | --- | --- |
| `docs/SPEC.md` | What the project must do: requirements and acceptance criteria with IDs. Authoritative. | The agent, only with a decision, in the same change |
| `docs/DECISIONS.md` | Every decision and user approval, as `D-` entries | Whenever a decision is made |
| `docs/KNOWN_ISSUES.md` | Unresolved problems and environment limits (Markdown); local environment limitations and evidence references (Jira), as `K-` entries | As soon as a problem is found, and when it changes |
| `docs/LESSONS.md` | Landmines, pitfalls and dead ends | Every retrospective, and whenever something bites |
| `docs/HANDOFF.md` | Where the current work stands | End of every session on a sprint or delivery branch |
| `docs/scrum/` | Ideas, backlog, Kanban board, sprint plans (Markdown only) | See "Planning process" |
| `docs/jira/` | Mapping, workflow, dated evidence and migration audit (Jira only); no live board | See Jira workflow |
| `docs/docker/` | Registry-publishing profile and non-secret configuration (opt-in only) | See Docker workflow |
| `CHANGELOG.md` | What changed in each release, for users | Release prep |

Never delete history from these files. Mark things superseded, resolved or done, with a date.
<!-- END FIXED: docs -->

<!-- BEGIN FIXED: testing -->
## Testing

- Use the test framework listed under "Commands". Do not add a second one.
- Test behaviour, not implementation details.
- Name tests after the behaviour they check: `rejects empty password`, `test_rejects_empty_password`.
- Every bug fix comes with a test that fails without the fix.
- Never delete or weaken a failing test to make it pass. Fix the code, or ask the user.
- Tests must not need network access or real credentials.
<!-- END FIXED: testing -->

<!-- BEGIN FIXED: security -->
## Security

Assume other people will download and run this project.

- Secrets live in environment variables or ignored local config files. `.gitignore` covers `.env` and similar files.
  Commit an `.env.example` with placeholder values instead.
- Validate all input from users, files and the network at the boundary. Reject what is not expected.
- Use parameterized queries. Never build SQL, shell commands or file paths by joining strings with user input.
- Escape output for where it goes (HTML, shell, SQL, URLs).
- Never use `eval` or its equivalents on outside input.
- Use well-known libraries for crypto, auth and password hashing. Never write your own.
- Add dependencies only when they save real work, from well-known sources, with versions pinned by a lock file.
- Run the security audit command in every sprint review and fix or report every finding.
- Give files, processes and tokens the least access they need.
<!-- END FIXED: security -->

<!-- BEGIN FILL: notes -->
## Project notes

### Architecture invariants

- **Core must never reference Avalonia.** ViewModels live in `Shotlink.Core.ViewModels`; Desktop only wires UI.
- `DbContextOptions<ProductionContext>` is a registered **singleton**; ViewModels/Services create a short-lived `ProductionContext` per operation via `await using var context = new ProductionContext(_dbOptions)`. Never share a `DbContext` across operations/tasks.
- DB init uses the **migration pipeline** (`MigrateAsync`) — NOT `EnsureCreated`. Tests use `Migrate()` so the temp DB carries migration history; mixing `EnsureCreated` with `Migrate` raises "table already exists".

### Gotchas

- `FileEntry` identity = Guid matched by normalized absolute path (`Path.GetFullPath`). Re-scanning updates the row in place and preserves its Guid; do not create a new row. `SaveAsync` must distinguish existing vs. new entities.
- Delete behavior: `Shot -> ShotClip` **cascades**; `FileEntry -> ShotClip` is **Restrict** (delete linked clips explicitly, don't rely on cascade).
- Use `Shotlink.Core.Entities.Shot` for the EF entity.
- Test-only internals are exposed via `InternalsVisibleTo("Shotlink.Tests")` in `Shotlink.Core.csproj`; test helpers (`TestDatabase`, `FakeFfprobe`, `TempFolder`) live in `tests/Shotlink.Tests/Helpers/`.
- `FileScannerService` is a stateless singleton; ffprobe runs as an external process (30s/file timeout), and a per-file ffprobe failure returns null metadata without aborting the scan.
- DB lives at `%APPDATA%/Shotlink/shotlink.db`; recent-project history at `%APPDATA%/Shotlink/recent-projects.json`. DB is created lazily, not at startup.

### Standards rollout

- C# style enforcement and warnings as errors wait until after 1.0 (SHOT-65, D-003). Until then, follow the style in new
  code, do not reformat the whole codebase, and do not treat `dotnet format --verify-no-changes` as a merge gate.
- The tags `1.0.0-rc.1`, `1.0.0-rc.2` and `1.0.0-rc.3` have no `v` and count as released. Never create `v1.0.0-rc.*`
  duplicates of them. New tags use `vX.Y.Z`.
- The AI development disclosure in `README.md` stays.

### Releases

- Published GitHub releases are immutable. Attach the ZIP, checksum and source archive to a draft, check it, then publish.
- Never squash a pull request that holds a tagged commit.
- Use the [release review guide](docs/release-review.md), [release plan](docs/v1-public-release.md),
  [release gates](docs/release-gates.md), [Windows acceptance checklist](docs/v1-manual-test-checklist.md) and
  [candidate evidence](docs/v1-release-evidence.md).
<!-- END FILL: notes -->
