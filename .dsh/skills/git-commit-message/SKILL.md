---
name: git-commit-message
description: Generate a Git commit message for the entire current tracked working-tree diff (staged + unstaged; untracked ignored), informed by PROJECT_CONTEXT.md. Returns only a fenced code block and never changes repository state.
whenToUse: When the user asks for a commit message, commit summary, or "what should this commit say" based on the current changes.
---

## Purpose
Produce a single commit message that summarizes the complete set of **tracked** changes currently staged and unstaged in the working tree. This is a read-only task — it must never alter repository state.

## Hard constraints (do not violate — check first)
- Never run `git commit`, `git add`, `git reset`, `git stash`, `git commit --amend`, or any command that stages, commits, rewrites, stashes, or otherwise changes tracked state.
- Never create, move, delete, or edit any file, including `PROJECT_CONTEXT.md`.
- Your only output is the commit message inside a single fenced Markdown code block (see Output). No explanations, commentary, or text outside the code block.

## Steps
1. Inspect the **entire** tracked diff across the whole repository — do not limit yourself to files open in the editor, mentioned in chat, or already in context.
   - Unstaged changes: `git diff`
   - Staged changes: `git diff --cached` (alias `--staged`)
   - Combined view: `git diff HEAD` covers staged + unstaged together. If the repo has no commits yet (no HEAD), fall back to `git diff --cached` plus `git diff`.
   - Combine the staged and unstaged views so every tracked change is represented.
2. Ignore untracked files completely. `git diff`/`git diff --cached` already omit them — do not add `--untracked`, do not read `git status --porcelain` untracked output, and do not inspect untracked files any other way.
3. Read `PROJECT_CONTEXT.md` at the project root **before** analyzing the changes. Use it to understand the project's purpose, current development goals, relevant architectural decisions, and the reasoning behind the implementation.
4. Analyze the code changes together with `PROJECT_CONTEXT.md` to capture both what changed and why. Use that understanding to write a title that communicates the underlying **purpose** of the work, not merely the files that were edited.
5. Choose one commit type from the conventional set based on the overall change: `feature`, `fix`, `refactor`, `docs`, `style`, `test`, `chore`, or `perf`. Base it on the change as a whole, not on individual hunks.
6. Write the title in this exact format:

   `type: Past-tense description of the change`

   Examples:
   - `fix: Fixed a minor bug in the main window`
   - `feature: Added a new button to import lists`
   - `refactor: Simplified project loading and database handling`

7. Separate the title and body with **exactly one blank line**.
8. Write the body as a bulleted list using hyphens (`-`). Each bullet should describe a meaningful change, implementation detail, or improvement.
9. Use **past tense throughout** the entire message — the title and every bullet. Prefer words like `Added`, `Updated`, `Fixed`, `Removed`, `Improved`, `Implemented`, and `Replaced`. Never use present-tense or imperative wording such as `Adds`, `Fix`, `Update`, or `Improve`.
10. Keep the message concise but informative. Avoid redundant bullets, unnecessary implementation minutiae, and vague descriptions.

## Output
Return exactly one fenced Markdown code block containing only the commit message — the title, one blank line, then the body. Nothing else.

Example:

```text
feature: Added support for importing lists

- Implemented list import functionality and integrated it into the main window
- Added validation to handle invalid input and prevent incomplete imports
- Updated the project workflow to support the new import process
```
