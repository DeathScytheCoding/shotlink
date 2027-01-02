# Release gates and milestones

The work items and their status live in Jira project `SHOT`. This file keeps the conditions for a release.

## Version 1.0

Version 1.0 is ready when:

1. Every item marked **Planned for 1.0** is either complete or explicitly removed from the v1 commitment by a product decision.
2. Every item marked **Needs validation** has a recorded outcome and any known limitation is documented.
3. README and in-app guidance match the Windows-only platform scope and the two supported exports.
4. A clean Windows installation can complete the editor workflow acceptance scenario without developer-only setup.
5. The Jira backlog is reviewed and 2.0 and later items remain clearly outside the 1.0 commitment.

## Version 2.0

Version 2.0 makes linking and reviewing footage faster. Work on the new project format starts after stable 1.0 ships. The new project format is why this release is 2.0: projects from 1.0 upgrade to it, but 1.0 cannot open a project once it is saved in the 2.0 format. No editor handoff is included.

### Milestones

1. **New project format.** Add V1-08, V1-09 and clip time ranges set with in and out points (SHOT-75), project format version 3, and the manifest update. Copy to Folders cuts each linked range with FFmpeg into its shot's folder (SHOT-76), using an FFmpeg the user has installed (stream copy by default from the in point or the last full frame before it, optional exact re-encode with extra FFmpeg parameters); the README and wiki say so. A 1.0 project upgrades with every shot, link and order intact, and its original is kept as a recovery copy. The upgrade prompt and release notes say that 1.0 cannot open the upgraded project.
2. **Faster linking.** Add FUT-05 and FUT-06. This needs no format change, so it can be built alongside milestone 1.
3. **Release.** Pass the Windows checklist and the upgrade test from 1.0 on the exact release ZIP.
