# Shotlink 1.0 MVP public release plan

The open work in R5 and R7 is tracked in Jira as SHOT-56 and SHOT-64. The checkboxes below are not updated.

**`1.0.0-rc.3` is the current candidate.** It replaces RC.2, which was published without license notices or the LibVLCSharp source. The initial GitHub release will use the portable Windows x64 ZIP. A Microsoft Store MSIX is follow-up work. See the [release evidence](v1-release-evidence.md) for outstanding acceptance checks.

## Scope and decisions

Ship a Windows organizer. An editor can create or import shots, browse and add local footage, link several clips per shot, search, filter, reorder, preview, reopen, relink and deliver the intended content through JSON or Copy to Folders. Preserve source footage, links, shot order and prior project versions across failures. Keep FFprobe optional and external. Document separate media backups.

Use the [specification](SPEC.md) for product scope, Jira project `SHOT` for work items and their state, and the [manual checklist](v1-manual-test-checklist.md) for UI coverage. Record implementation and packaged acceptance results in the [release evidence](v1-release-evidence.md).

| Decision | Working recommendation | When to settle |
|---|---|---|
| Optional V1-08 preferred take and V1-09 clip notes | Planned for 2.0. Preserve existing data in 1.0. | Settled 2026-12-24. |
| Received projects and nonlocal media | Start unfamiliar projects in review mode. Require explicit approval for media roots. Support local files first. Keep automatic network access off. | Before R2 UI acceptance, decide whether network shares are supported at all. |
| JSON sharing | Default to a privacy-preserving preset. Keep explicit full export for existing integrations. | Confirm field semantics and version in R4. |
| Windows delivery V1-23 | Ship the self-contained, multi-file win-x64 ZIP on GitHub. Extract each release into a separate folder and keep projects and media outside it. Defer the installed option to a Microsoft Store MSIX after the initial GitHub release. | Decided 2026-12-24: support Windows 11 25H2 or newer. Windows 10 22H2 is best effort. |
| Publishing and support | Maintainer supplies signing identity or approved authenticated distribution alternative, private reporting channel, supported versions and response targets. | Decided 2026-12-24: ship 1.0 without trusted signing and publish SHA-256 checksums. The private reporting channel and response targets are still open. |

These are proposals where scope leaves decisions open. Record decisions in [DECISIONS.md](DECISIONS.md) and the release evidence. Defer Linux, timeline editing, EDL/XML/AAF/DRB, proxies, accounts, cloud sync and auto-update. Avoid unrelated UI rewrites.

## First GitHub prerelease

- Use `1.0.0-rc.3` as the GitHub prerelease tag and app version. The portable RC uses a separate VLC 3.x x64 installation for optional preview.
- Use the RC.3 ZIP for hands-on testing with the [Windows checklist](v1-manual-test-checklist.md). Compare its SHA-256 to the value in the [release evidence](v1-release-evidence.md), extract all files and launch `Shotlink.Desktop.exe`.
- Published releases are immutable, so attach the ZIP, checksum and source archive while the release is still a draft.
- Before a public prerelease, include the final notices and attach the exact managed LibVLCSharp source archive alongside the ZIP. Record the approved distribution and verification method, source commit and final artifact digest. Publish the exact approved bytes and check the downloaded copy against that digest. The native VLC redistribution review applies to older candidates that include the engine and plugins.
- If adding notices, signing or rebuilding changes the ZIP, assign a fresh candidate hash. Run package integrity checks, refresh the scan for the new bytes and test the actual candidate. Use the full R7 checklist to decide whether to promote to stable 1.0.

## How to work

1. Read [AGENTS.md](../AGENTS.md). Check branch, HEAD, working tree and any newer decisions. Preserve unrelated work and the local review folder. Keep each fix and its regression in one reviewable change. Follow the owner's squash-merge preference when integrating authorized work.
2. Local evidence, when present, lives in `security-review/RELEASE-REVIEW.md`, `regression/ReleaseTests.cs`, `observations.txt`, `dependencies.csv` and `native-verified.csv` under that folder. These are untracked. Never depend on them in CI or ship the scratch directory. The cases below are sufficient to recreate tests in a fresh clone.
3. Keep Core free of Avalonia. Use short-lived contexts per operation, migrations for production and tests, and the active project options. Preserve FileEntry GUIDs. Explicitly remove ShotClip rows before deleting a restricted file row. Avoid a schema change unless needed. For one, add the migration and snapshot, update manifest compatibility and test the previous format, cancellation and restoration.
4. Make a new test fail for the observed reason before fixing each defect. Run the focused tests and then the full Release suite. Never require a real user profile, private media or network share for CI. Use original, disposable fixtures, a logging stub and a clean Windows profile for manual checks.
5. Keep a record under `docs/v1-release-evidence.md` starting in R0. For each ID record status, commit, command or manual steps, observed result, artifact or sanitized log, remaining limitation and next action. Use open, in progress, blocked, verified. Update the related Jira issue and local handoff after each completed slice. Leave unrun tests open.

## R0 · Establish reliable tests first

- [x] In `tests/Shotlink.Tests/ProjectExporterTests.cs`, give `DetectLegacyProject_FreshStoreIsNotLegacy` its own RecentProjectStore path. Check the other tests for writes to the real profile. Replace the log-only checks in DiagTests with assertions about successful operations and persisted rows. Isolate environment-changing probe tests in a child process or a nonparallel fixture with guaranteed restoration.
- [x] Rebuild from source. Run the unfiltered suite after isolation. The prior review ran 277 selected tests successfully and excluded one. Its separate nine-test project had one passing control and eight failing expectations, including two proposed behavior changes. Those counts are historical. The scratch project references a built DLL and can silently test an old build.
- [x] Port the named cases below into the main suite against its existing Core project reference as each fix starts. Use TestDatabase, TempFolder and isolated history. Include a deterministic file-operation failure test for SL-09, absent from the scratch suite. Keep CI green at change boundaries.

```powershell
git status --short
git rev-parse HEAD
dotnet build Shotlink.slnx -c Release
dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj -c Release
dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj -c Release --filter "FullyQualifiedName~SaveAsPreservesOriginalContent"
```

**Exit** — record a repeatable baseline, pre-existing warnings and test isolation evidence. The focused command applies after adding that test. Start the equal-name Save As case next.

## R1 · Preserve footage and recovery copies

### R1a · SL-01, SL-02, SL-03 · Media identity

- [x] Reproduce **SaveAsPreservesOriginalContent** first. Put two same-named, equal-length files with different bytes in source and destination. Link the source, Save As into the destination, close, reopen and run both exports. Compare source, destination and delivered hashes, clip GUID, shot links, order and JSON location. The original review delivered the destination's bytes.
- [x] In Core Projects/ProjectService and ProjectExporter, capture resolved sources under the old session before stamping the copy. Derive hints against the new root only for those same approved files. Preserve missing references. Remove automatic filename substitution from Save As and upgrade. Offer explicit Relink for alternatives. Retain the positive case where an entire project and its media move together.
- [x] Centralize resolution in PathResolver. Apply R2 approval rules before any existence check. Prefer an existing approved hint, then the approved stored original when the hint is absent or stale. Require user choice for conflicting credible candidates. Keep missing, blocked and ambiguous results distinguishable. Route FileEntry availability, preview, Explorer, drag-out, metadata refresh, relink and both exporters through consistent results.
- [x] In MainWindowViewModel and TransferPaneViewModel bind root and options to the same session. Capture the session before asynchronous operations. Cancel or ignore stale loads on switch or close. Prevent in-flight writes and exports from mixing projects.
- [x] **ManifestFollowsMovedProject** constructs the main VM before open, moves the whole tree and exports through TransferPane. Assert the new path and availability. **StaleHintUsesAvailableOriginal** verifies an absent hint target with a valid original across consumers. Test project A → B → close → reopen, same-name ambiguity, missing both, approved relink, duplicate targets and case-only path variants.

### R1b · SL-09 · Recoverable replacement

- [x] Separate snapshot creation, validation, promotion and cleanup in ProjectExporter. Stage in the destination directory. Validate the database, manifest, IDs, links and resolved media before promotion. Preserve the prior destination with a unique backup. Only delete it after verified success. Keep the prior session active on failure and surface any recovery path. Avoid post-promotion changes required for correctness.
- [x] Inject controlled failures at snapshot, validation, replacement, restore and cleanup. **FailedInstallAndRestoreRetainPreviousProject** must show the backup still contains the old bytes when both moves fail. Test existing destination, locked destination, cancellation, interrupted save, same path, successful reopen and a pre-existing unrelated backup. Confirm the original always reopens.

**Exit** — demonstrate byte-for-byte delivery from the intended source and recoverability at every tested failure point. Record the recovered database contents. SL-09 was a code-based risk, not an observed loss.

## R2 · Make project inspection and upgrades predictable

- [x] **SL-08 LoadingDoesNotChangeStoredStatus.** In ShotListViewModel compute display status without writing during load. Persist corrections on explicit edits or repair. A fresh context must still see the original value after review while the UI displays the calculated value. Explain per-operation persistence and Save's dirty-state behavior.
- [x] Route launcher, menu and recent opens through one validation path. Use SqliteConnectionStringBuilder consistently, open existing files without creating them, inspect read-only first and validate expected schema, manifest cardinality/version, migration compatibility and required fields before activation. Handle missing, malformed, unsupported and oversized inputs with bounded work and actionable errors. Avoid exposing stale project rows after a failed switch.
- [x] Separate database inspection from media access. Check stored path policy before File.Exists, enumeration, shell, probe, playback or copy. Do not probe recent paths from menu bindings. Provide a review of requested locations and explicit approval, with the ability to decline and still inspect shots. Handle missing media normally. Validate local roots and final paths, including reparse points. Use a recording filesystem abstraction to assert zero unapproved access.
- [x] Preserve the existing legacy warning. Test a real previous schema and migration history, missing manifest, future version, decline, failed migration, approved upgrade and reopen. Upgrade a validated working copy with a recoverable original. Verify names, notes, links, IDs, ordering and missing-state semantics. Never migrate a declined project.

**Exit** — opening, declining and inspecting do not mutate the input or touch unauthorized resources. Invalid input leaves the previous session coherent. Restore the backup in a second clean session.

## R3 · Fix import, metadata and process handling

- [x] **SL-04 HeaderlessRowSurvives.** Replace substring guesses in CsvShotImporter with exact column-aware headings or explicit header selection. Import `Opening clip,,` followed by `Second,,1` as two shots. Cover real headings, blank minimums, BOM, quoted commas/newlines, escaped and malformed quotes, duplicates, invalid counts and limits. Reconcile imported, skipped and rejected rows. A rejected import must leave existing records intact.
- [x] **SL-05 UnavailableProbeRetainsPriorWidth.** Separate probe success, unavailable, timeout, invalid output and cancellation in FileScannerService. Retain a known width of 640 and other prior values on failed refresh of an unchanged file. Flag stale values and clear or remeasure after real replacement. A new file without FFprobe remains usable. Count successful measurements independently of matched IDs in FolderBrowserViewModel. Refresh only the intended relinked files.
- [x] Use an explicit trusted absolute FFprobe path or documented absolute PATH directories. Preserve argument separation, no shell and per-file timeout. Bound both output streams and parsed sizes, terminate and await the child on cancellation and timeout, and suppress sensitive output in user messages. Verify with a deterministic local test executable, including malformed output, nonzero exit, slow response, cancellation and a succeeding next file.
- [x] Bound large CSV, history and project reads. Make lengthy UI operations cancellable. Define and document tested input limits from representative workloads. Confirm malformed history falls back safely and history writes survive interruption.

**Exit** — show unchanged prior metadata, a correct count for every outcome, no leftover probe process and an intact project after cancellation.

## R4 · Deliver correct, private exports

- [x] **SL-06 DefaultManifestExcludesNotesWithoutConsent.** Add a clear choice before writing JSON. Show which paths and notes will be included. In sharing mode omit private notes and absolute paths, including fallback paths. Use approved relative references or explicitly redacted fields. Keep missing status separate from redaction. Version any breaking schema change. Test both modes, cancellation, escaping, null metadata, order, missing clips and paths outside the chosen root. Compare parsed output with the documented example.
- [x] In ClipFolderExporter validate title, shot folders and clip basenames at the write boundary. Share Windows naming rules with dialogs. Handle empty or reserved names, trailing punctuation, duplicate sanitized names, long names, Unicode and destination reparse points. Enforce destination containment and reject source aliases. Use exclusive creation and retry collisions without overwriting. Test concurrent collisions and compare pre-existing bytes.
- [x] Show the planned copy size and destination, warn before large transfers and count successful, missing, failed and cancelled items accurately. Keep completed files identifiable after cancellation. Clean only partial files owned by this operation. Verify no source edits, moves or deletions. Do not promise Explorer sorting from creation order.

**Exit** — inspect actual JSON and folder trees against a per-shot expected inventory and hashes. Include unlinked, missing, same-named and multiply linked material.

## R5 · Validate Windows startup, privacy and playback

- [ ] **SL-07 UnavailableLogDirectoryDoesNotPreventStartup.** Move logs to per-user LocalApplicationData. Handle directory creation and append failures gracefully. Test a file blocking the log folder and a protected install directory. Remove Release debug prints in ProjectExporter. Redact private paths and stderr, set retention, and verify effective log levels, error dialogs and history clearing.
- [ ] Review VideoPlayerCoordinator, VideoMediaResolver and EmbeddedVideoView. Initialize native playback only when needed if feasible. A missing runtime should leave organization usable. Restrict playback to approved media, prevent unintended auxiliary loads, detach the surface and finish player disposal before disposing the engine. Test rapid switching, end/replay, seek, close while playing, reopen, unsupported clips and app exit.
- [ ] Observe the candidate with Windows process, file, registry and network monitoring in an isolated standard-user VM using controlled local fixtures. Record loaded DLL/plugin locations, child lifetimes, writes, startup and exit, browsing, preview, relink and exports. Investigate unexpected traffic or file access. Do not advertise offline behavior without evidence.

**Exit** — complete V1-21 and V1-22 against real, permitted footage with and without FFprobe. Compare Transfer values with reference properties. Record formats, Windows version, failures and supported limits.

## R6 · Prepare a traceable Windows candidate

Start dependency and distribution decisions during R0. Re-run R1–R5 against the chosen dependency set before sign-off.

**Dependency update recorded 2026-12-15.** EF Core 10.0.16, Avalonia 12.2.1 and SourceGear SQLite 3.55.0 are now used. SQLitePCLRaw 3.0.5 provider configuration is separate from the native package. Locked restores and the transitive NuGet audit succeeded with approved network access. The published SQLite engine passed a write check. Deferred Resolve registration, template and Zstd are removed. Native plugin licensing, clean protected CI and release provenance remain open. See the release evidence for the candidate and test results.

- [ ] Recheck direct and transitive advisories, upstream SQLite, VLC and graphics fixes, owner, archive hashes, license and support. The review matched 92 archives and 968 Windows DLLs. SQLite 3.50.3 worked on x64 but its package version was unlisted and legacy. Select a maintained compatible native distribution, test provider compatibility and query the actual published engine. Review xUnit legacy packages separately. Document any retained exceptions.
- [ ] Pin the SDK, review dependency lock files, enforce locked restore and immutable CI action revisions. Keep fork PR testing isolated from release permissions and signing. Build from a reviewed commit in clean Windows CI. Include no debug tooling, scratch outputs, personal logs or review fixtures. Keep the multi-file VLC layout intact. Remove unused DRB registration, embedded template and Zstd dependency from v1 delivery if feasible, or justify and clear redistribution for retained assets.
- [x] V1-23 prototype after a restore for the chosen runtime. Adjust when the distribution decision changes.

```powershell
dotnet list Shotlink.slnx package --vulnerable --include-transitive
dotnet list Shotlink.slnx package --outdated --include-transitive
dotnet restore src/Shotlink.Desktop/Shotlink.Desktop.csproj -r win-x64 --locked-mode
dotnet publish src/Shotlink.Desktop/Shotlink.Desktop.csproj -c Release -r win-x64 --self-contained true -p:Platform=x64 -p:DebugType=None -p:DebugSymbols=false -p:PublishSingleFile=false --no-restore -o artifacts/rc/win-x64
```

- [ ] Generate an SBOM and third-party notices from the publish tree, including the .NET runtime, native plugins, fonts and scripts. Verify applicable license texts, source availability, replacement rights and build information for LGPL components. Keep FFprobe external. Resolve missing licenses and omit uncleared assets.
- [ ] Prepare a protected release job and rehearse it privately. Record commit, SDK, runner, dependencies and runtime. Sign and timestamp executable deliverables where applicable, package once, authenticate the final SHA-256 list and attach provenance. Verify the expected publisher and downloaded bytes independently. Promote the exact tested artifact. A rebuilt or re-signed candidate needs a new hash and validation.

**Exit** — an independent tester can establish the candidate's origin and run it without developer tools. Never include signing secrets in the repository or release evidence.

## R7 · Final acceptance, documentation and release decision

- [ ] **V1-20** run the complete [manual checklist](v1-manual-test-checklist.md) against the packaged candidate. Exercise V1-01–07, 10–12 and 26–32. Include search, status, order under filters, first-render visibility, delete/clear confirmations, linked/unlinked state, Media tab, drag-out, restart, Save As, missing and ambiguous relinks, and both exports. Verify source hashes and counts before and after. Repeat on a realistically sized production-style fixture.
- [ ] **V1-24** use a clean standard-user Windows profile without SDK or preinstalled FFprobe. Test first run, paths with spaces and Unicode, project creation, close, reopen, optional probe configuration, replacement of the prior app version, legacy project recovery, rollback and removal. Verify user data survives. Document what remains. Record each supported OS and architecture tested and any unavailable hardware.
- [ ] **V1-13–19 and V1-25** reconcile README, About, Help, manual checklist and all three workflow guides with measured behavior. Correct the checklist's obsolete log path. Cover version and minimum OS, trusted download verification, received projects, backups after closing, recovery, updates, project versus media, JSON presets and nulls, copy collisions, probe setup and privacy. Publish SECURITY.md with a tested private channel and approved response targets. Redirect sensitive reports away from public issue templates.
- [ ] Record an evidence-based decision. Require green unfiltered tests, all nine SL cases resolved and verified, no unresolved critical/high or data-integrity failures, no unapproved resource access, V1-20–24 passed, authenticated package and notices verified, and all remaining limitations explicitly accepted and documented. Any missing evidence keeps the release on hold. Record candidate hash, rollback instructions and maintainer decision.
- [ ] Hand the verified candidate and release notes to the maintainer. Obtain explicit release authorization before public tagging, uploading or announcing. After authorized publication verify the public copy against the tested digest and keep the prior working artifact available for rollback.

### Handoff after each session

Record the last verified task, changed files, branch and commit, commands and results, known failures, pending decisions and the next exact action. Mark a release task complete only after linking evidence. Preserve the original review as a historical baseline.

Use the [release evidence](v1-release-evidence.md#rc2--portable-zip-with-optional-installed-vlc) for candidate digests, results, and limits. Run the full packaged checklist on a clean standard-user Windows profile before promoting to stable 1.0.
