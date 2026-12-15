# Shotlink Bin Manifest schema

Exported with **Export > Export to Shotlink Bin Manifest (.json)**. It is a pretty-printed JSON file that **references** media by path; no media is embedded. It is a handoff record, not a timeline format.

## Versioning

The top-level key `shotlinkBinManifest` holds the format version (currently `"2.1"`). Version 2 adds an explicit privacy mode and separate path-redaction state. Version 2.1 distinguishes access-blocked and ambiguous media from files that are actually missing.

## Structure

```json
{
  "shotlinkBinManifest": "2.1",
  "privacy": "sharing",
  "project": { "name": "My Film", "id": "0f8c2d52-0000-0000-0000-000000000000" },
  "bins": [
    {
      "name": "Shot 01",
      "notes": null,
      "clips": [
        {
          "clipId": "b1d4c8e0-0000-0000-0000-000000000000",
          "fileName": "C0001.mov",
          "path": "media/C0001.mov",
          "pathRedacted": false,
          "missing": false,
          "accessBlocked": false,
          "ambiguous": false,
          "durationSec": 12.5,
          "width": 3840,
          "height": 2160,
          "codec": "hevc",
          "bytes": 1048576
        }
      ]
    }
  ]
}
```

## Fields

| Field | Type | Notes |
| --- | --- | --- |
| `project.name`, `project.id` | string | Active project's name and id; empty strings when unavailable. |
| `privacy` | string | `sharing` or `full`, the preset selected before export. |
| `bins[]` | array | One entry per shot, **in the shot order set in the app**. |
| `bins[].name` / `notes` | string / string or null | Shot name; notes are null in sharing mode and included in full mode. |
| `bins[].clips[]` | array | Linked clips, in link order. Empty for shots with no clips. |
| `clipId` | string (GUID) | Stable id of the media entry. |
| `fileName` | string | File name with extension. |
| `path` | string or null | Full mode uses the resolved absolute path. Sharing mode uses a project-relative path for media inside the project folder; external paths are null. Separators use forward slashes. |
| `pathRedacted` | boolean | `true` when sharing mode omitted an external, blocked or ambiguous path. Independent of whether media is missing. |
| `missing` | boolean | `true` only when the approved candidate was checked and no file was present. False when access is blocked or candidate selection is ambiguous. |
| `accessBlocked` | boolean | `true` when access was withheld because a stored path is unapproved, malformed or unsafe. |
| `ambiguous` | boolean | `true` when multiple approved candidates exist and the user must choose one. |
| `durationSec`, `width`, `height`, `codec` | number / string or null | Present only when FFprobe metadata is known. |
| `bytes` | number | File size in bytes. |

Missing clips are still listed so the record stays complete. The JSON export asks which preset to use before writing: **Sharing preset** omits notes and absolute paths, while **Full details** includes notes and absolute paths for trusted recipients or integrations. Copy to Folders does not use this JSON privacy choice.
