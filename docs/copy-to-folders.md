# Copy to Folders

**Copy to Folders** copies the media linked to your shots into a folder tree sorted by shot. Source files are only read; they are never moved or deleted.

## Layout

Pick a destination folder and a title. Shotlink creates:

```
<destination>/<title>/
    <Shot name>/
        clip1.mp4
        clip2.mov
    <Another shot>/
        ...
```

- Shot subfolders use the shot name with characters that are invalid in file names replaced; an empty name falls back to the shot id.
- If `<title>` already exists, a numeric suffix is added instead of overwriting it. Choose a destination with enough free space; the dialog estimates the copy size and warns for large transfers.
- All shots in the project are exported, in shot order.

## Name collisions

If two clips in one shot folder share a file name (or two shots sanitize to the same folder name), nothing is overwritten. The later file is written as `name.ext - 1.ext`, `name.ext - 2.ext`, and so on, and the summary reports the number of collisions.

## Missing files and errors

- Clips whose media cannot be found are **skipped and counted** as missing. Media access may also be blocked until you approve its location.
- A copy failure for one file is recorded in the error list and does **not** stop the rest of the export.
- A summary reports copied, missing, collision and error counts. Cancelling retains completed copies and reports the remaining items as cancelled. Partial files created by the operation are cleaned up when possible.
- Closing the project, opening another one or exiting Shotlink cancels a running copy in the same way.

This export is a media copy, not a timeline. For a data record of shots and clips, use the [JSON manifest](manifest-schema.md).
