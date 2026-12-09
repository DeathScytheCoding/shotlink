# Shotlink Project Kanban

> Keep this planning folder. It contains the project roadmap and release planning records.
>
> This board tracks the backlog in [shotlink-roadmap.md](shotlink-roadmap.md). Move an item by cutting its row from one status table and pasting it into another. Update the roadmap when scope or acceptance criteria change.

## Ready

| ID | Backlog item | Detail |
|---|---|---|
| V1-02 | Search linked clips by filename | Identify the matching shot and clip. |
| V1-04 | Filter shots with missing media | Add a Missing-Media checkbox to the same dropdown; identify unavailable linked clips. No separate control. |
| V1-05 | Show per-shot linked clip count | Update after link/unlink and project reload. |
| V1-07 | Open a linked clip's containing folder | Use resolved path; report unavailable clips clearly. |
| V1-08 | Optional preferred-take marking | Decide scope; must remain optional and persist. |
| V1-09 | Optional per-clip note | Confirm need; persist and include in project/manifest. |
| V1-10 | Add “Relink Missing Media” action | Relink without replacing clip identity or shot links. |
| V1-11 | Preview relink matches | Show matches, unmatched, ambiguous; require choice for ambiguity. |
| V1-12 | Refresh metadata after relink | Update path, availability, size, metadata; preserve associations. |
| V1-13 | Explain project file versus source media | Clarify `.shotlink` stores organization data and paths; media stays external. |
| V1-14 | Document a safe manual project backup | Explain backing up project file and media separately. |
| V1-15 | Publish the JSON manifest schema | Document version, fields, paths, missing status, ordering; add example. |
| V1-16 | Explain Copy to Folders behavior | Document layout, collision naming, missing/copy error reporting. |
| V1-17 | Document FFprobe setup and fallback | Explain bundling status, PATH/`FFPROBE_PATH`, metadata fallback. |
| V1-18 | Correct README product and export claims | Organizer-first, Windows-only v1, supported exports; remove EDL/cross-platform claims. |
| V1-19 | Distinguish the two export workflows | Explain manifest vs media copy; neither creates a native timeline. |
| V1-23 | Define Windows v1 distribution | Choose installer/portable, publish config, identity/version, upgrade behavior. |
| V1-24 | Smoke-test first run and upgrade | Fresh install, create project, restart, upgrade while preserving user data. |
| V1-25 | Set release version from one source | Avoid stale hardcoded version values. |
| V1-26 | Surface a visible Delete Shot action | Delete is implemented (Edit menu + Delete key via ShotListViewModel.DeleteShotAsync) but not discoverable; add a visible Delete Shot button in the shot-list toolbar. |
| V1-27 | Fix new/imported shots hidden until a filter is toggled (bug) | Show all shots by default after import/add/load; filters only narrow. Regression tests. |
| V1-28 | Fix video player not replaying after end (bug) | Play after end restarts; play after seeking back resumes. |
| V1-29 | Linked/unlinked indicator on Link-page media files | Gray/red to green dot or icon; updates on link/unlink and reload; not color-only. |
| V1-30 | Filter media files by linked/unlinked | Multi-select dropdown like the shot filter; ANDs with search. |
| V1-31 | Remove button for media files on Link page | Confirm; delete linked clips explicitly; never delete disk files. |
| V1-32 | Media browser tab | Browse folders, preview in player, add to project media; no duplicates by path. |
| FUT-01 | Add Linux build and support | Future target after packaging, playback, dialogs, migrations validated. |
| FUT-02 | Add AAF export | Select target NLE/version and validate representative imports. |
| FUT-03 | Revisit DaVinci Resolve DRB export | Resume with repeatable import validation for a named Resolve version. |
| FUT-04 | Add other NLE interchange formats | Select based on demand and validate named editor versions. |
| FUT-05 | Add keyboard shortcuts | Search, navigation, linking/unlinking, shot movement; respect text input. |
| FUT-06 | Add safe batch clip operations | Multi-select and batch operations with preview/recovery. |
| FUT-07 | Add proxy generation | Define codec, destination, relinking, and storage controls first. |
| FUT-08 | Add timeline editing | Reassess only if product direction expands. |
| FUT-09 | Add cloud collaboration and permissions | Define sync, conflicts, accounts, and permissions first. |
| FUT-10 | Add automatic updates | Decide distribution channel and signing/update strategy. |

## In progress

| ID | Backlog item | Detail |
|---|---|---|
| — | Nothing currently tracked | Move an item here when implementation begins. |

## Blocked / needs decision

| ID | Backlog item | Blocker or decision |
|---|---|---|
| — | Nothing currently tracked | Record the specific blocker or decision needed. |

## Verify

| ID | Backlog item | Verification needed |
|---|---|---|
| SH-13 | Validate video preview player | Real playback, seek, volume, lifecycle, representative Windows footage. |
| SH-14 | Validate Transfer page clip details | Compare duration, resolution, codec, and size with source/FFprobe. |
| SH-15 | Validate project save/reopen and portability | Close/reopen and relocate project/media scenarios. |
| V1-06 | Preserve and edit shot order | Implemented 2026-12-09 (arrows, `Shot.Order` + migration 005, exports). Manually check: arrows enabled/disabled at the ends on all three pages, order survives close/reopen, and both exports follow it. |
| V1-20 | Run end-to-end editor workflow acceptance | Record Windows environment and outcomes across full workflow and exports. |
| V1-21 | Verify video player on real media | Include unsupported/missing media behavior and known limitations. |
| V1-22 | Verify Transfer page metadata | Check representative files and missing metadata presentation. |

## Done

| ID | Backlog item | Evidence / notes |
|---|---|---|
| SH-01–SH-12 | Implemented organizer, project, media, and export features | See shipped feature inventory in the roadmap for exact scope. |
| SH-16–SH-21 | Implemented visual design, migrations, and logging | See shipped feature inventory in the roadmap. |
| V1-01 | Search shots by name and notes | Implemented and manually verified on Windows. Case-insensitive filter over Name OR Notes, preserves CreatedAt order, clears to restore the full list, "No shots found." state shown when nothing matches. Build clean (0 errors, 2 pre-existing AVLN3001), tests 233/233. |
| V1-03 | Filter shots by status (multi-select dropdown) | Implemented and manually verified on Windows (2026-11-21). A DropDownButton to the right of the search box offers Missing / Incomplete / Complete checkboxes (any combination active, ANDs with the name/notes search, no selection shows all). UI: button content shows a "Filter" label; each MenuFlyout option is a colored pill header (rounded Border with the status badge color — Missing red, Incomplete amber, Complete green, matching StatusToBadgeBrushConverter RGB values) with white centered status text. Writable ShowMissing/ShowIncomplete/ShowComplete bound two-way to the pill checkboxes. Per-status counts derive from the live Shots collection and notify on collection change + after link/unlink. Applied to all three pages. Build clean (0 errors, 2 pre-existing AVLN3001), tests 240/240. |
