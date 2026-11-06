# Resolve Bins (`.drb`) Export — Coding Agent Plan

## Objective and finished behavior

Implement native DaVinci Resolve bin export from the Transfer page. The Export dropdown item is named exactly **Resolve Bins (.drb)**. It opens a native save-file picker. If the user saves as `test-export.drb`, Resolve imports a top bin named `test-export`; that bin contains one child bin for every Shotlink shot, and each child contains that shot's linked media clips in link order. Do not create timelines or copy media files.

Target and validated version: DaVinci Resolve Studio 21.1.1 (`DbAppVer="21.1.1.0010"`, `DbPrjVer="17"`). Treat other Resolve versions as unsupported until separately validated. No additional format reverse engineering is part of implementation; use the concrete archive recipe and fixtures below.

## Repository touchpoints

- Core contract/data: `src/Shotlink.Core/Projects/Export/IProjectFormatExporter.cs`, `ExportQuery.cs`, `ExportableShot.cs`, `ExportableClip.cs`, `ProjectExportResult.cs`.
- Current stub: `src/Shotlink.Core/Projects/Export/ResolveBinExporter.cs`.
- DI: `src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs` already registers `ResolveBinExporter` as `IProjectFormatExporter`.
- Transfer picker/menu: `src/Shotlink.Desktop/MainWindow.axaml` and `MainWindow.axaml.cs`.
- Existing tests: `tests/Shotlink.Tests/Projects/Export/ResolveBinExporterTests.cs`, `ExportQueryTests.cs`, and `TransferPaneViewModelTests.cs`.
- Authoritative template: `misc/Shotlink Clips 1.drb`. Do not modify it. Copy it into Core as an embedded resource at `src/Shotlink.Core/Resources/Resolve/21.1.1/ShotlinkTemplate.drb` so published app builds do not depend on the repository `misc` folder.

## Verified file recipe

Use the supplied DRB as a template. It is a Deflate ZIP with these members:

```text
project.xml
MediaPool/Master/MpFolder.xml
MediaPool/Master/000_Shotlink Clips 1/MpFolder.xml
MediaPool/Master/000_Shotlink Clips 1/000_Shot 1/MpFolder.xml
MediaPool/Master/000_Shotlink Clips 1/001_Shot 2/MpFolder.xml
```

`project.xml` has an `<SM_Project>` root, Resolve 21.1.1 version comment, media-pool references, and empty timeline vectors. Preserve its unknown fields; do not generate it from scratch. The template's top bin is `Shotlink Clips 1`; its child bins are `Shot 1` and `Shot 2`.

Each bin file is a `Sm2MpFolder` record with `DbId`, `Name`, parent `MpFolder`, `UniqueMediaPoolItemId`, and `MediaVec`. Child bins are separate numbered ZIP paths. A clip is a complete `Sm2MpVideoClip` subtree inside `MediaVec/Element`; it has IDs, a parent `MpFolder`, name, and nested video/audio metadata. Preserve the whole subtree and opaque fields when cloning.

For the tested video `BtVideoInfo/Clip` text:

- Hex decode the XML text to bytes.
- Bytes 0–3: big-endian version (`2`). Bytes 4–7: big-endian byte count for the remaining frame bytes.
- Byte 8 is marker `0x81`; bytes from offset 9 are a Zstandard frame.
- Decompressed bytes contain the folder path, two filename occurrences, and other metadata. Keep all bytes except the path/name fields unchanged.
- For the tested filename representation, the first filename is length-prefixed after tag `0x12`; the second is length-prefixed after tag `0x32`. Both length bytes count UTF-8 bytes. Update both when filename byte length changes. The file name/path are UTF-8; Unicode punctuation and emoji were validated.
- Replace the folder path field and both filename occurrences; recompress with Zstandard; rebuild the header and marker. Update the visible XML `<Name>` too.

The extension/path tests and cloned bin/clip tests imported successfully into Resolve 21.1.1. They verified root-bin rename, a variable-length `.mp4` to `.webm` rewrite with both encoded lengths updated, cloning a clip with new outer IDs and parent reference, and cloning a third shot bin with its clips. The temporary test archives were removed after recording these results; the supplied sample is the only `.drb` fixture retained in `misc/`.

Use `XmlDocument.ImportNode` or an equivalent structured XML API. Regex cloning was tested and failed because nested `Element` tags caused incomplete clip nodes. The Resolve scripting `Folder.Export` method also failed to export the full parent tree in the control test; do not use it as the writer.

## Step-by-step implementation

### 1. Add the versioned template resource

1. Copy `misc/Shotlink Clips 1.drb` byte-for-byte to `src/Shotlink.Core/Resources/Resolve/21.1.1/ShotlinkTemplate.drb`.
2. Add it as an `EmbeddedResource` in `Shotlink.Core.csproj` with a stable logical resource name.
3. Add `ResolveDrbTemplateProvider` in Core. It opens the embedded resource, loads ZIP entries into memory, and returns a fresh in-memory template per export. Never mutate shared resource bytes or keep state between exports.

### 2. Add the Zstandard payload codec

1. Add the `ZstdSharp.Port` package to `Shotlink.Core` and use its decompressor/compressor for the frame starting after marker `0x81`.
2. Implement `ResolveClipPayloadCodec` with methods `RewritePathAndFileName(byte[] clipBlob, string absolutePath)` and `DecodePathAndFileName(byte[] clipBlob)` for tests/diagnostics.
3. Parse the exact tested envelope: 4-byte big-endian version, 4-byte big-endian remainder length, marker `0x81`, then Zstandard frame. Reject an unexpected version/marker, malformed frame, missing required string fields, unsupported length encoding, or a length that cannot be represented by the observed one-byte field. Never emit a partially rewritten payload.
4. In decoded content, replace the directory field and the two filename fields. Compute lengths from UTF-8 byte arrays, not .NET character counts. Leave every unrelated byte/string untouched. Recompress and write the updated big-endian remainder length.
5. Unit test round-tripping the original MP4 blob unchanged, the verified `.mp4`→`.webm` length change, the full Unicode filename, and an absolute directory path change. Confirm decoded output has the intended directory/name twice and preserves unrelated timestamp/codec bytes.

### 3. Implement structured template cloning

Create `ResolveDrbArchiveBuilder` (Core) to own ZIP/XML changes. Use an in-memory member dictionary keyed by exact ZIP path. Parse only editable `MpFolder.xml` members with `XmlDocument`; preserve `project.xml` as template text and apply only the verified project/root visible-name replacement. Do not discard unknown XML nodes or blob contents.

Perform these operations in this order:

1. Locate the template top-bin `Sm2MpFolder` and one populated child-bin folder. Validate at startup/build time that expected template members and nodes exist; throw a descriptive unsupported-template exception if they do not.
2. Set the top-bin `Name` and project-visible name to `Path.GetFileNameWithoutExtension(destinationPath)`. Rename the top-bin ZIP path component consistently. Keep `MediaPool/Master/MpFolder.xml` and its master-folder reference intact.
3. Generate a new GUID for the output root `DbId` and `UniqueMediaPoolItemId`. For each child bin, clone a complete template child-bin document, set the shot name, set `MpFolder` to the output root `DbId`, and assign fresh GUIDs to every `DbId` attribute and every `UniqueMediaPoolItemId` in that cloned subtree.
4. Name child ZIP path components in shot order as `000_<shot name>`, `001_<shot name>`, etc.; put `MpFolder.xml` at each child path. Use invariant-culture zero padding with minimum width 3. XML-escape names through the XML DOM; ZIP entry names use the raw shot name with invalid path separators replaced by `_` while the XML bin name remains the original shot name.
5. For each `ExportableClip` in input order, clone the entire `Sm2MpVideoClip` node from the selected template bin using `ImportNode`. Assign fresh GUIDs to every `DbId` attribute and `UniqueMediaPoolItemId`; set the outer clip `MpFolder` to the new child bin's `DbId`. Rewrite the `BtVideoInfo/Clip` payload through `ResolveClipPayloadCodec` using `ResolvedPath`; update the clip `<Name>` to `FileName` and any visible fields representing the path. Preserve all nested metadata and opaque blobs.
6. Template selection: use the populated MP4 clip record for the tested video family. If a project clip's extension does not match a supported template extension, fail that item with a clear error and count it; do not silently write a wrong codec record. Add the WebM record as a second template only if it can be embedded from the successful Resolve fixture and selected deterministically by extension. This version-one support decision must be reflected in exporter result and user summary.
7. Empty shot: emit the cloned folder record with an empty `MediaVec` and no clip entries. A project with zero shots still emits the named top bin with no children.
8. Ensure there are no duplicate XML record IDs among all generated `DbId`/`UniqueMediaPoolItemId` values. Preserve opaque GUID-like values inside compressed metadata blobs; the successful clone import only required the outer structured IDs and parent references to be regenerated.
9. Preserve the template `project.xml` timeline vectors as empty. Do not add timeline nodes.
10. Emit ZIP members in deterministic order: `project.xml`, Master folder, root folder, then child folders in Shotlink order. Use Deflate and UTF-8 XML without a BOM, matching the proven template behavior.

### 4. Implement `ResolveBinExporter`

1. Keep `Name = "Resolve Bins (.drb)"`, `DefaultExtension = ".drb"`, and `SupportsSaveDialog = true`.
2. Validate non-null shots and destination. Normalize destination to a full path, ensure its parent exists or return a clear I/O failure, and derive root bin name from the file name without extension.
3. Build the archive using `ResolveDrbTemplateProvider`, `ResolveDrbArchiveBuilder`, and `ResolveClipPayloadCodec`.
4. Missing media policy: retain the path reference even if `IsMissing` is true, because Resolve can import bins with external path references. Count missing clips and report the count in the existing export summary; do not copy media.
5. Unsupported media template or malformed metadata: skip only that clip, add a human-readable error, and continue exporting remaining shots/clips. A failure to read template, corrupt output, or write destination fails the full export.
6. Write to a unique temporary sibling file. Honor cancellation before work and between bins/clips; dispose archive/streams; on success replace/move temp to the selected destination; on cancellation/error remove temp and leave the previous destination untouched. Report progress 0–100.
7. Return `ProjectExportResult` with destination, exported shot count, missing count, and per-item errors using the established result contract. Log details through `ILogger<ResolveBinExporter>`.

### 5. Wire the Transfer UI

1. Add `Resolve Bins (.drb)` to the existing Export `MenuFlyout` in `MainWindow.axaml`, enabled only when a project is open, and route it to `OnExportResolveBinsClicked`.
2. In `MainWindow.axaml.cs`, resolve the existing exporter from `TransferPane.AvailableFormats` by `ResolveBinExporter` type.
3. Open `StorageProvider.SaveFilePickerAsync` with title `Export Resolve Bins`, default extension `drb`, filter `*.drb`, overwrite prompt, and suggested name based on the active project name. On cancel, return without status changes.
4. Ensure `.drb` is present exactly once in the chosen path. Pass the chosen path unchanged otherwise; the Core exporter derives the top-bin name from its base filename.
5. Call the existing `TransferPaneViewModel.ExportAsync` path. Preserve current progress/status behavior and avoid concurrent exports. Do not alter JSON/folder exporters or clip drag behavior.

### 6. Automated tests

Replace the current stub-only `ResolveBinExporterTests` with focused tests using the embedded sample and existing `TempFolder` helper:

1. Output is a readable ZIP with the expected hierarchy and no timeline records.
2. Top-bin name equals destination base name; child bins equal shot names and preserve shot order, including empty shots.
3. Clip membership and ordering match each `ExportableShot`; cloned records have unique `DbId`/`UniqueMediaPoolItemId`; every `MpFolder` reference resolves to its parent folder ID.
4. Clip payload decodes to the requested absolute path and filename, including Unicode and variable UTF-8 byte lengths; re-decoding preserves unrelated payload bytes.
5. Existing template's MP4/WebM fixture media use correct template record; unsupported extensions are skipped and included in errors/counts.
6. Duplicate basenames in different directories remain distinct via distinct path payloads.
7. Missing media path is retained and counted.
8. Existing destination replacement, cancellation cleanup, write-failure cleanup, progress completion, and logger/result behavior.
9. DI resolves one `ResolveBinExporter`; exporter name and extension match the menu contract.
10. Tests are structural and deterministic; do not require Resolve installed. Keep the successful manual Resolve fixtures in `misc/` as golden samples and do not overwrite them.

### 7. Desktop and Resolve acceptance

1. Run `dotnet build Shotlink.slnx` and `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
2. Run the app and open a project with MP4 and WebM clips, several shots, an empty shot, and one missing media reference.
3. Transfer → Export → Resolve Bins (.drb) opens a `.drb` save picker. Cancel has no side effects.
4. Save as `test-export`; output is `test-export.drb` and top bin is `test-export`.
5. Import the app-generated file into Resolve 21.1.1. Verify exact bin/clip counts and order, Unicode names, correct media paths/Online status for existing files, and no timeline created.
6. Import with a duplicate bin name and record Resolve collision naming without promising a specific suffix.
7. Confirm missing/unsupported clips are reported in the app summary and do not corrupt supported clips.
8. Confirm JSON export, folder-tree export, and clip drag still work.

## Scope boundary

The implementation targets the verified Resolve 21.1.1 template and the tested video payload structure. It does not create timelines, copy media, or claim compatibility with untested Resolve versions. For unsupported clip/container types, skip with an explicit error instead of fabricating Resolve metadata. The app-generated full archive must still pass the Resolve acceptance test above before the feature is considered complete.
