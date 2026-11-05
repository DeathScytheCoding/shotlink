# Plan: Transfer Page — "Export" dropdown (AAF feasibility + bin-only design)

> Authoritative decision: **AAF cannot reliably produce multiple shot bins in DaVinci Resolve
> without also creating a timeline/sequence.** Therefore the AAF-only design is **rejected** for the
> requested bin-only behavior. This document records the codebase findings, the verified AAF/Resolve
> analysis, the recommended alternative (Resolve native `.drb` bin format), and a downstream test
> plan. The Export dropdown architecture is preserved as requested.

---

## A. Codebase findings

### A.1 How the Transfer page renders export actions (and the dropdown pattern reused)

**Current UI (`src/Shotlink.Desktop/Views/TransferClipsPane.axaml` → `MainWindow.axaml` Transfer tab):**
- The Transfer page is a `<Grid ColumnDefinitions="*,Auto,*">`: left `ShotListPane`, a 1px divider,
  and the right `TransferClipsPane`.
- The right pane's toolbar row (`RowDefinitions="Auto,*"`) shows a title ("Clips") left-aligned and a
  right-aligned `StackPanel` of two `Button`s: **"Export as EDL"** and **"Copy to Folders"**, both
  `IsEnabled="False"` placeholders with `ToolTip.Tip="… Coming soon."`.
- These two buttons are the exact export actions the new dropdown must replace/extend.

**Avalonia dropdown/menu pattern already in the app (reuse this, do not invent a new one):**
- `src/Shotlink.Desktop/MainWindow.axaml` lines 283–294 — the **Import** toolbar uses
  [`DropDownButton`](src/Shotlink.Desktop/MainWindow.axaml:283) with a
  [`DropDownButton.Flyout`](src/Shotlink.Desktop/MainWindow.axaml:289) wrapping a
  [`MenuFlyout`](src/Shotlink.Desktop/MainWindow.axaml:290) containing a
  [`MenuItem`](src/Shotlink.Desktop/MainWindow.axaml:291) (`ImportCsvMenuItem`, `Click="OnImportCsvClicked"`).
- This is the canonical dropdown-in-toolbar pattern in Shotlink. The new Export control should be a
  [`DropDownButton`](src/Shotlink.Desktop/MainWindow.axaml:283) whose `MenuFlyout` lists the export
  formats. **Note from `PROJECT_CONTEXT.md`:** on this build, a `DropDownButton.Flyout` requires a
  `MenuFlyout`, not a `ContextMenu` (AVLN3000).

**Where UI changes go:** Desktop layer only (`TransferClipsPane.axaml` / `MainWindow.axaml` Transfer
tab). `Core` stays UI-independent.

### A.2 The exact shape of `TransferPaneViewModel`

File: [`src/Shotlink.Core/ViewModels/TransferPaneViewModel.cs`](src/Shotlink.Core/ViewModels/TransferPaneViewModel.cs:1)
- `public partial class TransferPaneViewModel : BaseViewModel` (CommunityToolkit source-gen).
- Ctor: `(DbContextOptions<ProductionContext> dbOptions, ILogger<TransferPaneViewModel> logger, PathResolver pathResolver)`.
- Properties:
  - `DbContextOptions<ProductionContext> DbOptions { get; set; }` — mutable, re-pointed by
    `MainWindowViewModel.OnProjectChanged` (mirrors `ShotList.DbOptions`). **Landmine:** mutable.
  - `ObservableCollection<TransferClipViewModel> Clips { get; }` — loaded clips for the selected shot.
  - `[ObservableProperty] bool _isLoading`, `_hasShot`, `_hasClips`.
  - `bool ShowNoClipsHint => HasShot && !HasClips` (derived).
- Method:
  ```csharp
  public async Task LoadForSelectedShotAsync(ShotItemViewModel? shot, string? projectRoot)
  ```
  - `shot == null` → clear + empty state.
  - Else: `await using var context = new ProductionContext(_dbOptions)`; query
    `ShotClips.Where(sc => sc.ShotId == shot.ShotId).OrderBy(sc => sc.Order).Include(sc => sc.FileEntry)`;
    build `TransferClipViewModel` per link (records resolved absolute path + missing state).
  - **No-throw:** catch → `_logger.LogError` + clear + `HasShot=HasClips=false`; `finally IsLoading=false`.
- How the active project's DB options are accessed: directly via the injected `DbContextOptions<ProductionContext>`
  field, re-pointed by `MainWindowViewModel` on project change. For an **export of the whole project** (not one shot),
  the exporter must read `DbContextOptions<ProductionContext>` from the active `IProjectSession.Options` (see C.3).

### A.3 `ClipFolderExporter` API contract (mirror this for the new exporter)

File: [`src/Shotlink.Core/Projects/ClipFolderExporter.cs`](src/Shotlink.Core/Projects/ClipFolderExporter.cs:1)
- `public sealed class ClipFolderExporter` — DI singleton (`ServiceCollectionExtensions.cs:37`).
- Ctor: `(ILogger<ClipFolderExporter>? logger, PathResolver pathResolver)`.
- Contract method:
  ```csharp
  public async Task<ClipExportResult> ExportAsync(
      DbContextOptions<ProductionContext> options,
      string destinationFolder, string title,
      CancellationToken cancellationToken = default,
      IProgress<int>? progress = null)
  ```
- Reads all shots + their `ShotClips` (incl. `FileEntry`) on a **short-lived** `ProductionContext`
  (`await using var context = new ProductionContext(options)`), via `AsNoTracking()`.
- `projectRoot` is derived from the store's connection string (`ProjectRootOf` → `ExtractDataSource`)
  so `PathResolver` can resolve relative hints; falls back to absolute `FileEntry.FilePath` when null.
- Per-file failures are recorded, not fatal; missing media skipped+counted; progress reported 0→100%.

**`ClipExportResult`** ([`src/Shotlink.Core/Projects/ClipExportResult.cs`](src/Shotlink.Core/Projects/ClipExportResult.cs:1)):
```csharp
public sealed class ClipExportResult {
    public required string DestinationFolder { get; init; }
    public int CopiedCount { get; init; }
    public int MissingCount { get; init; }
    public int ErrorsCount { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
}
```
**Reuse:** the new exporter should return an analogous result type (per-format success/missing/error
counts + messages) and reuse `PathResolver` for media resolution and the same `DbContextOptions`
short-lived pattern.

### A.4 `ProjectExporter` / XML / EDL exporter structure

- **`ProjectExporter`** ([`src/Shotlink.Core/Projects/ProjectExporter.cs`](src/Shotlink.Core/Projects/ProjectExporter.cs:1)) is
  a `.shotlink` **store-copy** exporter (`VACUUM INTO` + manifest stamping), NOT a media-interchange
  format. It does **not** contain XML/EDL/AAF exporters.
- **No EDL/XML/AAF exporter exists in the codebase.** The "Export as EDL" button is a **disabled
  placeholder** (`IsEnabled="False"`). So there is no existing AAF/EDL/XML code to mirror beyond the
  `ClipFolderExporter` pattern (A.3) and the DI/short-lived-context conventions.
- Reuse opportunities: `PathResolver` (media resolution), `ClipFolderExporter`'s
  `options → short-lived context → per-item work → result` shape, `IProjectSession.Options` for the
  active store, and the `IProgress<int>` progress plumbing.

---

## B. AAF compatibility analysis (decisive — verified, not assumed)

### B.1 What AAF actually is

Verified against the AMWA AAF Object Specification (`ms-01-aaf-object-spec.pdf`) and Edit Protocol
(`as-01-aaf-edit-protocol-spec.pdf`), plus pyaaf2 docs and TVTech:
- AAF is a **binary (CFB/OLE) interchange container** built on an object-based data model. Its building
  blocks are **Mobs**, which form a **Mob Chain** describing the derivation: physical source → file
  source → clip → composition.
- The primary editing object is the **CompositionMob** (a Timeline Mob) holding **MobSlots** (tracks)
  with source clips, filler, transitions, effect ops. A **MasterMob with no `Mob::UsageCode`** is a
  "clip" (Edit Protocol §6.7.1).
- **An AAF with *only* media objects (bins, no timeline/master sequence) is structurally atypical.**
  AAF's whole purpose is exchanging *editable compositions*. A media-only AAF is essentially an
  ingest/dailies file — which is what AVID produces, and it still carries a clip hierarchy, not an
  arbitrary user-defined bin tree.

### B.2 Can multiple bins be represented in AAF?

- Technically yes: AAF `MobClassificationCode` has `MobMaster` (root bin), `MobSubMob` (subbin),
  `MobPackage`, `MobUserDefined`, plus `MobSource`/`MobSequence`/`MobMasterClip`. SubMobs can model a
  bin hierarchy.
- **But Resolve does not reliably map AAF submob hierarchies to a per-shot bin tree.** The authoritative
  AVID→Resolve bin workflow (Niwa tutorial, 2025) is:
  1. Export AVID bin as **Tab-Delimited** metadata.
  2. **Create an empty sequence** and add all clips to it, then **export a *linked AAF for the sequence***.
  3. In Resolve: **create a bin and Import the AAF**, selecting **"Automatically import source clips into
     media pool"** → you get **one bin populated with all source clips** (not per-shot bins).
  4. Import metadata separately from the converted CSV.
- **This is decisive:** Resolve treats AAF as a **timeline/sequence import**, and even the "bin migration"
  workaround collapses everything into a **single** Media-Pool bin. AAF submob hierarchy is **not** a
  reliable mechanism for producing multiple named bins in Resolve.

### B.3 Can AAF reference external media without embedding?

- Yes, at the format level: MXF `FileDescriptor` + `DataDefinition` + a `MaterialPackage`/`Mob` with
  `MobID` and a `MediaReference`/`FileDescriptor` pointing at an **external** path (Edit Protocol §6.4:
  "Clip references to file source material stored externally to the AAF file"). This is the standard
  "ref clip / relink" mechanism (confirmed by AVID KB: imported AAF clips "automatically linked to the
  corresponding MXF media… check the location of the media").
- **Resolve's real-world behavior with external-only AAF media is poor:** the community reports
  widespread **"media offline / missing ~1350 of 1350"** relink prompts and per-format import errors
  when importing AAFs that reference external media. Matching Resolve's relink (by folder + name +
  duration) is fragile.

### B.4 What Resolve creates when importing such a file

- Resolve's AAF import is **timeline-centric**: it creates a **timeline/sequence** and populates the
  **Media Pool**. Import is invoked via `File → Import → AAF/EDL/XML` (or right-click → import in the
  Timelines bin). There is **no "import media-only AAF as bins, no timeline"** path.
- Resolve's own native bin export/import uses a **custom format (`.drb`)**, **not** plain AAF. AAF is
  Resolve's **timeline interchange** format; `.drp`/`.drb` are its **project/bin** formats.
- **Conclusion:** An AAF containing only media objects will **not** reliably yield multiple shot bins in
  Resolve; the closest Resolve behavior is a timeline + a single Media Pool bin, which (a) requires a
  timeline (violating the hard constraint) and (b) does not preserve per-shot bin structure.

### B.5 Application-specific limitations

- Resolve AAF import is version- and container-fragile (e.g. "Fast Import MXF not supported v9–v10",
  audio-track-only imports, "no list to process" on malformed EDL/AAF).
- External-media AAFs frequently require manual relinking to the source drive.
- AAF is a single-composition exchange artifact; it is the wrong tool for "organize media into named
  bins."

### B.6 Decision

**AAF is NOT feasible for the requested "shot bins only, no timeline" behavior in Resolve.**
Per the task's instruction, do **not** design an AAF exporter that creates a timeline, and do **not**
silently substitute another format inside an "AAF" class. Instead:

- **Recommended alternative:** **Resolve native `.drb` bin format** (Export Bin / Import Bin). It
  preserves bin structure and references external media **without embedding**; import adds "import" to
  the bin name. This is Resolve's canonical, no-timeline bin interchange format.
- **Alternative B (full Shotlink control):** a **custom JSON bin manifest** that Shotlink fully owns,
  paired with a Resolve-side importer (a Resolve Studio plugin or a small import script). This gives
  complete structural control but requires building the Resolve-side reader.
- **Option C (most portable, app-agnostic):** continue/extend the existing **"Copy to Folders"**
  per-shot folder tree. Resolve's "Add folder to Media Pool" imports folder structure as bins — no
  timeline, no Resolve dependency, works today. This is the lowest-risk artifact and should remain an
  option in the dropdown.

**Presented as a decision for the user (do not implement AAF):**
1. `.drb` native bin export (Resolve-native, preserves bins + external refs, no timeline) — **recommended.**
2. Custom JSON bin manifest + Resolve importer (full control, more work).
3. Folder-tree export (portable, app-agnostic, works today).

---

## C. Implementation design (format-neutral — NOT AAF/timeline)

> The architecture below is format-neutral so the Export dropdown can host any of the user's chosen
> formats (`.drb`, custom JSON, folder tree) behind one interface. **No AAF/timeline exporter is
> designed.** The `IProjectFormatExporter` abstraction lets the chosen format be swapped without
> touching the UI.

### C.1 New Core files (all UI-independent)

1. **`src/Shotlink.Core/Projects/Export/ExportableShot.cs`** — a **format-neutral data model** focused on
   shot/bin + media references, **not** timeline concepts:
   ```csharp
   public sealed class ExportableClip {
       public Guid ClipId { get; init; }
       public string FileName { get; init; } = string.Empty;
       public string ResolvedPath { get; init; } = string.Empty; // absolute, via PathResolver
       public bool IsMissing { get; init; }
       public TimeSpan? Duration { get; init; }
       public int? Width { get; init; }
       public int? Height { get; init; }
       public string? Codec { get; init; }
       public long FileSize { get; init; }
   }
   public sealed class ExportableShot {
       public Guid ShotId { get; init; }
       public string Name { get; init; } = string.Empty;       // → bin name
       public string? Notes { get; init; }
       public int Order { get; init; }                          // per-shot order
       public IReadOnlyList<ExportableClip> Clips { get; init; } // ordered by ShotClip.Order
   }
   ```
   This is the single abstraction every format exporter consumes. It carries the shot→bin grouping and
   per-clip ordering, and records resolved paths + missing state so each exporter can decide relative vs.
   absolute paths.

2. **`src/Shotlink.Core/Projects/Export/ExportQuery.cs`** — reads the active project's shots/clips into
   `List<ExportableShot>` on a short-lived `ProductionContext`, mirroring `ClipFolderExporter`:
   ```csharp
   public static async Task<List<ExportableShot>> LoadShotsAsync(
       DbContextOptions<ProductionContext> options, string? projectRoot,
       CancellationToken ct)
   ```
   - Uses `ShotClips.OrderBy(sc => sc.Order).Include(sc => sc.FileEntry)` per shot, `AsNoTracking()`.
   - Resolves paths with `PathResolver.Resolve(entry, projectRoot)`; sets `IsMissing` and `ResolvedPath`.
   - Groups by `ShotId`; a shot with no clips is still emitted (empty `Clips`) so empty shots are reportable.

3. **`src/Shotlink.Core/Projects/Export/IProjectFormatExporter.cs`** — the format-agnostic contract:
   ```csharp
   public interface IProjectFormatExporter {
       string Name { get; }          // e.g. "Resolve Bin (.drb)", "Shotlink Bin Manifest (.json)", "Folder Tree"
       string DefaultExtension { get; }
       bool SupportsSaveDialog { get; }      // true for file-based formats; folder tree uses folder dialog
       Task<ProjectExportResult> ExportAsync(
           IReadOnlyList<ExportableShot> shots, string destinationPath,
           CancellationToken ct, IProgress<int>? progress = null);
   }
   ```

4. **Implementations** (one per format the user selects — implement the chosen one(s) only):
   - `src/Shotlink.Core/Projects/Export/ResolveBinExporter.cs` → writes a **`.drb`-compatible** bin manifest.
     (Fidelity of nested bins / offline-link semantics must be validated manually — see D.2.)
   - `src/Shotlink.Core/Projects/Export/ShotlinkBinManifestExporter.cs` → writes a **custom JSON bin manifest**
     (list of `{ "name": bin, "clips": [ {path, ...} ] }`). Fully Shotlink-owned.
   - `src/Shotlink.Core/Projects/Export/FolderTreeExporter.cs` → reuses/adapts `ClipFolderExporter`'s per-shot
     folder logic (already produces shot-named folders).
   - **Do NOT create an AAF exporter.**

5. **`src/Shotlink.Core/Projects/Export/ProjectExportResult.cs`** — format-neutral result (mirror
   `ClipExportResult`):
   ```csharp
   public sealed class ProjectExportResult {
       public required string DestinationPath { get; init; }   // file OR root folder
       public bool IsFolder { get; init; }
       public int ExportedCount { get; init; }
       public int MissingCount { get; init; }
       public int ErrorsCount { get; init; }
       public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
   }
   ```

### C.2 UI changes (Desktop only)

- **`TransferClipsPane.axaml`** (Transfer tab toolbar row): replace the two disabled
  `Button`s ("Export as EDL", "Copy to Folders") with a single
  [`DropDownButton`](src/Shotlink.Desktop/MainWindow.axaml:283) whose
  [`DropDownButton.Flyout`](src/Shotlink.Desktop/MainWindow.axaml:289) contains
  [`MenuFlyout`](src/Shotlink.Desktop/MainWindow.axaml:290) → [`MenuItem`](src/Shotlink.Desktop/MainWindow.axaml:291)
  per format (e.g. "Resolve Bin (.drb)", "Shotlink Bin Manifest (.json)", "Copy to Folders").
  - Keep `ContextMenu`-avoidance (use `MenuFlyout`), per `PROJECT_CONTEXT.md`.
  - Keep the existing native-file **drag** behavior on clip rows (unchanged; `TransferClipsPane.axaml.cs`).
- **`MainWindow.axaml.cs`** (Desktop code-behind): the dropdown's `MenuItem.Click` handlers call the
  Desktop save/folder dialog (via the existing `StorageProvider` / folder dialog pattern) and invoke the
  Core exporter. Core never references Avalonia.

### C.3 DI registration

- In [`src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs`](src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs:1):
  register each format exporter as a **singleton** (they're stateless, like `ClipFolderExporter` /
  `ProjectExporter`), e.g.
  ```csharp
  services.AddSingleton<IProjectFormatExporter, ResolveBinExporter>();
  services.AddSingleton<IProjectFormatExporter, ShotlinkBinManifestExporter>();
  services.AddSingleton<IProjectFormatExporter, FolderTreeExporter>();
  ```
  (Register a concrete default or a small factory/selector if the UI must pick one.)

### C.4 Exact data flow

```
[Desktop] User taps Export DropDownButton → selects a format (MenuItem)
   → Desktop code-behind opens save-file dialog (or folder dialog for folder tree) via StorageProvider
   → resolves active project: MainWindowViewModel.ActiveProject (IProjectSession) .Options + .ProjectRoot
   → Core: ExportQuery.LoadShotsAsync(session.Options, session.ProjectRoot, ct)
        → builds List<ExportableShot> (shot→bin grouping, per-clip order, resolved paths, missing flags)
   → Core: chosen IProjectFormatExporter.ExportAsync(shots, destinationPath, ct, progress)
   → returns ProjectExportResult
   → Desktop shows status (copied/missing/errors) via MainWindowViewModel.ShowTransientStatus
```
- All DB work is on short-lived `ProductionContext` instances via `ExportQuery` and the exporters.
- No `DbContext` is shared across operations/tasks.
- Missing media is reported (count + messages), never fatal; per-item failures logged via `ILogger`.

---

## D. Test plan

### D.1 Unit tests (format-independent, in `tests/Shotlink.Tests/`)

Mirror `ClipFolderExporterTests` / `ProjectExporterTests` style; use `TestDatabase` (temp SQLite via
`Migrate()`), `TempFolder`, `NullLogger`. New fixture: `ExportableShotTests` or `ExportQueryTests`.

- **shot-to-bin grouping:** multiple shots → multiple `ExportableShot`s; each shot's clips grouped under it.
- **clip ordering per shot:** `ShotClip.Order` ordering preserved (order 1 before order 0).
- **empty shots:** a shot with zero `ShotClip`s still appears with empty `Clips` (reportable).
- **missing media reporting:** delete a seeded media file → `ExportableClip.IsMissing == true`, counted,
  not fatal.
- **relative vs absolute paths:** seed via `RelativePathHint` (like `ExportAsync_SkipsMissingClips` /
  `Copy_RepointsRelativeHintsToNewRoot`); exporter resolves hint against `projectRoot` and records the
  absolute resolved path.
- **duplicate filenames across shots:** two shots each have `clip.mp4` in different folders → both clips
  retained with correct distinct resolved paths (no collision in the model).
- **clip linked to multiple shots:** one `FileEntry` referenced by two `ShotClip`s (composite key) → the
  clip appears under each shot it belongs to.
- **per-format result contract:** each `IProjectFormatExporter` returns `ProjectExportResult` with correct
  counts; a cancelled token throws `OperationCanceledException`; progress advances 0→100%.
- **folder-tree exporter:** reuse `ClipFolderExporterTests` assertions (per-shot folders, missing skip,
  title-suffix never-overwrite, empty-name → Guid subfolder).

### D.2 Manual validation checklist (open in DaVinci Resolve)

1. Build (`dotnet build Shotlink.slnx`, 0 warnings/0 errors) and run (`dotnet run --project src/Shotlink.Desktop`).
2. Open a project; link clips to several shots (incl. one empty shot, one missing-media clip).
3. Transfer tab → Export dropdown → select chosen format → save.
4. Open **a new/empty Resolve project** (no timeline).
5. Import the produced artifact:
   - **`.drb`:** `Media page → right-click a bin → Import Bin` (or Project Library → Import Bin).
     Verify: bins created with correct names; clip count per bin matches; media links online (or
     intentionally offline — record which). Confirm **no timeline/sequence** was created.
   - **JSON manifest:** run the Resolve importer/plugin; verify bins + clips resolve.
   - **Folder tree:** `Media page → right-click → Add Folder to Media Pool`; verify folder structure as bins.
6. Verify per-shot bin names, clip ordering, and that missing-media clips are flagged offline (not crashing import).
7. Confirm the Export dropdown renders via `MenuFlyout` (no AVLN3000), and drag-from-clip still works.

---

## Landmines (carry-over from `PROJECT_CONTEXT.md`)

- `TransferPaneViewModel.DbOptions` is mutable; never share a `DbContext` across operations.
- Core must not reference Desktop/Avalonia (no `DisplayConverters`, no dialogs, no `StorageProvider`).
- `apply_diff` is unreliable — prefer `git checkout -- <file>` then `write_to_file` if a targeted diff fails.
- `DropDownButton.Flyout` needs a `MenuFlyout`, not a `ContextMenu` (AVLN3000).
- **Do not design an AAF/timeline exporter** — AAF cannot reliably produce shot bins in Resolve without a timeline.
