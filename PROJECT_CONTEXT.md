> Last updated: 2026-11-06
> Session: Reverse-engineered the Resolve 21.1.1 `.drb` archive structure and validated template cloning, bin/clip ID remapping, and compressed media-path rewrites through Resolve imports.
> Branch: `feature/transfer-page` (working from `E:/Software Projects/shotlink`)

## What's In Progress

Implementation of native DaVinci Resolve bin (`.drb`) export from the Transfer page. The implementation-ready plan is `plans/resolve-drb-export.md`. The plan is based on the supplied Resolve archive and successful import tests, not a requirement for the coding agent to perform further format reverse engineering.

## Current State

- Transfer page UI, shot clip list, JSON bin manifest export, folder-tree export, and native clip drag-and-drop are implemented. See `plans/transfer-page.md` and `plans/transfer-page-drag-drop.md`.
- Transfer page Export dropdown currently offers **Shotlink Bin Manifest (.json)** and **Folder Tree**. XML, AAF, and EDL are disabled placeholders. Native Resolve `.drb` export is not wired into the menu yet.
- `ResolveBinExporter` remains a registered Core DI stub that throws `NotSupportedException`; replace it with the template-based writer described in `plans/resolve-drb-export.md`.
- DaVinci Resolve Studio 21.1.1 is available for manual/API integration validation. The current Resolve project was used for temporary tests; test bins were removed after each run.
- Reverse-engineering artifacts and proven fixtures are in `misc/`: the original `Shotlink Clips 1.drb`, successful root rename (`test-export.drb`), path fixture (`path-validation.drb`), alternate media fixture (`changed-path-validation.drb`), rewritten path test (`rewritten-path-test2.drb`), cloned clip test (`duplicated-clip-test2.drb`), and third shot-bin test (`third-shot-test.drb`). Scratch/failed variants may also be present; use only the successful artifacts named in the plan.

## Recent Decisions

- **Export model:** shots become bins and linked files become clips; no timeline or sequence is exported. `ExportQuery`, `ExportableShot`, and `ExportableClip` already provide ordered shots/clips and resolved media paths.
- **Native `.drb` strategy:** clone the supplied Resolve-authored ZIP/XML template and preserve opaque fields. Resolve 21.1.1 accepted a renamed root bin, a cloned clip with remapped outer IDs and a changed parent-folder reference, a cloned third shot bin with fresh IDs, and rewritten compressed payloads with path/name length updates. The implementation recipe and test evidence are in `plans/resolve-drb-export.md`.
- **`.drb` binary facts:** a `.drb` is a Deflate ZIP with `project.xml` and `MediaPool/.../MpFolder.xml` files. Bin/clip hierarchy is represented with `Sm2MpFolder`, `Sm2MpVideoClip`, `DbId`, `UniqueMediaPoolItemId`, and `MpFolder` references. Video clip `Clip` payloads use a big-endian version/length header, marker `0x81`, and a Zstandard frame. Preserve unknown payload bytes while updating the observed path/name fields and encoded lengths.
- **Version scope:** the proven template and imports target DaVinci Resolve 21.1.1 (`DbAppVer="21.1.1.0010"`). Do not claim compatibility with other Resolve versions without separate templates and import validation.
- **Resolve scripting limitation:** `Folder.Export` exported only the selected child folder in a test with a parent containing two subfolders. Use ZIP/XML template cloning for full-tree authoring; do not build on `Folder.Export` for this feature.
- **AAF bin-only is not suitable:** AAF import is timeline-centric and does not provide the required multiple named shot bins without creating a timeline. Keep AAF disabled (see `plans/transfer-aaf-export.md`).
- **JSON manifest:** remains a Shotlink-owned interchange format with no native Resolve importer. Folder-tree export is the current Resolve-friendly fallback.
- **Drag payload:** Avalonia 12 native file transfer (`DataFormat.File` containing an `IStorageFile`) sends the original media file. Advertise Copy only; skip missing media and recheck existence immediately before drag. The pointer travel threshold is 5 device-independent pixels.

## Landmines

- **Core must not reference Avalonia.** Keep `.drb` writing and archive/XML logic in Core; keep save-picker code in Desktop.
- **Database lifetime:** `DbContextOptions<ProductionContext>` may be singleton, but use a short-lived `ProductionContext` per operation. `TransferPaneViewModel.DbOptions` and `ProjectRoot` are re-pointed when the active project changes.
- **Export registration:** exporters are singleton `IProjectFormatExporter` services in `src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs`; `TransferPaneViewModel.AvailableFormats` is the UI's exporter list. The code-behind currently selects JSON/folder exporters by CLR type; update that orchestration for Resolve export.
- **`.drb` XML:** `project.xml` contains a Resolve element with `::` in its name that the default `XmlDocument` parser rejected. Use a compatibility-preserving parser/normalization for `project.xml`; do not drop unknown elements. `MpFolder.xml` can be cloned with structured XML APIs.
- **Do not clone XML with regex.** Nested `<Element>` nodes caused an incomplete clip clone. Use `XmlDocument.ImportNode` or equivalent and operate on direct `MediaVec/Element/Sm2MpVideoClip` nodes.
- **Record identity:** assign fresh GUIDs to cloned `DbId` attributes and `UniqueMediaPoolItemId` values; update each clip `MpFolder` to its output shot-bin `DbId`. Keep a bin's parent `MpFolder` pointing to the output root bin. The successful tests establish this outer-record remapping pattern.
- **Path payload:** never raw-replace bytes in the compressed `.drb`. Decompress Zstandard payload, mutate the path/name fields, update both encoded UTF-8 name lengths when needed, recompress, and update the outer length. Preserve all other opaque bytes. Automated tests should include paths/filenames whose encoded lengths change and Unicode names.
- **Media templates:** retain complete Resolve-authored clip subtrees and metadata. Different codecs/containers have different metadata; do not reuse an MP4 template for all media types without validation. The MP4 and WebM fixtures are in `misc/`.
- **ZIP tree:** child-bin XML entries use numbered path components such as `000_Shot 1/MpFolder.xml`; emit all hierarchy entries and consistent parent references. The `Folder.Export` scripting API did not preserve the full tree in the control test.
- **Filename contract:** the chosen save-file base name must determine both the `.drb` filename and top-level bin name; shot names form child bins. Ensure `.drb` is appended exactly once.
- **Avalonia export dropdown:** use `MenuFlyout`, not `ContextMenu` (AVLN3000). Keep current drag-and-drop behavior intact.
- **Transfer clip path/missing state:** use `PathResolver`'s project-resolved path. Core view models remain UI-independent and follow the existing log-and-clear error pattern.
- **SQLite initialization:** use migrations (`MigrateAsync`/test `Migrate()`), never `EnsureCreated`.

## Resume Here

Implement `plans/resolve-drb-export.md` in order: add a versioned Resolve 21.1.1 template/payload helper and template-based `ResolveBinExporter`; add automated structure, ID, ordering, Unicode, path-length, and failure tests; wire **Resolve Bins (.drb)** into the Transfer Export dropdown with a native `.drb` save picker; then import a complete Shotlink-generated archive into Resolve and verify the full shot/bin/media tree. The format reverse engineering is sufficiently validated for implementation; Resolve round-trip validation of the finished application exporter remains required.

## Completed

- Page navigation (`plans/page-navigation.md`), Shot page editor (`plans/shot-page-editor.md`), CSV import (`plans/csv-import.md`), Transfer page (`plans/transfer-page.md`), JSON bin manifest, folder-tree export, and native clip drag-and-drop are implemented.
- `.drb` reverse-engineering and fixture validation documented in `plans/resolve-drb-export.md`: root rename, changed media path with a variable-length filename, cloned clip identity/parent references, and cloned third shot bin all imported successfully in Resolve 21.1.1.
- This context update does not implement the `.drb` exporter. No build or test suite was run for this documentation-only change.

## Environment & Setup

- .NET 10, EF Core 9 (SQLite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx` (solution is `.slnx`, not `.sln`). Tests: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
- SQLite native patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` in the Core project file.
- EF migrations use `dotnet-ef`; the repository reports version 10.0.13 installed.
- DB lives at `%APPDATA%/Shotlink/shotlink.db`; it is initialized lazily through `MigrateAsync`.
