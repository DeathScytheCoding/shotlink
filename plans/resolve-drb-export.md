# Resolve Bins (`.drb`) Export — Implementation Plan

## Goal

Add **Resolve Bins (.drb)** to the Transfer page Export dropdown. Selecting it opens a native save-file picker. The selected base name determines both the `.drb` file name and the imported top-level bin name. Under that bin, emit one bin for every Shotlink shot, with each shot's linked media files inside it. Do not create timelines. The `.drb` contains references/metadata only; it does not copy media.

Example: selecting `test-export` produces `test-export.drb`, whose Media Pool tree is `test-export / <shot name> / <linked media clips>`.

## Repository findings (verified)

- The sample is [misc/Shotlink Clips 1.drb](../misc/Shotlink%20Clips%201.drb), 13,143 bytes.
- It is a ZIP archive (starts `PK\x03\x04`) using Deflate. It contains `project.xml` and Resolve MediaPool XML entries. The archive listing is:

  ```text
  project.xml
  MediaPool/Master/000_Shotlink Clips 1/000_Shot 1/MpFolder.xml
  MediaPool/Master/000_Shotlink Clips 1/001_Shot 2/MpFolder.xml
  MediaPool/Master/000_Shotlink Clips 1/MpFolder.xml
  MediaPool/Master/MpFolder.xml
  ```

- `project.xml` is XML with root `<SM_Project>` and Resolve version comment `DbAppVer="21.1.1.0010" DbPrjVer="17"`. It includes large Resolve-specific `<FieldsBlob>` values, project identity, `<ProjectName>Shotlink Clips 1</ProjectName>`, and empty `<TimelineVec/>` / `<TimelineHandleVec/>` in this sample. The sample proves the container and entry naming, but **does not establish a safe general-purpose writer schema**.
- Existing format-neutral data is already available in `ExportQuery`, `ExportableShot`, and `ExportableClip`. `ExportQuery` loads all shots in creation order and clip links in `ShotClip.Order`, resolves media paths, and marks missing files.
- `ResolveBinExporter` is currently a deliberately failing stub registered in Core DI. The Transfer dropdown is declared in `src/Shotlink.Desktop/MainWindow.axaml`; handlers and the save/folder picker orchestration are in `src/Shotlink.Desktop/MainWindow.axaml.cs`. Core must remain Avalonia-free.
- Relevant existing tests: `tests/Shotlink.Tests/Projects/Export/ResolveBinExporterTests.cs`, `ExportQueryTests.cs`, `TransferPaneViewModelTests.cs`.

## Successful root-rename round trip

The user imported [misc/test-export.drb](../misc/test-export.drb) successfully. This archive was created from the supplied sample by replacing visible `Shotlink Clips 1` strings with `test-export` in XML text and corresponding ZIP member paths, while preserving opaque fields and clip records. This validates that root-bin rename plus matching archive-path rename works in the user's Resolve environment. It does not validate creating new clip records, changing clip paths, or changing IDs.

## Resolve-generated media-path fixture

Using Resolve 21.1.1 scripting, imported the user's supplied media path into a temporary bin, exported that bin as [misc/path-validation.drb](../misc/path-validation.drb), then deleted the temporary bin from the open project. Resolve reported one imported media item, successful export, and successful cleanup. The user imported this archive successfully as well. It contains a `Sm2MpVideoClip` record whose name preserves the Unicode punctuation and emoji filename; the nested `Clip` payload starts with the source path encoded as UTF-8 bytes. This verifies a Resolve-generated path-bearing clip record survives export/import. It does not yet validate changing that path inside a record, cloning the record into new bins, or regenerating IDs.

## Second path fixture: alternate media file

Resolve imported the `.webm` variant in the same folder, exported it as [misc/changed-path-validation.drb](../misc/changed-path-validation.drb), and the temporary bin was deleted from the project. The user imported this archive successfully and confirmed the clip resolves. This proves that Resolve-authored archives with different media paths/formats import correctly and provides a second differential fixture for decoding the nested clip payload. It still does not prove that Shotlink can mutate the payload itself; the exporter must compare the `.mp4` and `.webm` payloads, isolate path-dependent fields, and validate a Shotlink-rewritten path by importing it into Resolve.

## Rewritten path payload import test

The MP4 video `Clip` payload was extracted from `path-validation.drb`. Its framing is `UInt32BE version (2)`, `UInt32BE payloadLength`, marker byte `0x81`, followed by a Zstandard frame. The decompressed payload contains the readable absolute source path, clip filename, date/time and codec-related strings plus opaque binary metadata. Replacing the same-length directory component `The First Team Drives` with `The First Team Driver`, recompressing with Zstandard, updating the length field, and reinserting only that `BtVideoInfo/Clip` payload produced [misc/rewritten-path-test2.drb](../misc/rewritten-path-test2.drb).

Resolve's `MediaPool.ImportFolderFromFile` accepted this rewritten archive. Inspection through the scripting API showed the imported clip's `File Path` exactly as the rewritten path (`...\\The First Team Driver\\<original filename>.mp4`). The user media file does not exist in that renamed directory, so the next implementation validation should confirm the expected offline/relink UI behavior; the API still reported `Online`, likely because the existing clip identity allowed Resolve to match the original media. This is sufficient to prove the archive's embedded path bytes can be changed and the result remains importable, but the test used a same-length path replacement and retained the original clip identity/metadata. The temporary validation bins were removed from the open project after inspection.

### Variable-length filename test

The decoded clip payload uses a Zstandard frame after the `0x81` marker. For the tested video clip, the payload stores the media folder after byte/tag `0x0A`, followed by two length-prefixed UTF-8 filename occurrences: one after tag `0x12` and a second after tag `0x32`. Each had length `0x4D` for the supplied filename. Changing both `.mp4` strings to `.webm` requires incrementing both one-byte lengths to `0x4E`, recompressing the payload, and updating the outer compressed-length field. This produced [misc/rewritten-webm-path-test-correct.drb](../misc/rewritten-webm-path-test-correct.drb). Resolve imported it; `GetClipProperty()` returned the complete `.webm` clip name and full `.webm` file path, and reported the media Online. The shorter `.web` result from the first attempt (without adjusting the two embedded lengths) confirmed why both length bytes must be updated. This validates a real path/filename change with a different byte length, not just a same-length substitution.

## Shot-bin and clip record cloning tests

- A first regex-based clone attempt failed because nested `<Element>` nodes caused an incomplete XML subtree to be copied. Do not use regex to clone XML elements.
- Rebuilding with `XmlDocument.ImportNode` from the complete direct `MediaVec/Element/Sm2MpVideoClip` node, generating fresh `DbId` values on the clip and all nested records with those attributes, assigning a fresh `UniqueMediaPoolItemId`, and setting the clip's `MpFolder` to the target shot folder ID produced [misc/duplicated-clip-test2.drb](../misc/duplicated-clip-test2.drb). Resolve imported it and showed the target `Shot 2` with its original two clips plus the cloned clip. This verifies adding a complete cloned clip record to an existing shot bin with remapped outer record IDs.
- Cloning the complete `Shot 2` `Sm2MpFolder` XML node/file, giving the folder and nested records fresh `DbId`/`UniqueMediaPoolItemId` values, retaining its root `MpFolder` parent, changing the folder name and adding the correctly numbered ZIP member `002_Shot 3/MpFolder.xml` produced [misc/third-shot-test.drb](../misc/third-shot-test.drb). Resolve imported three shot bins: Shot 1 (2 clips), Shot 2 (3 clips), and Shot 3 (3 clips). This verifies the archive folder paths, parent IDs, cloned-bin record, and nested clip membership pattern for multiple shots.
- The `Folder.Export` scripting API exported only the selected child folder in our control test, even when its parent contained two subfolders. Do not rely on that API to author the required whole tree; use template cloning and XML/ZIP generation.

## Concrete implementation recipe

1. Embed or ship a pristine Resolve 21.1.1 template archive containing a top bin and at least one populated child bin. Keep the sample unchanged and test its provenance/version. Use the sample's complete tree as the template; do not start from the incomplete output of `Folder.Export`.
2. Load ZIP entries into memory and parse `project.xml` and all `MpFolder.xml` files. Use a parser path that safely preserves Resolve's `::` tag in `project.xml`. Identify the top folder, child folders, clip records, and unique parent IDs from actual data, not assumptions about filename prefixes.
3. For output root name, change the bin `Name`, project-visible name fields that the root-rename fixture proved necessary, and matching ZIP entry path components. Keep `Master/MpFolder.xml` and root-folder references consistent.
4. For each Shotlink shot, clone a complete known-good child folder record; set its `Name`, fresh `DbId`, fresh `UniqueMediaPoolItemId`, and `MpFolder` to the output root `DbId`. Add it under the expected zero-padded ZIP entry path. Empty bins are represented by a cloned folder with an empty `MediaVec`.
5. For each linked clip, clone a complete known-good `Sm2MpVideoClip` subtree and replace all `DbId` attributes and `UniqueMediaPoolItemId` values with fresh GUIDs. Set the outer clip's `MpFolder` to its cloned shot folder's `DbId`. Use `XmlDocument.ImportNode`/equivalent structured cloning, never regex element extraction. The import test demonstrated that the compressed clip payload can be preserved when cloning a same-source record.
6. Rewrite the media folder and both filename occurrences in the decoded clip payload. Preserve all other opaque payload bytes. Update both filename UTF-8 byte lengths, Zstandard-compress the payload, reapply marker `0x81`, and write the outer big-endian version/length header. The test verified a one-byte filename length increase. For arbitrary changes, encode length values using the observed representation and reject unsupported lengths rather than corrupting data.
7. Also update the visible clip `<Name>` and any independently stored path/name fields in XML. Ensure path components and archive entry names use exact UTF-8/XML escaping. Keep file paths absolute using the syntax Resolve emitted (including its `/E:\...` form inside the compressed payload).
8. Preserve nested audio/video metadata and opaque blobs by cloning the full source clip subtree. For a Shotlink clip with different codec/container metadata, use an appropriate Resolve-authored record template (MP4 and WebM fixtures demonstrate the payload differences); do not apply one fixture's codec metadata blindly to all formats. Match a template by media type/container where possible; unsupported types must be reported/skipped with a clear count.
9. Import the resulting archive in Resolve 21.1.1 and assert the exact top-bin name, shot-bin names/count, clip names/paths, and no timeline. Keep the root rename, variable-length path rewrite, cloned clip, and third-shot archive as automated golden fixtures. The manual Resolve import checks are now completed for these cases.

## Writer strategy: clone a Resolve-authored template

Do not construct the archive from scratch. Use the sample as a versioned template, preserve unknown Resolve fields, clone complete known-good bin and clip records, and mutate only fields proven safe by fixture diffs and Resolve imports.

The sample's observed bin record is `<Sm2MpFolder DbId="…">` with `<Name>`, `<MpFolder>` (parent ID), `<UniqueMediaPoolItemId>`, and `<MediaVec>`. The shot-bin `MediaVec` contains `<Sm2MpVideoClip DbId="…">` records with a name, parent folder ID, unique media-pool item ID, and nested video/audio metadata. `project.xml` contains an `<SM_Project>` with `MediaPool` references and timeline vectors; this sample has empty timeline vectors. `BtVideoInfo/Clip` contains a hex-encoded binary payload that includes readable source-path/name data followed by opaque encoded bytes.

Implementation sequence for the writer:

1. Keep the root-rename golden sample as a regression fixture. Never modify the supplied source archive.
2. Create Resolve-authored differential fixtures with different media paths and bin/clip counts. Compare `MpFolder.xml` records to separate stable template fields from per-item identity and path fields.
3. Build a diagnostic to decode the `BtVideoInfo/Clip` payload. Verify its framing/path fields across multiple fixtures; do not raw-replace strings inside the `.drb` binary.
4. Prototype cloning one complete shot bin and one clip into a new bin. Generate fresh `DbId` and `UniqueMediaPoolItemId` GUIDs and update all parent-folder references. Import into Resolve and verify the clip is online at the changed path.
5. Once validated, clone complete records for every shot and linked clip, retaining opaque fields. Set the top bin from the output filename, child bins from shot names, and clip sources from `ExportableClip.ResolvedPath`. Empty shots produce empty bins; do not create timelines.
6. Preserve the template `project.xml` and version metadata unless fixture evidence shows a field must change. Update the root name and corresponding ZIP path consistently. Support Resolve 21.1.1 first; additional Resolve versions need dedicated templates and import validation.
7. Write via a temporary sibling archive and atomically move on success. Preserve ZIP member naming and compression conventions from the template; honor cancellation and avoid partial destination files.

The stock `XmlDocument` parser rejected `project.xml` due to a Resolve element name beginning with `::`. Use a parser/lexical compatibility workaround that preserves the exact node on output; do not drop or globally rewrite unknown XML.

## Critical implementation rule: validate each mutation in Resolve

The successful root rename is not proof that arbitrary clip records can be authored. The sample has opaque blobs, internal IDs, cross-file references, and encoded media payloads. Cloning complete records is the writer strategy; changed clip paths and IDs still require fixture-based Resolve validation.

Before enabling the menu item as functional, complete the fixture-driven reverse engineering below. Keep all generated examples in a temporary working directory or `misc/drb-fixtures/` only if intentionally checked in; do not modify the supplied sample. Record Resolve version and test results. The implementation must be tested by importing its output into Resolve 21.1.1, and any claimed compatibility with another Resolve version needs a separate fixture/round-trip.

### Reverse-engineering tasks (first implementation phase)

1. **Inventory all archive members.** Build a small temporary diagnostic (or use existing tools) to extract every member and save formatted XML. Record each element's parent path, attributes, IDs, and references. Never dump opaque blobs in the plan or hand-edit them.
2. **Establish a controlled Resolve baseline.** In Resolve 21.1.1 create a new project, one top-level bin named `fixture-root`, two child bins named `SHOT_A` and `SHOT_B`, and import two small media files with distinguishable names. Export the root bin using Resolve's Export Bin command. Save this as fixture A.
3. **Make differential fixtures** by changing one property at a time, exporting after each: root name; child name; number/order of child bins; number/order of clips; clip path; empty child bin; missing/offline media if Resolve permits; Unicode and punctuation in names. Preserve source media and exact fixture setup notes.
4. **Diff archive listings and XML semantically.** For each change, identify which XML elements and ZIP paths change. Classify each value as constant, derived path/name, generated ID, cross-reference, or opaque version data. Verify what `<SM_Project>` and each `MpFolder.xml` mean, how parent/child membership is represented, how clip records point to media, and which project-level fields are mandatory.
5. **Re-import every Resolve-authored fixture into a clean Resolve project.** Establish the control procedure and expected Media Pool tree. Confirm there is no timeline created by importing a media-only bin.
6. **Decision gate:** proceed with a writer only when every required node/reference can be generated or safely templated, IDs can be made unique, and a minimal hand-generated archive imports and passes the expected tree/path checks. If opaque fields differ by installation/project or cannot be reproduced, stop; do not expose a fake `.drb` export. Report the exact blocker and retain the menu item disabled/hidden until a supported alternate mechanism is designed with product direction.

## Proposed code changes after the schema gate passes

### Core exporter

Replace `src/Shotlink.Core/Projects/Export/ResolveBinExporter.cs` stub with a real exporter while retaining `IProjectFormatExporter`:

- `Name` must be exactly **`Resolve Bins (.drb)`** (requested menu label); `DefaultExtension` remains `.drb`; `SupportsSaveDialog` is `true`.
- Define the top-level bin name from `Path.GetFileNameWithoutExtension(destinationPath)`, after normalizing the path. The UI/picker must append `.drb` when omitted. Reject an empty/invalid base name with a clear exception/result. Do not use the active project name for the bin name.
- Build the tree as one top-level bin named from the destination, with child bins in `ExportableShot.Order`; child name is `ExportableShot.Name`; clips in each child preserve list order (already sourced from `ShotClip.Order`). Empty shots still produce empty bins.
- Each clip points to `ExportableClip.ResolvedPath`; do not copy media. Missing clips must have an explicit policy based on fixture behavior. Preferred: retain a reference and count/report missing media if Resolve accepts offline media; otherwise skip missing references and count/report them. Decide and document from Resolve import validation, never silently invent a location.
- Ensure path serialization uses the path syntax proven by fixture import. Do not make paths relative unless Resolve-authored fixtures establish that behavior.
- Use deterministic traversal and stable serialization/ZIP entry order where possible. Generate unique identifiers for each emitted object and rewrite all internal references consistently. Keep project/container identity handling localized in a helper (e.g. `ResolveDrbDocumentBuilder`) rather than scattering XML mutations through exporter code.
- Write to a temporary sibling file, close the ZIP, then atomically replace/move to destination so cancellation or errors do not leave a truncated `.drb`. Honor cancellation between entries and report progress through `IProgress<int>`.
- Return `ProjectExportResult` with destination, exported shot count, missing clip count, and errors. Do not swallow cancellation. Log detailed failures through `ILogger<ResolveBinExporter>`; surface concise failures through the existing Transfer export summary.
- Add no Avalonia dependency to Core and do not share a `ProductionContext`.

### Transfer UI / save picker

- In `src/Shotlink.Desktop/MainWindow.axaml`, add a menu item in the existing Export `MenuFlyout`, with header exactly **`Resolve Bins (.drb)`**, routed to a clearly named handler such as `OnExportResolveBinsClicked`.
- In `MainWindow.axaml.cs`, follow the established JSON export handler pattern: resolve the active `MainWindowViewModel` and Resolve exporter; if there is no active project, report via the existing status mechanism and return.
- Call `StorageProvider.SaveFilePickerAsync` with title `Export Resolve Bins`, default extension `drb`, filter `*.drb`, overwrite prompt enabled, and suggested name derived from the active project name (without extension) as a convenience only. Do not force an extension into the bin name twice.
- On cancel, do nothing and leave status unchanged. On selection, normalize `file.Path.LocalPath`; ensure `.drb` is present exactly once; the selected file's base name is the top bin name.
- Invoke the existing Core export path (`TransferPaneViewModel.ExportAsync` or same current orchestration) with the Resolve exporter. Preserve existing transient status behavior and missing/error count summary. Disable/re-enable the relevant export control during execution if existing handlers do so; avoid duplicate concurrent exports.
- Do not change the folder-tree or JSON export behavior. Preserve native clip drag behavior.

## Tests and acceptance criteria

### Core automated tests

Extend `ResolveBinExporterTests` with:

1. Output exists, has `.drb`, is a readable ZIP, and contains exactly the expected member set for the selected Resolve-version fixture/template.
2. XML parses without errors; expected root/top-bin name equals destination base name (e.g. `test-export` for `test-export.drb`).
3. One child bin per shot, including empty shots; shot order is stable; each shot contains exactly its linked clips in `ShotClip.Order`.
4. Clip references resolve to the expected absolute media paths; duplicate file names in different directories remain distinct.
5. Generated IDs are unique within the artifact and all discovered references resolve.
6. Missing media behavior and result counts match the policy fixed by manual Resolve validation.
7. Names with spaces, Unicode, and XML-special characters round-trip safely; path/name escaping is correct.
8. Existing destination overwrite works; cancellation/failure does not leave a partial destination; progress reaches 100 on success.
9. No timeline/sequence entries are generated. Assert by archive/XML schema understanding, not only searching text for `Timeline`.
10. Regression: exporter remains registered once in Core DI; result summary is coherent.

Use the repository's test helpers (`TestDatabase`, `TempFolder`) and migration-based test DB initialization. Tests should validate generated structure; they do not replace Resolve integration validation.

### Desktop/manual acceptance

1. Build and launch the app; open a project with multiple shots, clips, one empty shot, and one missing path if supported.
2. Transfer page → Export → **Resolve Bins (.drb)** opens a save picker with `.drb` filtering and a useful suggested file name.
3. Cancel picker: no file, no export, no error.
4. Save as `test-export` (picker may show extension according to platform): output is `test-export.drb`; the top-level imported bin is `test-export`.
5. Import into a clean Resolve 21.1.1 project. Confirm one top-level bin, one child per Shotlink shot, correct clip membership/order, all reachable media online, and no timeline created.
6. Repeat import with the same name to observe/record Resolve collision behavior; do not promise imported bin keeps exact top-level name if Resolve itself renames collisions.
7. Test overwrite, invalid/unwritable destination, cancellation, empty project, missing media, Unicode names, and export while another export is running.
8. Confirm existing JSON/folder exports and drag-from-clip still work.

## Implementation sequence

1. Perform and document fixture inventory + differential reverse engineering. No UI enablement yet.
2. Write the versioned archive/XML model and exporter from the verified field map; create deterministic unit tests and a golden fixture comparison that ignores only proven variable IDs/timestamps.
3. Round-trip exporter output through Resolve and fix the writer until all manual acceptance checks pass. If the gate fails, stop here and document the block.
4. Add the requested Transfer menu item and save-picker flow.
5. Run the requested build/test commands and complete manual Resolve verification. Update this plan with supported Resolve versions, exact fixture provenance, and any known limits.

## Constraints and non-goals

- Do not add a Resolve timeline, sequence, or edit list.
- Do not copy media into the `.drb`; it is a metadata/bin exchange file.
- Do not claim the sample alone makes the format fully understood. Its opaque blobs and project-specific fields require controlled comparison and real Resolve import validation.
- Do not add external packages unless the built-in `System.IO.Compression` and XML APIs cannot meet the verified format.
- Core must never reference Avalonia; DB options may be singleton, but each database operation uses a short-lived context.
