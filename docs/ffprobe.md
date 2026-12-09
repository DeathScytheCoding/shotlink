# FFprobe setup

Shotlink uses **FFprobe** (part of FFmpeg) to read duration, resolution and codec. **FFprobe is not bundled with Shotlink 1.0**; install it yourself.

## Install

1. Download an FFmpeg build for Windows that includes `ffprobe.exe` (for example from ffmpeg.org).
2. Either add the folder containing `ffprobe.exe` to your `PATH`, **or** set the environment variable `FFPROBE_PATH` to the full path of `ffprobe.exe`.
3. Restart Shotlink.

## Lookup order

1. `FFPROBE_PATH`, if it points to an existing file.
2. The first `ffprobe.exe` found on `PATH`.

## If FFprobe is missing or fails

Shotlink still works. Files are added, linked and exported; their duration, resolution and codec simply stay blank. A failure on one file (30-second timeout per file) never stops a scan. After installing FFprobe, press **Refresh** on the Link page to read metadata for files already in the project.
