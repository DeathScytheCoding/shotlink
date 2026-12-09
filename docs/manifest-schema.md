# Shotlink Bin Manifest schema

Exported with **Export > Export to Shotlink Bin Manifest (.json)**. It is a pretty-printed JSON file that **references** media by path; no media is embedded. It is a handoff record, not a timeline format.

## Versioning

The top-level key `shotlinkBinManifest` holds the format version (currently `"1.0"`).

## Structure

```json
{
  "shotlinkBinManifest": "1.0",
  "project": { "name": "My Film", "id": "0f8c2d52-0000-0000-0000-000000000000" },
  "bins": [
    {
      "name": "Shot 01",
      "notes": "Opening drone shot",
      "clips": [
        {
          "clipId": "b1d4c8e0-0000-0000-0000-000000000000",
          "fileName": "C0001.mov",
          "path": "C:/Footage/Day1/C0001.mov",
          "missing": false,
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
| `bins[]` | array | One entry per shot, **in the shot order set in the app**. |
| `bins[].name` / `notes` | string / string or null | Shot name and notes. |
| `bins[].clips[]` | array | Linked clips, in link order. Empty for shots with no clips. |
| `clipId` | string (GUID) | Stable id of the media entry. |
| `fileName` | string | File name with extension. |
| `path` | string | Resolved absolute path (relative hint first, then stored path), with forward slashes. |
| `missing` | boolean | `true` when the file was not found at `path` at export time. |
| `durationSec`, `width`, `height`, `codec` | number / string or null | Present only when FFprobe metadata is known. |
| `bytes` | number | File size in bytes. |

Missing clips are still listed (with `"missing": true`) so the record stays complete.
