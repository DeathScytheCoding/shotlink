# Changelog

All notable changes to Shotlink, newest first, written for people who use it.
This project uses [semantic versioning](https://semver.org).

## [1.0.0-rc.4]

### Fixed

- Reject received project files with unexpected schema objects or broken shot links.
- On Windows, prevent Save As from replacing a project still open in another Shotlink window.
- Keep relink searches from granting ongoing media access before confirmation.
- Preserve existing clip IDs on case-only path changes and refresh metadata for media moved with a project.
- Bound FFprobe cleanup time and reserve a separate destination folder for each export.

### Changed

- Load export data in batches and resolve linked media once per clip when opening a shot list.

## [1.0.0-rc.3] - 2026-12-24

### Added

- Cancel Save As, JSON export and media scans
- Third-party notices and license texts in the ZIP, and the LibVLCSharp source with the release

### Changed

- Closing a project or exiting during a copy stops cleanly and keeps the clips already copied
- Failed saves and recovery-copy locations appear in the status bar, and warnings stay for 30 seconds

### Fixed

- Save As over a project that had crashed could bring back the old project's data

## [1.0.0-rc.2] - 2026-12-23

### Changed

- The executable was signed with a self-signed test certificate (not repeated in rc.3)

### Fixed

- Shots show their matching clip names and minimum clip count again

## [1.0.0-rc.1] - 2026-12-19

### Added

- Shot lists with notes, minimum clip counts, CSV import, search and filters
- Local footage browsing, clip linking, VLC preview and relinking of moved footage
- JSON manifest export and Copy to Folders
- `.shotlink` project files with media approval and recovery copies
