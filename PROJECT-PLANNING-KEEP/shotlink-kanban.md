# Shotlink Project Kanban

> Keep this planning folder. It contains the project roadmap and release planning records.
>
> This board tracks the backlog in [shotlink-roadmap.md](shotlink-roadmap.md). Move an item by cutting its row from one status table and pasting it into another. Update the roadmap when scope or acceptance criteria change.

## Ready

| ID | Backlog item | Detail |
|---|---|---|
| V1-08 | Optional preferred-take marking | Decide scope; must remain optional and persist. |
| V1-09 | Optional per-clip note | Confirm need; persist and include in project/manifest. |
| V1-23 | Define Windows v1 distribution | Choose installer/portable, publish config, identity/version, upgrade behavior. |
| V1-24 | Smoke-test first run and upgrade | Fresh install, create project, restart, upgrade while preserving user data. |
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
| V1-02 | Search linked clips by filename | Implemented 2026-12-10: search also matches linked clip file names; the row shows 'Matching clip: <names>'. Manually check on all three pages. |
| V1-05 | Show per-shot linked clip count | Already present: each shot row shows '{N} clip(s)', updated on link/unlink and reload. Confirm visually. |
| V1-26 | Surface a visible Delete Shot action | Implemented 2026-12-10: Delete button on Shot page toolbar, Delete Shot on Link page toolbar; Edit menu/Delete key now confirm via ConfirmDialog. Check the dialog and that media files are untouched. |
| V1-27 | Fix new/imported shots hidden until a filter is toggled (bug) | Fixed 2026-12-10: Shots.CollectionChanged re-runs SearchShots. Repeat: new project, import CSV, add shot; shots show immediately on all pages. |
| V1-28 | Fix video player not replaying after end (bug) | Fixed 2026-12-10 (untestable without LibVLC): Play and seek after end reload the clip. Play a short clip to the end, press Play; seek back after end. |
| V1-29 | Linked/unlinked indicator on Link-page media files | Implemented 2026-12-10: green dot + 'Linked' / gray dot + 'Unlinked' on Link-page media rows; updates on link/unlink/reload. |
| V1-30 | Filter media files by linked/unlinked | Implemented 2026-12-10: media search box + Linked/Unlinked filter dropdown on Link page; ANDs together. |
| V1-31 | Remove button for media files on Link page | Implemented 2026-12-10: Remove button on Link page, confirms, deletes links explicitly, never deletes disk files. Check shot statuses update. |
| V1-04 | Filter shots with missing media | Implemented 2026-12-10: 'Has missing media' checkbox in the status filter dropdown (all pages); rows show '⚠ Missing media' and '(file missing)' per clip on the Link page. Check with a moved/renamed media file. |
| V1-07 | Open a linked clip's containing folder | Implemented 2026-12-10: 'Folder' button on each linked clip (Link page) opens Explorer with the file selected; missing files show a status message instead. Check in Explorer. |
| V1-10 | Add “Relink Missing Media” action | Implemented 2026-12-10: 'Relink Missing…' button on Link page; pick a folder, matches by file name (recursive); identity and shot links preserved. Try after moving media. |
| V1-11 | Preview relink matches | Implemented 2026-12-10: RelinkDialog lists matched (preselected), ambiguous (must choose) and not-found files; cancel changes nothing. |
| V1-12 | Refresh metadata after relink | Implemented 2026-12-10: after relink the path, relative hint, size and mtime update and ffprobe metadata is refreshed. Check duration/resolution fill in (needs ffprobe). |
| V1-13 | Explain project file versus source media | Documented 2026-12-10 in README ('The project file versus your media'). Proofread. |
| V1-14 | Document a safe manual project backup | Documented 2026-12-10 in README ('Safe backups'). Proofread. |
| V1-15 | Publish the JSON manifest schema | Documented 2026-12-10 in docs/manifest-schema.md with example. Compare against a real export. |
| V1-16 | Explain Copy to Folders behavior | Documented 2026-12-10 in docs/copy-to-folders.md. Proofread. |
| V1-17 | Document FFprobe setup and fallback | Documented 2026-12-10 in docs/ffprobe.md (not bundled; FFPROBE_PATH then PATH). Confirm intended bundling decision. |
| V1-18 | Correct README product and export claims | README rewritten 2026-12-10: organizer-first, Windows-only v1, EDL/cross-platform claims removed. |
| V1-19 | Distinguish the two export workflows | Documented 2026-12-10 in README Exports table (manifest vs media copy; neither is a timeline). |
| V1-25 | Set release version from one source | Implemented 2026-12-10: Directory.Build.props <Version>; About dialog reads the assembly version. About also now explains project file vs media (V1-13). Open Help > About. |
| V1-32 | Media browser tab | Implemented 2026-12-10 (UI untested by me): new Media tab (Browse…, Up, double-click folders, select a video to preview in the player window, Add to Project; files already in the project are badged 'In project'). Check preview switching between Link and Media tabs, and adding the same file twice. |

## Done

| ID | Backlog item | Evidence / notes |
|---|---|---|
| SH-01–SH-12 | Implemented organizer, project, media, and export features | See shipped feature inventory in the roadmap for exact scope. |
| SH-16–SH-21 | Implemented visual design, migrations, and logging | See shipped feature inventory in the roadmap. |
| V1-01 | Search shots by name and notes | Implemented and manually verified on Windows. Case-insensitive filter over Name OR Notes, preserves CreatedAt order, clears to restore the full list, "No shots found." state shown when nothing matches. Build clean (0 errors, 2 pre-existing AVLN3001), tests 233/233. |
| V1-03 | Filter shots by status (multi-select dropdown) | Implemented and manually verified on Windows (2026-11-21). A DropDownButton to the right of the search box offers Missing / Incomplete / Complete checkboxes (any combination active, ANDs with the name/notes search, no selection shows all). UI: button content shows a "Filter" label; each MenuFlyout option is a colored pill header (rounded Border with the status badge color — Missing red, Incomplete amber, Complete green, matching StatusToBadgeBrushConverter RGB values) with white centered status text. Writable ShowMissing/ShowIncomplete/ShowComplete bound two-way to the pill checkboxes. Per-status counts derive from the live Shots collection and notify on collection change + after link/unlink. Applied to all three pages. Build clean (0 errors, 2 pre-existing AVLN3001), tests 240/240. |
