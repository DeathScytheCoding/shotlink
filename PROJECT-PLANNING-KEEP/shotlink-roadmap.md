# Shotlink Backlog and Release Roadmap

This is the working product backlog for Shotlink. Items are written as deliverable features or release tasks with user-facing acceptance criteria. Status is one of **Implemented**, **Needs validation**, **Planned for 1.0**, or **Deferred**.

## Product definition

Shotlink bridges filming and editing by connecting a shot list to real media files. Editors use it to find clips in shot order without searching folders manually and to review which planned shots still need footage. A shot may have multiple useful clips; users with take-based workflows may optionally distinguish takes, but the workflow must not require it.

Version 1.0 supports Windows. Its supported exports are the Shotlink JSON manifest and Copy to Folders. The JSON manifest is a general-purpose, human-readable and scriptable handoff record; it is not a native timeline interchange format. Linux, AAF, and renewed DRB work are post-1.0.

## Shipped feature inventory

| ID | Feature | Status | Acceptance / scope |
|---|---|---|---|
| SH-01 | Create, edit, and delete shots | Implemented | Store shot name, notes, and minimum clip count; deleting a shot removes its links. |
| SH-02 | Import shots from CSV | Implemented | Import name, notes, and minimum clip count; handle quoted fields and report malformed input and duplicate names. |
| SH-03 | Scan folders for video files | Implemented | Recursively discover supported video files and tolerate inaccessible folders and per-file metadata failures. |
| SH-04 | Read clip metadata with FFprobe | Implemented | Capture duration, dimensions, and codec when FFprobe is available; scanning continues if metadata extraction fails. |
| SH-05 | Link and unlink clips to shots | Implemented | Link through the Link workflow and unlink without deleting the media catalog record. Support multiple clips per shot. |
| SH-06 | Show shot completion status | Implemented | Display Missing or Complete using the shot's minimum clip threshold. |
| SH-07 | Organize work across Shot, Link, and Transfer pages | Implemented | Keep project data and selections available while navigating pages. |
| SH-08 | Create, open, save, and save-as project files | Implemented | Persist the project database and project manifest in `.shotlink` files. |
| SH-09 | List and reopen recent projects | Implemented | Persist recent project history locally and offer it in the launcher/menu. |
| SH-10 | Resolve media paths after project moves | Implemented | Store relative path hints and recover media locations when a project/media root moves, where matching succeeds. |
| SH-11 | Export Shotlink JSON bin manifest | Implemented | Emit shots and linked clip information, including paths, availability, and available technical metadata. |
| SH-12 | Copy linked media to a per-shot folder tree | Implemented | Copy existing linked media under shot folders and report missing files and copy errors. |
| SH-13 | Preview video with player controls | Needs validation | Exercise real playback, seek, volume, and window lifecycle on the supported Windows environment and representative footage. |
| SH-14 | Inspect clip details on Transfer page | Needs validation | Confirm displayed duration, resolution, codec, and file size against source media. |
| SH-15 | Validate project save/reopen and portability behavior | Needs validation | Confirm project contents and linked media behavior through close/reopen and project relocation scenarios. |

## Version 1.0 backlog

### Core organizer workflow

| ID | Backlog item | Status | Acceptance criteria |
|---|---|---|---|
| V1-01 | Search shots by name and notes | Planned for 1.0 | Typing a query filters the shot list without changing stored order; clearing the query restores the full list. Matching is case-insensitive. |
| V1-02 | Search linked clips by filename | Implemented (awaiting manual verification) | A query finds a shot when any linked clip filename matches; the UI makes the matching shot and clip identifiable. |
| V1-03 | Filter shots by status (multi-select dropdown) | Implemented (2026-11-21) | A status filter dropdown to the right of the search box offers Missing, Incomplete, and Complete checkboxes. Any combination is active at once (for example, Missing + Incomplete), and the selection ANDs with the name/notes search. Selecting no option shows all shots. The dropdown button shows a "Filter" label; each option renders as a colored pill header (rounded border in the status badge color — red / amber / green — with white centered status text), not a per-filter count. Writable ShowMissing/ShowIncomplete/ShowComplete back the pill checkboxes; per-status counts derive from the live Shots collection and notify on collection change and after link/unlink. See V1-05 for per-shot row counts. |
| V1-04 | Filter shots with missing media | Implemented (awaiting manual verification) | Extends the same status dropdown with a Missing-Media option that shows shots containing at least one unavailable linked file; the missing clip is identifiable in the result. Implemented as an additional checkbox in the dropdown, not a separate control. |
| V1-05 | Show per-shot linked clip count | Implemented (awaiting manual verification) | Every shot row shows its current linked clip count, updating after link/unlink and project reload. |
| V1-06 | Preserve shot order as the editor's browsing order | Implemented (2026-12-09), needs manual UI check | Each shot row has up/down arrows on the right, side by side; the first visible shot's up arrow and the last visible shot's down arrow are disabled. The order is stored in a new `Shot.Order` column (migration `005_Shot_Order`, seeded from creation order), persists across reopen, and drives the shot list, the JSON manifest/Resolve export, and Copy to Folders. New and CSV-imported shots append to the end. Keyboard shortcuts are deferred to FUT-05. |
| V1-07 | Open a linked clip's containing folder | Implemented (awaiting manual verification) | A clip action opens its resolved file location in Windows Explorer; unavailable clips show a clear status instead of opening a wrong location. |
| V1-08 | Add optional preferred-take marking | Planned for 1.0, scope decision required | A user can mark one linked clip as preferred for a shot and clear/change the mark. Other clips remain valid and no take labels are required. The marker persists after reopen. |
| V1-09 | Add optional per-clip note | Planned for 1.0, confirm user need | A user can enter and edit a short note on a linked clip (for example, “clean audio”); the note persists and appears in the project and JSON manifest. |
| V1-26 | Surface a visible Delete Shot action | Implemented (awaiting manual verification) | Delete is implemented (Edit menu + Delete key via ShotListViewModel.DeleteShotAsync) but not discoverable; add a visible Delete Shot button in the shot-list toolbar so it is not hidden in the menu. |
| V1-27 | Fix shot list not showing new/imported shots until a filter is toggled (bug) | Implemented (awaiting manual verification) | With no search/status filter active, the shot list shows every shot immediately after: creating a project and importing a CSV shot list, adding a shot to a new or previously empty project, and adding shots to a populated project. Shots must never start hidden; filters only narrow the list once enabled, and clearing them restores the full list. Regression tests cover load, import, add (empty and non-empty project), and delete. Plan: [plans/v1-27-shot-list-initial-visibility.md](../plans/v1-27-shot-list-initial-visibility.md). |
| V1-28 | Fix video player not replaying after reaching the end (bug) | Implemented (awaiting manual verification) | After playback ends, pressing Play restarts from the beginning; after ending and then seeking the playhead back, Play resumes from the new position. Also verify the same after stop, clip switch, and seek-while-ended. Covered under V1-21 verification on real media. |

### Media files (Link page and Media tab)

| ID | Backlog item | Status | Acceptance criteria |
|---|---|---|---|
| V1-29 | Show linked/unlinked indicator on Link-page media files | Implemented (awaiting manual verification) | Each media file row shows an indicator (for example a red/gray dot or icon that turns green when linked) that reflects whether the file is linked to at least one shot. It updates immediately after link/unlink and after project reload, and has a tooltip/accessible text (not color-only). |
| V1-30 | Filter media files by linked / unlinked | Implemented (awaiting manual verification) | A multi-select filter dropdown on the media file list, matching the shot-list status filter pattern, offers Linked and Unlinked; any combination applies, none selected shows all, and it ANDs with any media search. Updates in place on link/unlink. |
| V1-31 | Remove media files from the Link page | Implemented (awaiting manual verification) | A visible Remove button per media file removes it from the project after confirmation. If the file is linked to shots, the confirmation states how many links will be removed, and the clips are deleted explicitly (FileEntry to ShotClip is Restrict) before the file entry. Source files on disk are never deleted. Shot status/counts refresh afterward. |
| V1-32 | Add Media browser tab | Implemented (awaiting manual verification) | A new Media tab lets the user browse folders on their computer, lists video files with name/duration/size, previews a selected clip in the shared player window, and adds selected files (or the whole folder) to the project's media files. Files already in the project are marked and not duplicated (matched by normalized absolute path). Unreadable folders and ffprobe failures are reported without aborting. Folder-browsing logic lives in Core (no Avalonia reference); only the pickers/tab UI live in Desktop. Depends on V1-28 and the existing FileScannerService. |

### Media recovery and project safety

| ID | Backlog item | Status | Acceptance criteria |
|---|---|---|---|
| V1-10 | Add a “Relink Missing Media” action | Implemented (awaiting manual verification) | The user can select a replacement folder or file for unavailable media without deleting/recreating clip records or shot links. |
| V1-11 | Preview relink matches before applying | Implemented (awaiting manual verification) | The relink flow lists proposed old-to-new paths, unmatched files, and ambiguous matches. Ambiguous matches require an explicit user choice; no silent binding occurs. |
| V1-12 | Refresh metadata after relink | Implemented (awaiting manual verification) | Successfully relinked files update resolved path, availability, file size, and readable FFprobe metadata while preserving clip identity and associations. |
| V1-13 | Explain project file versus source media | Implemented (awaiting manual verification) | Help/About or project guidance states that `.shotlink` stores organization data and media paths, while source video is external unless copied through an export. |
| V1-14 | Document a safe manual project backup | Implemented (awaiting manual verification) | User documentation specifies how to save/close and copy the `.shotlink` project and separately back up its source media; it explains that the manifest alone does not package video. |

### Export and setup documentation

| ID | Backlog item | Status | Acceptance criteria |
|---|---|---|---|
| V1-15 | Publish the JSON manifest schema | Implemented (awaiting manual verification) | Documentation defines schema version, project/bins/clips fields, path semantics, missing-file semantics, and ordering. Include a small valid example. |
| V1-16 | Explain Copy to Folders behavior | Implemented (awaiting manual verification) | Document what is copied, destination folder layout, collision naming, and how missing/unreadable clips are reported. |
| V1-17 | Document FFprobe setup and fallback | Implemented (awaiting manual verification) | State whether FFprobe is bundled (currently appears external), explain PATH and `FFPROBE_PATH` setup, and describe which metadata remains blank when unavailable. |
| V1-18 | Correct README product and export claims | Implemented (awaiting manual verification) | README describes organizer-first use, Windows-only v1, JSON manifest and Copy to Folders. Remove claims that EDL is currently exported or that v1 is cross-platform. |
| V1-19 | Add user-facing export distinctions | Implemented (awaiting manual verification) | Export descriptions make clear that JSON is a general-purpose manifest and Copy to Folders copies media; neither creates a native NLE timeline. |

### Release qualification and delivery

| ID | Backlog item | Status | Acceptance criteria |
|---|---|---|---|
| V1-20 | Run end-to-end editor workflow acceptance | Needs validation | On a representative Windows project, create/open/save, import shots, scan, link/unlink, find empty shots, close/reopen, relocate media, relink, and run both supported exports. Record OS, app build, test media, and outcomes. |
| V1-21 | Verify video player on real media | Needs validation | Test playback, pause, seek, volume/mute, missing/unsupported media behavior, and close/reopen on the supported Windows setup using representative formats. Record limitations. |
| V1-22 | Verify Transfer page metadata | Needs validation | Compare displayed values for several representative files to FFprobe/source properties; confirm missing metadata is presented clearly. |
| V1-23 | Define Windows v1 distribution | Planned for 1.0 | Choose installer or portable package, publish configuration, app identity/version, and install/update behavior. A clean Windows user can launch the app without a development environment. |
| V1-24 | Smoke-test first run and upgrade | Planned for 1.0 | Verify fresh install, project creation, app restart, upgrade over a prior build with existing projects, and preservation of user data. |
| V1-25 | Set release version from one source | Implemented (awaiting manual verification) | Product version shown in About/build metadata comes from release configuration rather than a stale hardcoded value. |

## Post-1.0 backlog

| ID | Backlog item | Status | Acceptance criteria / exit condition |
|---|---|---|---|
| FUT-01 | Add Linux build and support | Deferred | Add a supported Linux target only after packaging, media playback, file dialogs, and project migration workflows are validated there. |
| FUT-02 | Add AAF export | Deferred | Choose target NLE/version, define shot/clip mapping, and pass import validation with representative media before advertising support. |
| FUT-03 | Revisit DaVinci Resolve DRB export | Deferred | Resume only with a testable Resolve version and repeatable import validation; preserve the current v1 format scope until then. |
| FUT-04 | Add other NLE interchange formats | Deferred | Select a format based on user demand and validate import in named editor versions. |
| FUT-05 | Add keyboard shortcuts for common organizer actions | Deferred | Define and document shortcuts for search, navigation, linking/unlinking, and shot movement; ensure they work without stealing text-field input. |
| FUT-06 | Add safe batch clip operations | Deferred | Allow multi-select and batch link/unlink or organization actions with clear preview and undo/recovery behavior. |
| FUT-07 | Add proxy generation | Deferred | Proceed only if editor workflows show a need; define codec, destination, relinking, and storage controls first. |
| FUT-08 | Add timeline editing | Deferred | Reassess only if product direction expands beyond shot/media organization. |
| FUT-09 | Add cloud collaboration and team permissions | Deferred | Define sync/conflict, account, and permission requirements before implementation. |
| FUT-10 | Add automatic updates | Deferred | Choose a distribution channel and update/signing strategy before committing to an updater. |

## Release gates

Version 1.0 is ready when:

1. Every item marked **Planned for 1.0** is either complete or explicitly removed from the v1 commitment by a product decision.
2. Every item marked **Needs validation** has a recorded outcome and any known limitation is documented.
3. README and in-app guidance match the Windows-only platform scope and the two supported exports.
4. A clean Windows installation can complete the editor workflow acceptance scenario without developer-only setup.
5. The roadmap is reviewed and post-1.0 items remain clearly deferred.
