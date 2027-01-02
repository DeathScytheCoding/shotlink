# Shotlink — Specification

| | |
| --- | --- |
| **Purpose** | The source of truth for what this project is, what it must do, and how we know it works |
| **Version** | 1.1 (D-006, D-010, D-012, D-013) |
| **Date** | 2027-01-01 |
| **Status** | In development |

## How to use this document

- This document is authoritative. If work needs to differ from it, do not silently diverge: record the decision in
  [DECISIONS.md](DECISIONS.md) and update this document in the same change.
- Requirement keywords: **MUST** (required), **SHOULD** (expected; may be deferred with a logged reason), **MAY** (optional).
- Every requirement has an ID (`F-1`, `NF-2`, `AC-3`) so work items, tests and decisions can refer to it.
- Anything marked **[LATER]** is out of scope for now. Do not build it, but do not make choices that block it.
- Raise the version and date in the table above whenever requirements change, and name the decision that changed them.

## 1. Objective

Shotlink bridges filming and editing by connecting a shot list to real media files. Editors use it to find clips in
shot order without searching folders by hand and to review which planned shots still need footage. A shot may have
several useful clips. Take-based workflows may distinguish takes, but the workflow must not require it.

### 1.1 Users

Editors and filmmakers working on Windows.

### 1.2 Non-goals

- Native editor timelines or bins, and editor handoff in 2.0
- Editing video. Cutting copies of linked time ranges for Copy to Folders (2.0) is not editing; source footage stays untouched

## 2. Functional requirements

| ID | Requirement | Level |
| --- | --- | --- |
| F-1 | Create, edit, delete, reorder and import (CSV) shots with notes and a minimum clip count | MUST |
| F-2 | Add local video files and link several clips to a shot | MUST |
| F-3 | Show coverage per shot and search and filter shots and media | MUST |
| F-4 | Save and reopen `.shotlink` projects and relink moved media without losing links | MUST |
| F-5 | Export the JSON manifest and Copy to Folders, both in shot order | MUST |
| F-6 | Preview video when VLC is installed, and read metadata when FFprobe is available | SHOULD |

## 3. Non-functional requirements

| ID | Requirement | Level |
| --- | --- | --- |
| NF-1 | Runs on Windows 11 25H2 or newer (x64); Windows 10 22H2 is best effort | MUST |
| NF-2 | Never modifies or deletes source footage | MUST |
| NF-3 | Failures and cancellation keep links, shot order and prior project versions recoverable | MUST |
| NF-4 | A received project needs approval before its media locations are accessed | MUST |

## 4. Acceptance criteria

| ID | Criterion | Proves |
| --- | --- | --- |
| AC-1 | A created or imported shot list keeps its order after close and reopen | F-1, F-4 |
| AC-2 | A file linked to a shot updates the shot's coverage status | F-2, F-3 |
| AC-3 | Relinking moved media keeps every shot link | F-4 |
| AC-4 | Both exports follow shot order and report missing files | F-5 |
| AC-5 | Without VLC or FFprobe, linking and exporting still work | F-6 |
| AC-6 | The packaged app passes the [Windows checklist](v1-manual-test-checklist.md) | NF-1 to NF-4 |

## 5. Architecture

`Shotlink.Core` holds entities, services and view models and never references Avalonia. `Shotlink.Desktop` wires the
UI. Projects are SQLite databases upgraded through EF Core migrations. See `AGENTS.md` for the invariants.

## 6. Later

- **[LATER]** 2.0: preferred take, per-clip notes, batch clip operations with undo, keyboard shortcuts
- **[LATER]** 2.0: link time ranges of a clip to shots, and have Copy to Folders cut each range into its shot's
  folder with a user-installed FFmpeg. One shot can hold several ranges of one file.
  Ranges are stream-copied by default, starting on the in point or the last full frame before it, with an optional
  exact setting that re-encodes and takes optional FFmpeg parameters. Those MUST NOT overwrite source media or write
  outside the shot's folder
- **[LATER]** Linux, AAF, DaVinci Resolve DRB and other interchange formats, proxies, timeline editing, cloud
  collaboration, automatic updates
