# Shotlink

[![Windows x64](https://img.shields.io/badge/Windows-x64-0078D4)](#installation)
[![MIT license](https://img.shields.io/badge/License-MIT-blue)](LICENSE)

Shotlink is a Windows desktop app that connects your shot list to the video files that cover it. It helps you see which shots still need footage, find clips in shot order, and hand off your coverage as a JSON record or a folder of media copies.

> **AI development disclosure.** Shotlink is developed with AI pair programming and agentic coding. In AI pair programming, the maintainer and the assistant work through decisions, code, and tests together. Agentic coding lets the assistant carry out multi-step tasks under the maintainer's direction. Vibe coding generally means prompting for a result and iterating by trying it, with less emphasis on inspecting the generated code. The maintainer is responsible for reviewing changes and deciding what ships.

The current release candidate, **`1.0.0-rc.3`**, targets Windows x64 and is packaged as a portable ZIP. The 1.0 stable release is still in preparation, and its features are complete. See [What's next](#whats-next) for the work left in 1.0 and the plan for 2.0. See the [release notes](docs/release-notes-1.0.md) and [Windows test checklist](docs/v1-manual-test-checklist.md).

## Features

- Plan shots by hand or import them from CSV, with notes and minimum clip counts
- Link several clips to a shot and see which shots are Missing, Incomplete or Complete
- Search and filter shots and media, and relink footage that has moved
- Preview clips with VLC and read metadata with FFprobe
- Hand off coverage as a JSON manifest or as media copied into per-shot folders

## Requirements

- Windows 11 25H2 or newer on x64 (Windows 10 22H2 is best effort)
- Optional: VLC 3.x x64 for video preview
- Optional: FFprobe for duration, resolution and codec

## Installation

Shotlink 1.0 supports **Windows 11 25H2 or newer on x64**. Windows 10 22H2 should also work on a best-effort basis, but fixes for it aren't promised.

1. Download the Windows x64 ZIP and its SHA-256 checksum from [GitHub Releases](https://github.com/DeathScytheCoding/shotlink/releases). Compare the ZIP's SHA-256 against the checksum published for that exact release. Version 1.0 ships without a trusted publisher signature, so Windows may warn you before it runs. The checksum confirms that your download matches the release page.
2. Extract the entire ZIP, then run **`Shotlink.Desktop.exe`** from the extracted folder. Keep the other files beside it. The ZIP includes the .NET runtime and SQLite, so running the app requires neither an installer nor the .NET SDK.
3. To use **View → Player**, install [VLC 3.x for Windows x64](https://www.videolan.org/vlc/download-windows.html) separately. You can create projects, link clips, and export without VLC.
4. To read duration, resolution, and codec, install FFprobe separately. Media can still be added and linked with those metadata fields blank. See the [FFprobe setup guide](docs/ffprobe.md).

## Usage

### Quick start

1. Create a `.shotlink` project with **File → New Project**.
2. Add shots on the **Shot** tab, or import a list with **Import → CSV…**. The CSV columns are shot name, notes, and minimum clips, in that order. See the [CSV format and limits](docs/csv-import.md).
3. On the **Link** tab, choose **Add Video Files…**. You can also use **Media → Browse…**, select a video, and choose **Add to Project**.
4. Select a media file and a shot on **Link**, then choose **Link Clip**. A shot can have several clips. The **Missing**, **Incomplete**, and **Complete** statuses show coverage against your minimum clip count.
5. Use shot search to match names, notes, or linked filenames. Filter by status or missing media, and use the linked and unlinked filters to find unused footage. If files move, use **Link → Relink Missing…** to review matches before updating their paths.
6. Open **Transfer** to export the shot list and its linked clips.

### Exports

Both export workflows follow the shot order set in the app and produce handoff material for your editing workflow.

| Export | What it produces |
| --- | --- |
| **Shotlink Bin Manifest (.json)** | A structured record of shots, clip references, and known metadata. **Sharing preset** omits notes and redacts external absolute paths, while keeping shot names and clip filenames. **Full details** includes notes and absolute paths where available. See the [manifest schema](docs/manifest-schema.md). |
| **Copy to Folders** | Copies linked source files into folders named for their shots. The dialog estimates the copy size, and collisions get distinct names. Completed copies remain available if you cancel. See the [copy guide](docs/copy-to-folders.md). |

### Projects, backups, and upgrades

A `.shotlink` project is an SQLite database containing shots, notes, links, media paths, and metadata. The video files stay in their original locations. Shotlink supports project databases up to 512 MiB. When you open a project you received, review its requested media locations before approving them. You can decline access and still inspect the shot list.

- **Back up** the project and footage separately. Close Shotlink before copying the project database, then back up the media with your normal workflow.
- **Restore** by opening the backed-up project with the media in its original locations where practical. Use **Relink Missing…** for footage that has moved.
- **Update** by extracting the new ZIP into a separate folder. Keep the previous build and a project backup until you've checked the update. If a project upgrade fails, keep any recovery copy Shotlink reports and open it with the previous compatible version.

Save projects and footage outside the app folder. Shotlink stores recent project history in `%APPDATA%\Shotlink\recent-projects.json` and logs in `%LOCALAPPDATA%\Shotlink\logs` when logging is available. Review project files, manifests, and logs before sharing them.

## Configuration

### Video preview

When you open **View → Player**, Shotlink looks for VLC under `%ProgramFiles%\VideoLAN\VLC` by default. If you installed VLC elsewhere, set `SHOTLINK_VLC_DIR` to the absolute path of the **folder** containing `libvlc.dll`, `libvlccore.dll`, and the `plugins` directory. The setting takes precedence over the standard install location. Restart Shotlink after changing it.

From the extracted Shotlink folder, substitute your VLC path in the PowerShell commands below to launch Shotlink with that setting for the current terminal session.

```powershell
$env:SHOTLINK_VLC_DIR = 'D:\Apps\VLC'
.\Shotlink.Desktop.exe
```

To keep the setting for future launches, add it to your Windows user environment variables and relaunch Shotlink. Remove it to return to the standard location.

Preview supports MP4, MOV, M4V, MKV, WebM, and AVI when the installed VLC codecs support the file. Shotlink uses software decoding. MXF files are supported for organization and export.

### Media metadata

Set `FFPROBE_PATH` to the full path of `ffprobe.exe`, or add the directory containing it to your Windows `PATH`. Shotlink checks the configured file first, then searches absolute directories on `PATH`. Restart Shotlink and choose **Refresh** on the **Link** tab to re-read metadata for files already in the project. See [FFprobe setup and troubleshooting](docs/ffprobe.md).

## What's next

- **1.0 (in preparation):** no new features are planned. The remaining work is finishing and testing failure handling, Windows acceptance of the packaged app, and release preparation. A Microsoft Store package can follow the GitHub release.
- **2.0 (planned):** mark a preferred take for each shot, add notes to individual clips, link, unlink or remove several clips at once with undo, and use keyboard shortcuts for common actions.

Version 2.0 will use a new project format. Projects from 1.0 will upgrade to it, but 1.0 will not be able to open them afterward. Neither version creates a native editor timeline or bin. The [roadmap](PROJECT-PLANNING-KEEP/shotlink-roadmap.md) has the full scope and acceptance criteria.

## Testing and feedback

For RC testing, follow the [Windows test checklist](docs/v1-manual-test-checklist.md) and record the exact ZIP checksum. For a bug report, include the version shown in **Help → About Shotlink**, your Windows version, what you expected, and steps to reproduce. For playback problems, include the VLC version and the clip's container and codec if known. Use synthetic media or a project you can share.

Use the [security policy](SECURITY.md) for sensitive reports and the [release evidence](docs/v1-release-evidence.md) for the checks already run against each candidate.

## Development

This project follows [dev-standards](https://github.com/DeathScytheCoding/dev-standards).
See [AGENTS.md](AGENTS.md) for how work is planned, written and released here.

Use Windows x64 and the .NET SDK pinned in [global.json](global.json). Shotlink uses Avalonia for the desktop UI, Entity Framework Core with SQLite for project storage, and LibVLCSharp for preview.

```powershell
dotnet restore Shotlink.slnx --locked-mode
dotnet build Shotlink.slnx -c Release --no-restore
dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj -c Release --no-build --no-restore
dotnet run --project tests/Shotlink.Desktop.SmokeTests -c Release --no-build --no-restore
dotnet run --project src/Shotlink.Desktop -c Release --no-build --no-restore
```

See the [roadmap](PROJECT-PLANNING-KEEP/shotlink-roadmap.md) for scope and the [release review guide](docs/release-review.md) for packaging and verification.

| Task | Command |
| --- | --- |
| Run tests | `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` |
| Format | `dotnet format Shotlink.slnx` |
| Lint | `dotnet format Shotlink.slnx --verify-no-changes && dotnet build Shotlink.slnx` |

## Changelog

See [CHANGELOG.md](CHANGELOG.md).

## License

Shotlink source is distributed under the [MIT License](LICENSE). Shotlink includes third-party components under their own licenses, listed in the [third-party notices](licenses/third-party/THIRD-PARTY-NOTICES.md). The ZIP carries them, with the license texts, in its `licenses` folder. The matching LibVLCSharp source archive is attached to the same release. RC.2 was published without either.
