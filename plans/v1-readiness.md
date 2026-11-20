# Shotlink v1 Readiness Plan

## Product direction

Shotlink is an organizer that bridges filming and editing. Its primary purpose is to connect shots from a shot list to real media files so editors can find clips in shot order and drop them into a timeline without searching through a folder by hand. It can also help users review coverage after recording (including gameplay capture) by showing which planned shots still need clips.

A take selector is optional workflow support: some users distinguish multiple takes for one shot, while others attach multiple useful clips to a shot without treating them as takes. The product should support the latter naturally and avoid requiring a take-based workflow.

## Confirmed v1 scope

- **Platform:** Windows only for version 1.0. Linux support is a future goal, not a v1 requirement.
- **Supported exports:** Shotlink JSON manifest and Copy to Folders. DRB did not work in prior exploration and is out of v1. AAF and another attempt at DRB are future possibilities, not v1 commitments.
- **JSON manifest purpose:** General-purpose handoff and record. Users may include it with delivered media to explain which files belong to which shots, check whether files are present, or consume it in their own scripts. Document the schema and its limits; do not imply that a specific editor imports it natively.
- **Core product promise:** Organize a shot list against real media for fast, ordered editing and clear coverage review.

## Before implementation: create the product roadmap

Create a roadmap that inventories:

1. All features already added to Shotlink.
2. Features required or desired for version 1.0.
3. Features explicitly deferred until after version 1.0.

For each item, record its status (implemented, needs validation, planned, or deferred), user value, and dependencies where useful. Use the roadmap to keep v1 focused and ensure deferred ideas such as Linux support, AAF, and DRB do not become implicit release requirements.

## Recommended priorities

### P0 — v1 readiness

- [ ] **Search and filtering:** Search shot names, notes, and clip filenames. Add useful filters for shots without clips, missing media, and basic metadata such as duration, resolution, and codec. This supports both ordered editing and finding coverage gaps.
- [ ] **Coverage visibility:** Make it quick to see which planned shots have no linked clips, and which linked clips are unavailable. Preserve the user's flexible model where multiple clips may be associated with one shot.
- [ ] **Optional take selection:** Decide whether a lightweight preferred-take marker is needed for v1. It should remain optional and must not force users to classify every linked clip as a take.
- [ ] **Relink missing media:** Provide a guided relink action that accepts a replacement folder or file, matches predictably, previews proposed matches, and reports unmatched or ambiguous files. Never silently bind an ambiguous filename match. Preserve clip identity and shot links when paths change.
- [ ] **Project portability and backup clarity:** Explain what the `.shotlink` file contains and that source media is referenced/copied separately. Provide a dependable way to save a backup or package a project, with a clear estimate/confirmation before copying large media. If packaging is out of v1, document manual backup steps and limitations.
- [ ] **Document FFprobe setup:** State whether FFprobe is bundled or must be installed/configured, how to set `FFPROBE_PATH`, and what metadata is unavailable when it cannot be found. Ensure scanning still gives a clear result without metadata extraction.
- [ ] **Document the real export workflows:** Describe the JSON manifest as a general-purpose, scriptable and human-readable handoff record; describe Copy to Folders as a media-copy workflow. State that neither is a native timeline interchange format. Keep DRB, AAF, and EDL claims out of v1 materials.
- [ ] **Windows release documentation:** Update README and help text to state Windows-only v1 support, current features, setup requirements, and known limits. Linux is planned for later.
- [ ] **Editor workflow acceptance:** Validate a representative project: create/open/save, CSV shot import, scan media, link/unlink multiple clips, review shots without clips, close/reopen, recover moved media, and run both supported exports. Record the tested Windows environment and outcomes.
- [ ] **Release delivery:** Define version numbering, Windows build/publish targets, installer or portable distribution, upgrade behavior, and a clean first-run experience.

### P1 — useful if time and user feedback support it

- [ ] **Better clip inspection:** Show duration, frame size, codec, file size, and availability in a compact, sortable list. Validate the video preview player against representative footage and codecs before presenting it as a reliable part of the editing workflow.
- [ ] **Keyboard and batch workflows:** Support common selection, linking, unlinking, and navigation actions with discoverable shortcuts; allow safe batch operations on selected clips.
- [ ] **Manifest usability:** Document and version the JSON schema, include a representative example, and clearly indicate missing files and resolved paths so a recipient can understand whether the handoff is complete.

## Suggested implementation sequence

1. Create the roadmap described above, including shipped, v1, and post-v1 items.
2. Confirm the must-have v1 workflow against the organizer-first product direction.
3. Prioritize search and coverage visibility, then decide whether optional take marking belongs in v1.
4. Improve missing-media relinking and explain project/media portability.
5. Document FFprobe and the two supported exports accurately.
6. Complete editor acceptance checks and update user-facing documentation from observed behavior.
7. Prepare and smoke-test the Windows 1.0 distribution package.

## Acceptance criteria

A v1 editor can organize a realistic shot list against actual footage, quickly see which shots still need clips, find linked media in shot order, and distinguish unavailable files. Multiple clips per shot work without requiring a take model; users with take-based workflows can optionally distinguish a preferred take if that feature is included. The user can reopen a project, understand how its media paths work, and produce a documented JSON manifest or folder copy. A new user can tell that v1 supports Windows and can follow the FFprobe setup instructions.

## Explicitly deferred beyond v1

- Linux support.
- AAF export and renewed DRB exploration.
- Other native NLE interchange formats unless separately validated and added to the roadmap.
- Proxy generation, timeline editing, cloud collaboration, team permissions, and automatic updates unless roadmap research establishes them as necessary.
