# Plan: Resolve `.drb` Bin Export — Feasibility Investigation & Design Document

> Scope: **Investigate ONLY.** No code written, no files modified by this investigation beyond this plan.
>
> Authoritative verdict: **A byte-compatible Resolve `.drb` writer is NOT feasible from verified knowledge.** The `.drb` internal schema is undocumented, and the only known reverse-engineering effort (the `theRealAi/drpEditor` toolkit) explicitly handles only the `.drp` project format and states `.drb` is unknown. This document records the verified `.drb` behavior, flags every unverified assumption, recommends the fallback, and designs a format-neutral Core exporter that stays ready to switch to native `.drb` if/when a verifiable schema or a Resolve-side importer becomes available.

---

## 1. Confidence legend

| Tag | Meaning |
|-----|---------|
| **[HIGH]** | Verified against a credible source (official Blackmagic manual, multiple independent community confirmations, or the reverse-engineering toolkit's own documented findings). |
| **[MEDIUM]** | Strongly supported by community consensus / repeated independent reports, but no authoritative spec. |
| **[UNVERIFIED]** | Plausible inference or assumption. Must be validated empirically before implementation. Do not build on this alone. |

---

## 2. What IS a `.drb` file exactly?

### 2.1 File type — **UNVERIFIED for internal structure, HIGH for external behavior**

- **`[HIGH]` The `.drb` extension = "DaVinci Resolve Bin file."** Confirmed by Blackmagic's official *Editor's Guide* (Resolve 20), which states: *"This will create a DaVinci Resolve Bin file (.drb), which can be imported into another DaVinci Resolve system, along with the clips' transcriptions."*
- **`[UNVERIFIED]` The internal container format is NOT documented anywhere public.** There is no spec, no reverse-engineered schema, and no open-source writer/parser. The `theRealAi/drpEditor` toolkit (the sole known Blackmagic-format reverse-engineering effort) handles `.drp` only and explicitly lists `.drb` as an open unknown. **Do not assume `.drb` is ZIP+XML just because `.drp` is** — that inference is explicitly unverified and risky.
- **`[MEDIUM]` Relationship to `.drp`/`.drt`:**
  - `.drp` = **`[HIGH]`** ZIP archive of XML files (magic `PK\x03\x04`), a dump of Resolve's project database (`project.xml`, `SeqContainer/*.xml` per timeline, `MediaPool/…/MpFolder.xml` per bin, `Gallery.xml`). **No media** — only references by path. Confirmed by `drpEditor` notes + CutConvert.
  - `.drt` = **`[HIGH]`** "DaVinci Resolve Timeline file" — a binary file that transfers a **timeline** (contains only timeline info, no media). Official Blackmagic description.
  - `.drb` = **`[HIGH]`** the **bin** counterpart. Transfers **bin structure + clip metadata**, no media.

### 2.2 Per-bin vs single file

- **`[HIGH]` One `.drb` file = one exported bin (and its subtree).** Export is invoked *on a selected bin* (right-click → **Export Bin**, or `File → Export → Export Bin` while a bin is selected). The user in the Blackmagic tutorial named the file "bin structure" and exported a whole folder subtree from one selected bin. So a `.drb` corresponds to **one bin node and everything nested under it** — not an arbitrary single flat bin, not the whole media pool, not multiple unrelated bins in one file.
- **Implication for Shotlink:** each **shot → one `.drb` file**, one named bin per shot. This maps cleanly to the shot→bin model. (A single `.drb` containing the entire per-shot tree is not supported by the export model; you would need one file per shot, which is exactly what we want.)

### 2.3 Internal schema / nesting — **UNVERIFIED, cannot be responsibly specified**

- **`[UNVERIFIED]` Do not fabricate field names or nesting for `.drb`.** The format is undocumented. Even the `.drp` schema (which *is* partially known) is described by `drpEditor` as "undocumented and version-dependent," matched by heuristic *patterns* rather than exact tags, with UUID identity and hex-encoded `Fields`/`FieldsBlob` blobs. `.drb` has no comparable public reverse engineering.
- **`[HIGH]` What `.drb` carries (content-level, not byte-level):** bin structure (nested folders/bins with names), the clips within, and clip **metadata** (name, transcription, and — per the manual — In/Out points, conform data). The manual explicitly says `.drb` *"carries timelines, metadata and In/Out points along with the clips"* when you export a bin that contains those. **This is a critical nuance — see §4.3.**

---

## 3. Can `.drb` represent multiple named bins each referencing external media, with NO timeline?

### 3.1 Named bins

- **`[HIGH]` Bin names ARE encoded.** Resolve bin names come from the bin's `Clip Name` field (distinct from the file name; editable independently). Exporting a named bin preserves that name on import.

### 3.2 External media references

- **`[HIGH]` `.drb` references external media by path; it does NOT embed media.** The davinciresolveclub guide: *"the bin file isn't a copy of the logos, audio, titles or clips on disk"*; you *"back up the referenced source media separately."* The Resolve 20 manual: on import, *"Any clips listed in the .drb file will be automatically imported into the current project, together with their associated metadata. If the source media is in the [reachable location]"* — i.e. Resolve resolves the stored path and links it.
- **`[MEDIUM]` Resolve resolves the stored path on import; reliability of auto-match is community-reported, not guaranteed.** The import tutorial shows the *"search new folder / no matches found for one media pool clip"* relink prompt when paths differ — meaning Resolve tries to locate referenced media by stored path/name and falls back to a manual relink prompt. So **absolute or relative path fidelity matters**, and offline media is a real possibility. This is consistent with the AAF plan's finding that external-media relinking is fragile.
- **`[MEDIUM]` Clip metadata (name, duration, resolution, codec, timecode, reel/name):** `.drb` carries clip metadata on export/import. Exact field coverage (whether duration/resolution/codec/reel-name are persisted) is **`[UNVERIFIED]`** — treat as "some metadata survives; do not assume every Shotlink `FileEntry` field round-trips."

### 3.3 Can a `.drb` contain ONLY media references with NO timeline/sequence? — **The key requirement**

- **`[HIGH]` Yes — a `.drb` of a bin that contains only clips (no timeline) is the normal, supported case.** Exporting a bin holds clips + structure; a timeline is only carried *if the exported bin contains a timeline*. The DRT format is the timeline carrier; DRB is the bin carrier. Exporting a media-only bin → importing yields bins + clips, **no timeline**.
- **`[HIGH]` BUT the export is bin-scoped, so "one `.drb` = one named bin subtree" is the constraint.** To get *N* named shot bins, produce *N* `.drb` files (one per shot), then import each. Each import creates that one named bin (with "import" appended by Resolve to avoid clashes) containing that shot's clips.
- **`[MEDIUM]` Import creates bins in the Media Pool, does not create a timeline — `[HIGH]` on the "no timeline" claim, `[MEDIUM]` on exact placement.** `File → Import → Import Bin` / right-click → **Import Bin** adds the bin(s) to the media pool. Multiple confirmed reports of drag-drop import into the bin area. **`[MEDIUM]`** whether imported media-only bins land under *Master* or a chosen parent bin is user-controlled at import time; record it in manual steps.

> **Verdict on the key requirement:** A media-only `.drb` imported without a timeline produces named bins + external-media clips and **no timeline**. This satisfies Shotlink's requirement *at the behavior level*. **The blocker is not behavior — it is byte-level authorability** (§5).

---

## 4. Known working structure / reverse-engineered examples

- **`[UNVERIFIED]` There is NO public reverse-engineered `.drb` example.** No minimal hand-crafted `.drb` that Resolve accepts exists in any public repo, forum, or gist. Any "field-level target schema for `.drb`" I produced from memory would be fabrication. I explicitly refuse to provide one.
- **`[HIGH]` What IS documented (behavior, not bytes):**
  - Magic/format: `.drb` extension; internal bytes undocumented.
  - Top-level behavior: export selected bin → `.drb`; import `.drb` → bin + clips into media pool.
  - Identity: UUID-based object identity is a `.drp` fact (`[HIGH]`), not a `.drb` fact — do not assume `.drb` shares the same UUID model.
  - Metadata round-trips: name, transcription, In/Out points, conform data (`[HIGH]` for "carries metadata").
- **`[HIGH]` Resolve import naming behavior:** Resolve appends the word **"import"** to an imported bin's name to avoid clashes (davinciresolveclub + multiple forum reports). Document this so the user isn't surprised that "Shot 01" becomes "Shot 01 import".
- **`[MEDIUM]` Version sensitivity:** `.drp`/`.drb` are version-dependent (`[HIGH]` for `.drp` via `drpEditor`'s heuristic-matching note; `[MEDIUM]` inferred for `.drb`). A writer targeting one Resolve version may be rejected by another.

---

## 5. Risk assessment

### 5.1 Is byte-compatible `.drb` feasible from verified knowledge? — **NO**

- **`[HIGH]` Cannot be reliably reproduced.** No spec, no reference implementation, no parser, no community example. Blackmagic provides no public API to export/import bins from script in a way that exposes the bytes (the Scripting API can *operate on* bins at runtime, but cannot author a `.drb` file on disk from an external process — see §6.2).
- **`[HIGH]` Writing from memory/guess is explicitly unsafe.** The task instruction forbids it; doing so would produce files Resolve rejects or mis-parses, with no way to validate without Resolve itself.

### 5.2 Minimum viable structure

- **`[UNVERIFIED]` The smallest `.drb` Resolve accepts is unknown** because the format is unknown. We cannot state it without Resolve. Attempting to construct it blind is not a viable "minimum."

### 5.3 Recommended fallback — **EXPLICITLY RECOMMENDED**

Given §5.1, follow the task's fallback order:

1. **Native `.drb` — NOT selectable** as the default, because no verifiable schema exists to write a working file. (Keep it as a *future* option if/when a verifiable schema or a Resolve importer is built.)
2. **Custom Shotlink JSON bin manifest — RECOMMENDED primary deliverable.** Fully Shotlink-owned, testable, version-independent, and paired with documented manual import steps. This is an explicitly documented, user-approved alternative, NOT a silent substitution.
3. **Folder-tree export** — already implemented (`ClipFolderExporter`) and Resolve-compatible via "Add Folder to Media Pool (create bins)". Keep as the lowest-risk option.

> **Decision for the user (present, do not implement):** default to the **custom JSON manifest** (with folder-tree as the zero-risk fallback); treat native `.drb` as a tracked future capability gated on either (a) a verified `.drb` schema, or (b) a Resolve-side importer.

---

## 6. Core exporter design (format-neutral)

> Core stays UI-independent. The exporter is format-agnostic so native `.drb`, JSON manifest, and folder tree can be swapped behind one interface. The **behavioral contract** (shot→bin→clip + external refs, NO timeline) is enforced at the model layer regardless of format.

### 6.1 Format-neutral model

Reuse the model already specified in the AAF plan (`ExportableShot` / `ExportableClip`), which is correct and format-neutral:

```csharp
// src/Shotlink.Core/Projects/Export/ExportableClip.cs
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

// src/Shotlink.Core/Projects/Export/ExportableShot.cs
public sealed class ExportableShot {
    public Guid ShotId { get; init; }
    public string Name { get; init; } = string.Empty;        // -> bin name
    public string? Notes { get; init; }
    public int Order { get; init; }                           // per-shot order
    public IReadOnlyList<ExportableClip> Clips { get; init; } // ordered by ShotClip.Order
}
```

- **No timeline/sequence types exist anywhere in this model.** This structurally enforces the "no timeline" requirement — a format exporter cannot accidentally introduce one.
- **External media references only:** `ResolvedPath` is a filesystem path via the existing `PathResolver` (relative-hint → absolute). No media is embedded. This matches `.drb`'s external-reference behavior and the folder-tree behavior.

### 6.2 Data load (`ExportQuery`)

```csharp
// src/Shotlink.Core/Projects/Export/ExportQuery.cs
public static async Task<List<ExportableShot>> LoadShotsAsync(
    DbContextOptions<ProductionContext> options, string? projectRoot,
    CancellationToken ct)
```

- Short-lived `await using var context = new ProductionContext(options)`; `AsNoTracking()`.
- Per shot: `ShotClips.OrderBy(sc => sc.Order).Include(sc => sc.FileEntry)`.
- Resolve each `FileEntry` with the existing `PathResolver.Resolve(entry, projectRoot)`; set `ResolvedPath` + `IsMissing`.
- Group by `ShotId`; a shot with zero clips is still emitted (empty `Clips`) so empty shots are reportable.
- Mirrors `ClipFolderExporter.ExportAsync` exactly (same context pattern, same path resolution, same missing-handling).

### 6.3 Format-agnostic interface

```csharp
// src/Shotlink.Core/Projects/Export/IProjectFormatExporter.cs
public interface IProjectFormatExporter {
    string Name { get; }                       // "Shotlink Bin Manifest (.json)", "Resolve Bin (.drb)", "Folder Tree"
    string DefaultExtension { get; }
    bool SupportsSaveDialog { get; }          // true for file formats; folder tree uses folder dialog
    Task<ProjectExportResult> ExportAsync(
        IReadOnlyList<ExportableShot> shots, string destinationPath,
        CancellationToken ct, IProgress<int>? progress = null);
}
```

### 6.4 Implementations to build (implement JSON + folder-tree now; `.drb` as stub/future)

1. **`ShotlinkBinManifestExporter`** — **RECOMMENDED primary.** Writes a JSON manifest:
   ```json
   {
     "shotlinkBinManifest": "1.0",
     "project": { "name": "...", "id": "..." },
     "bins": [
       {
         "name": "Shot 01",
         "notes": "...",
         "clips": [
           { "clipId": "...", "fileName": "C0001.mov", "path": "C:/abs/path/C0001.mov",
             "missing": false, "durationSec": 12.5, "width": 3840, "height": 2160,
             "codec": "H265", "bytes": 1048576 }
         ]
       }
     ]
   }
   ```
   - Path strategy: store absolute `path` by default (matches `.drb` external-reference behavior); optionally store a forward-slash relative path (reuse `PathResolver.ComputeRelativePath`) for portability — **decide with user**; record both if feasible.
   - This file is fully under Shotlink control, deterministic, diffable, and unit-testable byte-for-byte.
2. **`FolderTreeExporter`** — reuse/adapt `ClipFolderExporter`'s per-shot folder logic (already produces shot-named folders). Resolve imports it via *Add Folder to Media Pool (create bins)* — no Resolve dependency, works today. `[HIGH]` supported behavior.
3. **`ResolveBinExporter`** — **STUB / future.** Interface present; implementation waits for a verifiable `.drb` schema OR a Resolve-side importer. If a verifiable schema is ever produced, this class is the single swap point. Document clearly that it must NOT be shipped as "working" until validated.

### 6.5 Result type

```csharp
// src/Shotlink.Core/Projects/Export/ProjectExportResult.cs
public sealed class ProjectExportResult {
    public required string DestinationPath { get; init; }   // file OR root folder
    public bool IsFolder { get; init; }
    public int ExportedCount { get; init; }
    public int MissingCount { get; init; }
    public int ErrorsCount { get; init; }
    public IReadOnlyList<string> Errors { get; init; } = Array.Empty<string>();
}
```

### 6.6 DI registration

In [`src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs`](src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs:1), register each exporter as a **singleton** (stateless, like `ClipFolderExporter` / `ProjectExporter`):

```csharp
services.AddSingleton<IProjectFormatExporter, ShotlinkBinManifestExporter>();
services.AddSingleton<IProjectFormatExporter, FolderTreeExporter>();
// services.AddSingleton<IProjectFormatExporter, ResolveBinExporter>(); // future, gated
```

Register a concrete default or a small factory/selector so the UI can pick one (mirrors the existing singleton pattern).

### 6.7 UI changes (Desktop only)

- [`TransferClipsPane.axaml`](src/Shotlink.Desktop/Views/TransferClipsPane.axaml:1) toolbar row: replace the two disabled buttons with a single [`DropDownButton`](src/Shotlink.Desktop/MainWindow.axaml:283) whose [`DropDownButton.Flyout`](src/Shotlink.Desktop/MainWindow.axaml:289) → [`MenuFlyout`](src/Shotlink.Desktop/MainWindow.axaml:290) → [`MenuItem`](src/Shotlink.Desktop/MainWindow.axaml:291) per format ("Shotlink Bin Manifest (.json)", "Resolve Bin (.drb)" [future], "Copy to Folders").
- Keep `MenuFlyout` (not `ContextMenu`) per `PROJECT_CONTEXT.md` (AVLN3000). Keep existing native drag behavior.
- Code-behind resolves the active project via `MainWindowViewModel.ActiveProject (IProjectSession)` `.Options` + `.ProjectRoot`, calls `ExportQuery.LoadShotsAsync`, then the chosen `IProjectFormatExporter.ExportAsync`, and surfaces `ProjectExportResult` via `MainWindowViewModel.ShowTransientStatus`. Core never references Avalonia.

### 6.8 Data flow

```
[Desktop] User taps Export DropDownButton → selects a format (MenuItem)
   → Desktop opens save-file dialog (or folder dialog for folder tree) via StorageProvider
   → resolve active project: MainWindowViewModel.ActiveProject.Options + .ProjectRoot
   → Core: ExportQuery.LoadShotsAsync(session.Options, session.ProjectRoot, ct)
        → List<ExportableShot> (shot→bin grouping, per-clip order, resolved paths, missing flags)
   → Core: chosen IProjectFormatExporter.ExportAsync(shots, destinationPath, ct, progress)
   → returns ProjectExportResult
   → Desktop shows status via MainWindowViewModel.ShowTransientStatus
```
- All DB on short-lived `ProductionContext`; no context shared across operations/tasks.
- Missing media reported (count + messages), never fatal; per-item failures logged via `ILogger`.

---

## 7. Test plan

### 7.1 Unit tests (in `tests/Shotlink.Tests/`, mirror `ClipFolderExporterTests` / `ProjectExporterTests`)

Fixtures: `TestDatabase` (temp SQLite via `Migrate()`), `TempFolder`, `NullLogger`. New: `ExportQueryTests`, `ShotlinkBinManifestExporterTests`.

- **shot→bin grouping:** multiple shots → multiple `ExportableShot`s, clips grouped correctly.
- **clip ordering per shot:** `ShotClip.Order` preserved (order 1 before order 0).
- **empty shots:** a shot with zero `ShotClip`s still appears with empty `Clips`.
- **missing media reporting:** seed a media file, delete it → `ExportableClip.IsMissing == true`, counted, not fatal.
- **relative vs absolute paths:** seed via `RelativePathHint` (as `ExportAsync_SkipsMissingClips` / `Copy_RepointsRelativeHintsToNewRoot` do); exporter resolves hint against `projectRoot`, records resolved path.
- **duplicate filenames across shots:** two shots each have `clip.mp4` in different folders → both retained with distinct resolved paths (no model collision).
- **clip linked to multiple shots:** one `FileEntry` referenced by two `ShotClip`s (composite key) → clip appears under each shot.
- **manifest determinism:** re-run export → byte-identical JSON (stable ordering, stable keys); known shot/clip names + paths appear; `missing` flag correct.
- **no timeline concepts:** assert the exported JSON contains only bins/clips — no timeline/sequence nodes (structural guarantee of the model).
- **per-format result contract:** each `IProjectFormatExporter` returns correct counts; cancelled token throws `OperationCanceledException`; progress advances 0→100%.
- **folder-tree exporter:** reuse `ClipFolderExporterTests` assertions (per-shot folders, missing skip, title-suffix never-overwrite, empty-name → Guid subfolder).

### 7.2 Manual Resolve validation (open a real Resolve, free or Studio)

1. Build (`dotnet build Shotlink.slnx`, 0 warnings/0 errors) and run (`dotnet run --project src/Shotlink.Desktop`).
2. Open a project; link clips to several shots (incl. one empty shot, one missing-media clip).
3. Transfer tab → Export dropdown → select **Shotlink Bin Manifest (.json)** → save.
4. Open a **new/empty Resolve project** (no timeline).
5. Validate the JSON manifest's structure against the schema in §6.4.
6. Import path — choose based on final format:
   - **JSON manifest:** run the (future) Resolve importer/plugin; verify bins + clips resolve. *If no importer exists yet, this step documents the manual reconstruction path.*
   - **`.drb` (future):** Media page → right-click a bin → **Import Bin**; verify bins created with correct names, clip count per bin matches, media links online/offline (record which), **no timeline/sequence** created.
   - **Folder tree:** Media page → right-click → **Add Folder to Media Pool (create bins)**; verify folder structure becomes bins.
7. Verify per-shot bin names, clip ordering, and that missing-media clips are flagged offline (import must not crash).
8. Confirm the Export dropdown renders via `MenuFlyout` (no AVLN3000), and drag-from-clip still works.

### 7.3 Explicit `.drb` gating checks (if native export is ever attempted)

- **`[HIGH]` Do NOT ship native `.drb` until one of these is true:** (a) a verified `.drb` schema exists, or (b) a Resolve-side importer for the JSON manifest exists. Until then, `.drb` is a documented future stub.
- Before any `.drb` attempt: export a bin from Resolve, open the `.drb` in a hex/ZIP inspector, and confirm the container + member XML against `drpEditor`'s `.drp` notes (same author, similar tooling) — treat as `[MEDIUM]` until a Shotlink-written `.drb` round-trips through Resolve.

---

## 8. Landmines (carry-over + new)

- `TransferPaneViewModel.DbOptions` is mutable; never share a `DbContext` across operations.
- Core must not reference Desktop/Avalonia.
- `DropDownButton.Flyout` needs a `MenuFlyout`, not a `ContextMenu` (AVLN3000).
- **`.drb` is undocumented — do not fabricate its schema.** The only known reverse-engineering effort handles `.drp` only; `.drb` internal bytes are unknown.
- **Import appends "import"** to bin names to avoid clashes — document in UI/help so users aren't surprised.
- External-media relink reliability is `[MEDIUM]`/`[MEDIUM]` — resolve paths carefully; surface offline/missing clearly.
- `.drp`/`.drb` are version-dependent — any future `.drb` writer must target a specific Resolve version.

---

## 9. Final recommendation

- **Primary deliverable: custom Shotlink JSON bin manifest** (`ShotlinkBinManifestExporter`) + folder-tree (`FolderTreeExporter`), behind the format-neutral `IProjectFormatExporter` interface, with `ExportQuery` producing the format-neutral `ExportableShot`/`ExportableClip` model.
- **Native `.drb`: blocked on verified schema or a Resolve importer — implement as a gated future stub, not a shipped feature.**
- **No timeline/sequence concepts** anywhere in the Core model — the "no timeline" requirement is enforced structurally.
