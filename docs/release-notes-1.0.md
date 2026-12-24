# Shotlink 1.0 release notes

Draft for the stable release, which is on hold pending packaged Windows acceptance and release approval.

## Windows organizer

- Organize shots, notes and linked media in a project file. Media remains in its original location.
- Browse and preview supported video files, search shots by name or notes, and filter by status or missing media.
- Cancel a save, export or media scan in progress. Closing or exiting during a copy stops it cleanly and keeps completed copies.
- Review relink candidates before updating missing media. Conflicting candidates require a choice.
- Save a portable project copy while preserving the identity of approved source media.

## Exports and privacy

- Export a version 2.1 JSON manifest with a sharing preset that omits notes and external absolute paths. Full details can be selected explicitly. Shot names and clip filenames remain in sharing exports.
- Copy linked clips into shot folders. Existing destination files are preserved and collisions receive distinct names. Completed copies remain available if a transfer is cancelled.
- Review requested media locations when opening a received project. Declining access still allows shot inspection.

## Requirements and limitations

Shotlink 1.0 supports Windows 11 25H2 or newer on x64. Windows 10 22H2 should work on a best-effort basis, but fixes for it aren't promised. Version 1.0 ships without a trusted publisher signature, so Windows may warn before it runs. FFprobe is optional and must be configured separately for measured metadata. Video preview uses an optional separate VLC 3.x x64 installation. The portable ZIP contains multiple files and must be extracted as a unit.

Open **View → Player** after installing VLC. For a custom VLC folder, set `SHOTLINK_VLC_DIR` and restart Shotlink. Preview supports MP4, MOV, M4V, MKV, WebM and AVI when the installed codecs support the file. MXF remains available for organization and export. Preview uses software decoding.

## Verification and rollback

Compare the ZIP with the SHA-256 checksum published on the release page. Preserve the prior working package and back up closed project files and their separate media before upgrading. If an upgrade fails, retain the reported recovery copy and reopen the previous project with the prior working version.

The ZIP includes third-party notices in its `licenses` folder, and the LibVLCSharp source archive is attached to the release. The ZIP hash and test results are recorded in the [release evidence](../plans/v1-release-evidence.md).
