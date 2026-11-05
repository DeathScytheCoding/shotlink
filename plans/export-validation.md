# Manual Validation: Transfer Page Media-Bin Export

> Scope: **Manual, application-level validation** of the Transfer page export feature. This is not
> a unit-test checklist (those live in `tests/Shotlink.Tests/Projects/Export/`) — it is the
> end-to-end, GUI-level acceptance the task requires. It covers the implemented formats: the custom
> **Shotlink JSON bin manifest** and the **Folder Tree**.
>
> Format status reminder: **XML**, **AAF**, and **EDL** in the dropdown are disabled placeholders
> (no exporter). Native Resolve `.drb` is a gated stub that fails fast — it is NOT a shipped format.
> See `plans/transfer-page.md` §5, `plans/transfer-aaf-export.md`, and `plans/resolve-drb-export.md`.

---

## 1. Build & run

```powershell
# Build (expect 0 warnings / 0 errors)
dotnet build Shotlink.slnx

# Run the desktop app
dotnet run --project src/Shotlink.Desktop
```

- The database is created lazily at first use: `%APPDATA%/Shotlink/shotlink.db`.
- The Transfer page export dropdown is **disabled until a project is open**
  (`ExportBtn.IsEnabled="{Binding ProjectBar.IsProjectOpen}"`).

---

## 2. Scenario data

You need a project with a spread of shot/clip states so the export output is easy to verify:

| Shot | Expected clip state |
|------|---------------------|
| Shot A | 2–3 linked clips, all present on disk |
| Shot B | **Empty shot** — zero linked clips |
| Shot C | 1–2 linked clips, then **move or delete** the underlying media file so it is missing/moved |
| (optional) Shot D | A clip with a `RelativePathHint` so relative-hint resolution is exercised |

How to create it: open (or create) a project on the Shot page, use **Add Video Files** to add real
media, then link clips to shots from the Link page (or wherever linking is exposed). For Shot C,
delete or relocate the media file on disk *after* linking, so the `FileEntry` still exists but the
resolved path no longer exists.

---

## 3. Export — Shotlink Bin Manifest (.json)

1. Open the scenario project.
2. Navigate to the **Transfer** tab.
3. Click the **Export** dropdown button in the right-pane toolbar.
4. Select **Export to Shotlink Bin Manifest (.json)**.
5. Choose a save location and file name (default extension `.json`), then save.
6. The status bar shows a summary such as
   `Exported N shot(s) to file '…json'; M missing clip(s)`.

---

## 4. Verify the JSON output

Open the saved `.json` and check each item below against the model. The documented shape is:

```json
{
  "shotlinkBinManifest": "1.0",
  "project": { "name": "…", "id": "…" },
  "bins": [
    {
      "name": "Shot A",
      "notes": "… or omitted",
      "clips": [
        { "clipId": "…guid", "fileName": "C0001.mov", "path": "C:/abs/path/C0001.mov",
          "missing": false, "durationSec": 12.5, "width": 3840, "height": 2160,
          "codec": "H265", "bytes": 1048576 }
      ]
    }
  ]
}
```

Check:

- **One bin per shot.** Every shot in the project appears exactly once under `"bins"`, including
  the empty shot (Shot B) — it has a `"clips": []` array, not a missing bin.
- **Correct clip names/paths.** Each clip's `"fileName"` matches the linked media, and `"path"` is
  the resolved absolute path (forward-slash separators). Relative hints are expanded against the
  project root.
- **Missing flags correct.** Clips whose media was moved/deleted (Shot C) have `"missing": true`.
  The status-bar summary's missing count should match the number of `"missing": true` entries.
- **No timeline / sequence nodes.** The JSON contains only `"shotlinkBinManifest"`, `"project"`,
  and `"bins"`. There must be **no** timeline, sequence, Mob, track, or composition element
  anywhere — the Core model has no timeline types, so none can be emitted.
- **Determinism.** Re-run the export to a second file and diff them — output should be byte-identical
  (stable shot order = creation order, stable clip order = `ShotClip.Order`).
- **Clip linked to multiple shots** (if applicable): a `FileEntry` referenced by two `ShotClip`s
  appears under each shot it belongs to, each with its own resolved path.

---

## 5. Verify the Folder Tree export

1. Transfer tab → **Export** dropdown → **Export to Folder Tree**.
2. Pick a destination **folder** (a folder picker, not a save-file dialog).
3. Verify a root folder is created containing **one per-shot subfolder** (shot name, sanitized, or
   the shot id when empty), each holding the linked media **copied** from its resolved path.
4. Missing-media clips are **skipped and counted** — they do not appear on disk, and the summary
   reports their count. Existing destination files are overwritten.
5. No timeline/sequence concept is involved; this is purely a folder tree of media.

---

## 6. Resolve import & verification

### 6.1 Important: the JSON manifest is a Shotlink-owned format

The Shotlink JSON bin manifest is **not a Resolve-native format**. There is **no Resolve importer
script or plugin yet** — building one is a **future step**. Therefore, "importing into Resolve"
today means **manual inspection** of the artifact to prove the model is correct, **not** an actual
Resolve import. The steps below verify the artifact a real importer would need.

### 6.2 Manual artifact inspection (current reality)

1. Open a **new/empty Resolve project** (no timeline) for reference.
2. Review the `.json` per §4. Confirm the structure a Resolve importer must consume:
   - one bin per shot with the correct name,
   - each clip's absolute `path` and `missing` flag,
   - no timeline/sequence nodes.
3. For the folder-tree export, confirm the folder structure Resolve would turn into bins via
   *Add Folder to Media Pool* (§5).

### 6.3 What a Resolve import would verify (once an importer exists)

Document these as the acceptance target for a future Resolve importer/plugin:

- **One bin per shot**, named correctly.
- **Correct media links**: Resolve resolves each clip's stored path; online clips link, and
  missing/offline clips are flagged **without crashing the import**.
- **No timeline / sequence is created** — only bins + clips land in the Media Pool.
- **Bin-name suffix**: Resolve appends the word **"import"** to an imported bin's name to avoid
  clashes, so "Shot A" becomes "Shot A import". This is expected Resolve behavior, not a bug.
- **External-media relink** may prompt a manual relink when paths differ from disk (reliability is
  MEDIUM — see §8).

### 6.4 Folder-tree import path in Resolve (works today, no importer needed)

If using the folder-tree format instead of the manifest:

1. Resolve → **Media** page.
2. Right-click in the Media Pool → **Add Folder to Media Pool** (create bins), and select the
   exported root folder.
3. Verify the folder structure becomes bins (one per shot) with the copied media, and that no
   timeline/sequence is created.

---

## 7. UI checks

- The **Export** dropdown renders via `MenuFlyout` (not `ContextMenu`) — no AVLN3000 warning.
- Enabled items: **Export to Shotlink Bin Manifest (.json)** and **Export to Folder Tree**.
- Disabled items: **Export to XML**, **Export to AAF**, **Export to EDL** — these stay disabled.
- The dropdown is disabled until a project is open.
- **Copy to Folders** remains a separate, standalone button and is unaffected by export.
- Drag-from-clip (when implemented) still works after export.

---

## 8. Known limitations

- **External-media relink reliability is MEDIUM.** Resolve resolves stored paths on import but may
  prompt a manual relink when the source drive differs; offline/missing media is a real possibility.
  Verify missing clips are flagged offline rather than crashing the import.
- **Resolve appends "import"** to imported bin names ("Shot A" → "Shot A import"). Expected, not a
  defect.
- **No Resolve importer for the JSON manifest yet.** Importing the Shotlink JSON bin manifest in
  Resolve today is manual inspection only. A Resolve importer (Studio plugin or small import script)
  is a **future step** — without it the manifest cannot be loaded directly into Resolve.
- **`.drb` native export is a gated stub, not functional.** `ResolveBinExporter.ExportAsync` always
  throws `NotSupportedException`. Do not attempt native `.drb` export as a working path. It becomes
  real only when a verified `.drb` schema or a Resolve-side JSON importer exists.
- **Missing media is reported, never fatal.** The export completes and reports the missing count;
  missing clips are excluded from the folder-tree copy but still flagged in the manifest.
- **Version sensitivity (future `.drb`).** Any future native `.drb` writer must target a specific
  Resolve version; `.drp`/`.drb` are version-dependent.
