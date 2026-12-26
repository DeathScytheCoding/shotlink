# Shotlink 1.0 release evidence

Working record for [the public release plan](v1-public-release.md). Status applies to this checkout and the current candidate work, not a release build.

| ID | Status | Commit | Command or steps | Observed result | Artifact / limitation | Next action |
|---|---|---|---|---|---|---|
| R0 test isolation | Verified | Uncommitted | Unfiltered Release suite; Release solution build; focused resolver, scanner, recent-menu and migration-failure tests. | Latest unfiltered suite passed 363/363; build succeeded with 0 warnings and 0 errors using restored assets. Tests use isolated history and assert persisted results. | Test SDK reports its temporary artifacts directory fallback. NuGet advisory access remains unavailable locally. | Repeat locked restore and suite in clean Windows CI. |
| SL-01 Save As media identity | Verified | Uncommitted | `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj -c Release --no-restore -p:UseSharedCompilation=false -m:1 --filter "FullyQualifiedName~SaveAsPreservesOriginalContent"` | 1/1 passed. The case closes and reopens the Save As copy, exports JSON and Copy to Folders, and checks source, destination, resolved JSON path, and delivered bytes. | Same-name, equal-length files have different bytes; clip Guid and ShotClip identity survive. Manual packaged-candidate coverage remains under V1-20. | Continue with SL-02/03 and R1b recovery. |
| SL-08 Load status is read-only | Verified | Uncommitted | Focused load/status tests and full Release suite. | VM displays calculated status without writing the stale value back; explicit edit operations still persist status. Deterministic blocked-reader test confirms the concurrent-load guard remains active. Latest full suite passed 363/363. | Product-level automatic repair decision remains outside this fix; stored values remain preserved. | Complete R2 project inspection/upgrade work. |
| SL-04 CSV header detection and bounds | Verified | Uncommitted | `HeaderlessFirstRowContainingClipWordIsNotDiscarded`, CSV limit tests, focused CSV suite; full Release suite. | Exact normalized headings prevent first-row data loss; BOM is handled; malformed quoting is rejected. Import is bounded to 5,242,880 decoded characters, 100,000 rows and 65,536 characters per field; over-limit files fail atomically before persistence. Latest full suite passed 363/363. | Import counts skipped duplicates; malformed input rejects the complete file rather than reporting individual invalid rows. | Continue R3 history/project bounds and probe matrix. |
| SL-02 stale relative hint | Verified | Uncommitted | TransferAndExports_ResolveMovedProjectOrStaleHint; TransferFollowsProjectSwitchCloseAndReopen; resolver and relink tests. | A moved tree and a stale hint resolve through Transfer, JSON and folder copy. Ambiguous and missing candidates remain distinct. Relink rejects duplicate and case-only targets. Project A to B, close and reopen preserve the matching root. | Packaged UI acceptance remains under V1-20. | Verify the same workflows in the packaged checklist. |
| SL-03 stale hint export consistency | Verified | Uncommitted | `Resolve_UsesAvailableOriginalWhenRelativeHintIsStale`; `TransferAndExports_ResolveMovedProjectOrStaleHint`; resolver, preview and export consumers. | The shared resolver checks an authorized original when the relative hint is absent and distinguishes conflicting candidates. Transfer, JSON and folder copy use the active project root. | Packaged UI and playback acceptance remain under R5/R7. | Verify the workflow with real footage in the packaged app. |
| R1a project session consistency | Verified | Uncommitted | Delayed project load, open-after-close, Save As after close, shot creation after switch, folder reveal and delayed export completion tests. | Operations capture project options and root. Stale results cannot update a newer session. Lifecycle transitions reject stale activation after close; Save As reports when a copy was already written. Relink and removal check the active session. | A write already committed to the old database can complete there. Packaged close/reopen acceptance remains under V1-20. | Exercise the packaged session workflow. |
| SL-05 failed probe metadata | Verified | Uncommitted | `FileScannerServiceTests`; `FolderBrowserViewModelTests.RefreshMetadata_OnlyScansRelinkedIdsWhenProvided`; full suite 363/363. | Failed probe retains metadata only for unchanged files; replaced files lose stale values. Relink refresh is limited to the applied IDs. Results distinguish success, unavailable, timeout, invalid output and failure. Streams are bounded, and cancellation/timeout kill and await the process. | OS process inventory and packaged UI behavior remain unverified under R5. | Observe child lifetimes on the Windows candidate. |
| SL-07 log path and startup | Verified | Uncommitted | `FileLoggerSeverityTests` including blocked directory and available/blocked setup; full suite 363/363. | Logs target per-user LocalApplicationData. Setup failures do not stop startup and trigger a nonfatal status warning. Persistent logs omit structured values and exception text, retention is 30 days, and probe logs omit full paths and stderr. | Protected install directory and actual Windows startup still need manual validation under R5. | Verify logging and startup on the packaged candidate. |
| SL-09 failed replacement and restore | Verified | Uncommitted | `FailedPromotionAndRestore_RetainPreviousProjectAtRecoveryPath`; `CopyAndStamp_CompetingDestinationPreservesBothFiles`; cancellation, locked destination, cleanup, atomic replacement and `CopyAndStamp_InterruptedProcessLeavesPreviousProjectReadable` tests. | Staged copies pass integrity, relationship, manifest and media checks. A terminated child at staged validation leaves the previous destination byte-identical and readable. Promotion and restore do not overwrite a competing destination; failed restore retains the recovery path. Legacy upgrades retain the pre-upgrade copy. | Interruption during the OS replacement itself and power loss are unverified. Second-session packaged recovery remains under R7. | Exercise recovery on a clean Windows session. |
| SL-06 JSON privacy preset | Verified | Uncommitted | Manifest privacy, published example and cancellation tests for both modes. | Sharing is the default and redacts external, blocked and ambiguous paths and omits notes. Full details require a choice. Schema 2.1 separates missing, blocked and ambiguous. Cancellation preserves the previous manifest. | Packaged dialog acceptance remains under V1-20. | Verify both presets and cancellation in the packaged app. |
| R4 Copy to Folders write safety | Verified | Uncommitted | `ClipFolderExporterTests.ExportAsync_RetriesWhenAnotherWriterCreatesDestinationAfterSelection`; `GetPlanAsync_UsesStoredSizesWithoutAccessingMediaFiles`; `ExportAsync_CancellationReturnsAccuratePartialResultAndKeepsCompletedFiles`; sanitization/containment tests; Release build; full Release suite. | Shared Windows sanitizer is used by exporter and New Project, Save As, Copy to Folders dialogs. Exporter checks containment and existing reparse-point ancestors both before and after creating the root/title/shot folders, uses exclusive async creation, retries a name if another writer creates it between selection and creation, and deletes only its own partial file. The injected race test preserves the competing file's bytes and verifies the copied clip at a numbered path. Preflight shows destination, linked-clip count and stored-size estimate before confirmation, with a warning at 1 GiB. Cancellation returns copied/missing/failed/cancelled counts; a regression confirms one completed file remains and three clips are reported unprocessed. Release build succeeds with 0 errors; latest full suite passed 363/363. | Estimate may differ for stale/missing media. Simulated source reparse rejection is covered centrally; actual destination reparse tests remain blocked because this account is denied symlink and junction creation. Protected-root/source-alias stress tests and UI acceptance remain open. | Complete the reparse and collision matrix in an unrestricted Windows VM, then packaged Windows UX checks. |
| R2 project inspection/upgrade | Verified | Uncommitted | `ProjectServiceTests.OpenAsync_FormatVersion1Project_IsLegacy_AndUpgradePreservesShotOrder`; `MainWindowViewModelTests.OpenLegacyProject_LoadsShotsAndLinksOnlyAfterAcceptedUpgrade`; `MainWindowViewModelTests.SwitchingProjectsInSameFolderRevokesPreviousMediaApprovals`; `ProjectBarViewModelTests.OpenLegacyProject_AppliesSelectedMediaRootsOnlyAfterUpgrade`; `ProjectBarViewModelTests.CanOpenRecentProject_DoesNotInspectTheFileSystem`; `ProjectExporterTests.UpgradeProject_MigrationFailureLeavesOriginalByteIdentical`; `PathResolverTests.IsApprovedAndSafe_RejectsAReparsePointAncestor`; `TransferPaneViewModelTests.TransferClipRechecksApprovalBeforeDragAccess`; manifest and media-path policy tests; full Release suite 363/363. | Existing project inspection uses SQLite read-only mode with pooling disabled; missing and invalid paths fail without creating a file. Files over 512 MiB are rejected before database inspection. Multiple manifests and empty identity/name fields are rejected; format version 0 remains a valid legacy signal. Launcher, Open Project and Open Recent use the same `ProjectService.OpenAsync` validation path; menu bindings no longer probe recent paths. Legacy upgrade migrates and validates a staged snapshot, retains byte-identical pre-upgrade recovery, and opens through the accepted UI flow with shot order and links intact. Injected migration-boundary failure leaves the original byte-identical. Approval-aware resolution gates stored references before filesystem checks, with explicit file or folder approval scoped to the project root. Metadata-only open review permits declining while inspecting shots; blocked, missing and ambiguous media are distinct. Empty and malformed stored paths become blocked without filesystem access. Same-folder project switches revoke the prior project's grants; legacy selections are applied only after upgrade success. Relink rejects reparse-point roots, skips reparse-point entries and requires safe approval for chosen targets; Media browser skips unsafe file entries before metadata reads; Transfer drag rechecks current approval before file access. Simulated reparse-point ancestor rejection passes. | Recording filesystem tests cover scanning, browsing, relink and copying. Real reparse-point execution in an unrestricted Windows account and packaged recovery acceptance remain open. | Recording filesystem tests now cover scanning, browsing, relink and copying, with parent-first reparse checks. A separate service now reopens the retained legacy backup read-only and verifies its identity and unchanged bytes. |
| R3 import/process/input limits | Verified | Uncommitted | `FileScannerServiceTests` (7/7 focused; full Release suite 363/363); CSV/history/project size tests; `RecentProjectStoreTests.Add_InterruptedTemporaryWriteKeepsPreviousHistoryReadable`. | CSV bounded to 5,242,880 decoded characters, 100,000 shots, and 65,536 characters per field. Recent history ignores files above 64 KiB; updates write to a sibling temporary file and atomically replace only after a complete write; injected partial-write failure leaves old history readable and removes the temp. Project opens reject files above 512 MiB. FFprobe returns per-file Succeeded, Unavailable, TimedOut, InvalidOutput or Failed outcomes; the UI reports non-success counts. Fake-process tests cover success, malformed JSON, nonzero exit, timeout, cancellation and a succeeding following scan. Latest full suite passed 363/363; Release build succeeds with 0 errors. | Windows process-tree termination is covered by cancellation behavior and subsequent scan, but no OS-level process inventory is captured. Lengthy UI scan operations still need broader cancellation and active-project race coverage. | Verify process lifetime on packaged Windows candidate; broaden scan cancellation and UI count acceptance. |
| R6 dependency and SDK refresh | In progress | Uncommitted | Locked win-x64 and test restores with NuGet audit enabled; `dotnet list Shotlink.slnx package --vulnerable --include-transitive --no-restore`; `Test-PublishedSqlite.ps1`; private publish, ZIP, SPDX and provenance inventory. | SDK 10.0.405, EF Core 10.0.16, Avalonia 12.2.1, SourceGear SQLite 3.55.0 with SQLitePCLRaw 3.0.5 provider configuration. NuGet reported no vulnerable packages for the solution. The published engine passed an in-memory write check. Review16 has 667 files and 233,860,843 bytes. ZIP SHA256 `705102406D882063B068D30C4F9D4BE3E21FA0F7B99F1DC8FFC085B3BA4C4C77`. | Candidate is unsigned and uncommitted. Native plugin licenses, source obligations, clean protected CI and authenticated provenance remain open. NuGet auditing does not cover every bundled native component. | Complete native license and upstream review, protected CI and publisher decisions. |
| R5 Windows startup/privacy/playback | In progress | Uncommitted | Release suite 363/363; `PlaybackProbe` with the review16 native libraries and synthetic fixtures; code review of `VideoPlayerCoordinator`. | Native smoke tests observed video output, seek and replay for MP4, MOV, M4V, MKV, WebM and AVI and rejected a disguised playlist. Rapid switching completed. Playback disables automatic subtitle and metadata access and uses software decoding. MXF remains available for organization and export. | Dummy video output does not verify embedded UI, sound, real production codecs or network isolation. Native decoder diagnostics appeared during rapid seeks and stops. Packaged GUI and isolated OS monitoring remain open. | Investigate native diagnostics and run the packaged Windows acceptance and monitoring checks. |
| R7 final acceptance and release decision | Open | — | Not run | V1-20/V1-24 packaged/manual acceptance, docs/security contact decisions, exact artifact hashes, notices and maintainer authorization remain outstanding. | No publication is authorized. | Complete after R1–R6 evidence, then obtain maintainer decisions. |

## Latest verification

### 2026-12-24 · Interrupted saves, exports and scans

Four defects were reproduced with failing tests and fixed:

- Save As over a project left by a crash could return the old project's data. SQLite matches leftover `-wal` and `-journal` files by name, so the old pages were applied to the new file. Leftovers are now folded into the project they belong to first, and Save As stops if that is not possible.
- Project messages, including failed saves and recovery-copy paths, never reached the status bar.
- Cancelling a scan reported an internal error.
- Closing a project during Save As left media approvals behind for the copy's folder.

Code review also found that exiting during a copy did not wait for partial-file cleanup, and that closing a project during a copy left the remaining clips blocked. Both now cancel the copy, and exit waits up to 10 seconds. Save As and JSON export can be cancelled. Creating a project is staged, so a failure leaves no partial project.

`InterruptedOperationTests` covers these cases plus cancellation at each Save As stage, closing during an upgrade and a read failure during a copy. `ReparsePointTests` uses real directory links for copy destinations, media and relink folders. The desktop smoke checks cover the progress dialog, Cancel Scan and the JSON privacy dialog.

Not covered: power loss, interruption inside the Windows file replacement, FFprobe process observation, and the packaged app. These need the [manual checklist](v1-manual-test-checklist.md).

The moved-project and stale-hint integration cases construct the main view model before opening, then check Transfer, JSON and folder-copy results. They also caught an export using a different resolver instance. The Save As byte-identity test and centralized path resolution are now checked in the plan. The broader session and recovery matrix remains open.

The probe restricts protocols and demuxers. Local synthetic MP4, MOV, MKV, WebM, AVI and MXF fixtures probed successfully. A concat playlist disguised as MP4 was rejected. These checks do not establish real playback or network behavior.

The sandbox could not resolve api.nuget.org. An approved network-enabled restore and the transitive NuGet vulnerability list subsequently succeeded and reported no vulnerable packages for the solution. This does not cover every bundled native codec and plugin. Public source review included [SQLite release history](https://sqlite.org/chronology.html), [SourceGear SQLite 3.55.0](https://www.nuget.org/packages/SourceGear.sqlite3/3.55.0) and [VideoLAN.LibVLC.Windows](https://www.nuget.org/packages/VideoLAN.LibVLC.Windows). Native license and source review remains required.

Recovery verification also injects backup cleanup failure. A successful Save As now reports the retained previous destination path. Snapshot and validation failure tests compare the previous destination bytes and reopen its database. Promotion and restore failures retain the backup. A child-process interruption at staged validation preserves the previous database. OS replacement and power-loss interruption remain unverified.

The plan currently has 12 unchecked items. These include implementation checks, packaged acceptance, dependency and license review, protected release preparation and maintainer approval. All nine original SL cases have automated verification. Windows acceptance remains open. The private release notes are in [docs/release-notes-1.0.md](../docs/release-notes-1.0.md).

The latest pass also moved manifest construction and Transfer export loading off the UI thread and checks cancellation while building clips. Both privacy modes have a cancellation regression test. The R2 media-access, R3 probe and R4 export checks are verified by the automated suite. Packaged UI and OS-level observations remain open under R5 and R7.

The latest project inspection checks migration history against the supported sequence and validates required tables and current model columns before activation. Tests reject an unknown migration and a missing table while retaining the prior active session. Existing destinations now use the operating system replacement operation with a backup, avoiding the application-level gap between two renames. Injected replacement and cleanup failures remain covered. A real child process was terminated at staged validation and the prior database reopened unchanged. Interruption during OS replacement and power loss remain unverified.

CSV import now supports cancellation from the Import menu, bounds the stream while reading, parses off the UI thread and checks cancellation before saving. The suite exercises a 100,000-row synthetic list and rejects the next row. A cancelled import leaves the database and view unchanged. Real Windows UI acceptance remains open.

The third-party inventory at artifacts/third-party-review16-notices records 44 package declarations, including VLC build assets absent from the dependency manifest. All 44 archive SHA-512 hashes match the local NuGet cache records and SHA-256 values are recorded. NuGet signature verification succeeded for all 44 archives without warnings. Of 667 published files, 662 match restored package files by hash and five are application outputs. The bundle includes draft notices, package notices and canonical SPDX license texts. The 323 VLC plugins and 94 VLC script or resource files require individual license and source review. The VideoLAN package declares LGPL-2.1-or-later and has no root notice file. Package signatures and declarations do not establish redistribution clearance.

A private signing rehearsal workflow now checks the source run and commit, verifies
the downloaded ZIP against its file list, signs and timestamps the executable,
packages the signed files and authenticates the final file list with detached CMS.
It regenerates SPDX evidence for the signed candidate. Local synthetic tests cover
safe extraction, checksum rejection, publisher rejection and signature tampering.
The protected environment, real publisher credentials, timestamp service and an
independent download still require a private CI rehearsal. No signed candidate
or public release has been produced by this workflow.

### Latest local verification · review17

The logging factory now honors the configured minimum level, including Debug and
Trace. Invalid numeric levels fall back to Information. The Release build passed
with zero warnings and errors and the full suite passed 366/366. The fresh private
candidate `artifacts/rc/Shotlink-1.0.0-win-x64-review17.zip` has SHA-256
`70A6F9A0B29050B8DB1DF1134EB4BF2028A7A0F6A364171A38DEE6B2EB743B43`.
All 667 files passed ZIP, checksum and SPDX validation. The published SQLite
write check and native playback smoke tests passed. The fresh inventory records
44 packages and their archive signatures verified successfully. Safe extraction
of the complete ZIP passed. Playback used dummy outputs and rapid switching
still emitted decoder diagnostics. The release remains on hold for the gates
listed above.

### Latest local verification · review18

Release publishing now omits unused native import libraries. The private candidate
`artifacts/rc/Shotlink-1.0.0-win-x64-review18.zip` has SHA-256
`7EB9F92B9B4A834D9208963DB21C128628A1122A5820C324DBB1A6C697C04916`.
All 665 files passed ZIP and SPDX validation. The Release build passed with zero
warnings and errors and all 366 tests passed. SQLite write and native playback
smoke tests passed. Rapid playback still emitted decoder diagnostics. All 44
NuGet archive signatures verified. The 420 bundled VLC files matched the
official VideoLAN archive by SHA-256. See the
[VLC review](../docs/vlc-redistribution-review.md) for source and license gaps.

The private signing workflow also checks that only the executable changes
between the reviewed and signed candidates. Its synthetic tests passed. Real
publisher signing, independent verification and packaged acceptance remain open.

### Latest local verification · review19

Recent-project history now creates its directory only during a guarded save.
The focused tests cover a missing directory and a blocking file. The Release
build passed with zero warnings and errors and the full suite passed 368/368.
The unsigned private candidate
`artifacts/rc/Shotlink-1.0.0-win-x64-review19.zip` has SHA-256
`779FE5B9EB64E6BAC09D443CB9689C2EFEAF1717E585D3CF909B7587A85C69CF`.
All 665 files passed ZIP and SPDX validation. SQLite writes, native playback
smoke tests, 44 NuGet archive signatures and the 420-file VLC correspondence
check passed. The official VLC source and binary archives also passed GnuPG
verification against the separately published release-key fingerprint.
The [VLC review](../docs/vlc-redistribution-review.md) records conditional
source-recipe leads and remaining redistribution work. Rapid playback emitted
decoder diagnostics. The protected signing rehearsal and packaged acceptance
remain unrun.

### Latest handoff · review20

The desktop now holds window closing until asynchronous player cleanup finishes.
The default database path is constructed without creating a profile directory
during startup. `tests/Shotlink.Desktop.SmokeTests` runs the actual XAML with
Avalonia's headless backend and disposable project data. It checks first-render
shot text, search bindings and navigation across the four pages, and delayed,
synchronous and failed shutdown. The smoke project is included in the solution
and both Windows CI workflows. It cannot verify native embedding or audio.

`dotnet build Shotlink.slnx -c Release --no-restore -m:1` passed with zero
warnings and errors. `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj -c Release --no-restore -m:1`
passed 369/369. The headless smoke command passed. The unsigned private
`artifacts/rc/Shotlink-1.0.0-win-x64-review20.zip` has SHA-256
`1BF1E6940E2946D7B77BAA4621B0CFFEEAC3D1ACB0DD9F360111C74F8030F35C`.
All 665 files passed ZIP and SPDX validation. SQLite writes, native playback
smoke checks and 420-file VLC correspondence passed. The 44 package archive
hashes match review19, whose signatures were verified. Rapid playback still
emitted decoder diagnostics. The 12 checklist entries remain open pending the
full acceptance and release gates.

### Latest handoff · review21

Preview resolves selected clips only while the player is open. A selection or
page change, close or shutdown invalidates pending results before they can
update playback. Preview results leave the media browser's file availability
state intact. The headless suite includes a check for that behavior.

The Release solution build passed with zero warnings and errors, the core
Release suite passed 369/369, and the desktop headless smoke checks passed.
The unsigned private ZIP
`artifacts/rc/Shotlink-1.0.0-win-x64-review21.zip` has SHA-256
`AF89DAFC11CC7FC9339D64436580F9B51068DF375D6ADA4E0C344DB6A052179D`.
All 665 files passed package checksum and SPDX validation. Compared with
review20, only `Shotlink.Desktop.dll` changed. Published SQLite 3.55.0 passed a
write check. The native playback probe passed its normal and rapid runs using
synthetic clips and dummy outputs. Rapid switching still emitted decoder and
demux diagnostics. The probe does not exercise the desktop player window.

The candidate restore used the locked dependencies with NuGet audit disabled
because the local feed was unreachable. The clean-profile Windows checklist,
isolated OS monitoring, VLC redistribution review, protected signing rehearsal,
private reporting channel verification and release decision remain open.

### Review21 · Windows host playback acceptance

The ZIP matched the review21 SHA-256 above. Verified extraction into a path
with spaces and Unicode checked all 665 files. The extracted SQLite engine
passed its write check. Authenticode reported `NotSigned`.

On Windows x64 build 26300, under the existing non-elevated desktop profile,
an external harness loaded the exact published assemblies and opened Shotlink's
real Avalonia player window with a synthetic H.264/AAC tone clip. Win32
reported the video output as a child of the embedded surface, and VLC reported
34 displayed frames, 118 played audio buffers and zero lost audio buffers
in the initial sample. The run exercised rapid selection, seek, end/replay,
close while playing and reopen. The Direct3D11 thumbnail and H.264 decoder
diagnostics did not fail those checks. See the local
`artifacts/acceptance-review21/embedded-transport.log`.

Speaker audibility and full application workflows remain open. The available
desktop uses an existing profile with the SDK and FFprobe installed. No
isolated Windows VM was available for the clean-profile checklist or OS
monitoring. The harness exercised the player window directly with synthetic
selection events. No application code changes were needed for the checks run.

### Review21 · GitHub prerelease preparation

The maintainer selected the portable win-x64 ZIP for GitHub and deferred
Microsoft Store MSIX packaging until after the initial GitHub release.
`1.0.0-rc.1` is the proposed prerelease tag. Review21 is an unsigned private
test candidate built from a working tree with uncommitted changes. Its About
version is `1.0.0`.

VirusTotal reported zero flags from [69 engines for the executable](https://www.virustotal.com/gui/file/1673ada965a4ab3e8bb111aabb101e605ef72cc7acd1059ef4892ace2bf4a74e)
and [63 for the ZIP](https://www.virustotal.com/gui/file/af89dafc11cc7fc9339d64436580f9b51068df375d6ada4e0c344db6a052179d).
VirusTotal warned that the ZIP exceeded its limits for scanning contained
files, and some archive engines timed out or could not process the file.
This is antivirus evidence for the exact reviewed bytes. Publisher trust,
clean-profile acceptance and redistribution review remain open.

Reverified the ZIP digest and all 665 publish-tree file hashes. Generated the
candidate-specific draft inventory in `artifacts/third-party-review21-notices`
with 44 package declarations. This inventory is review material for the final
notices and source information. The review21 ZIP bytes are unchanged.

### RC.1 · Self-signed private testing package

Created `artifacts/rc/rc1-self-signed/Shotlink-1.0.0-rc.1-win-x64-self-signed.zip`
from verified review21. SHA-256
`444244B611CC749FDEF895BDC732AFA4F9997AA5B3989EFD2784E0E345D1BB7F`.
Only `Shotlink.Desktop.exe` changed. The ZIP and all 665 file checksums
verified, and published SQLite passed the write check. The original review21
ZIP remains available.

Authenticode identified the self-signed `Shotlink RC Test Signing` certificate
with thumbprint `F6EBC2561AF2CE3FFC0A5C399680C96AF7571ED4` and reported
an untrusted root. No timestamp or certificate trust was added. The public
certificate and ZIP checksum are separate files. Prior VirusTotal results
apply to the original unsigned bytes. Signed-package acceptance and the
redistribution gate remain open.

VirusTotal finished the fresh RC.1 scans. It reported
[0 of 69 for the signed executable](https://www.virustotal.com/gui/file/f32070bbf632c4e0652c7b47f2b625164801012b55ed095d0dfdd01a7b3da745)
and [0 of 63 for the signed-package ZIP](https://www.virustotal.com/gui/file/444244b611cc749fdef895bdc732afa4f9997aa5b3989efd2784e0e345d1bb7f).
VirusTotal's archive limits prevented a per-member scan of this upload.
The [VLC review](../docs/vlc-redistribution-review.md) now ties the exact
RC.1 binaries to the upstream release archive and source revision. The
Windows contrib inventory, corresponding source and final notices remain
open for public redistribution.

### RC.2 · Portable ZIP with optional installed VLC

The RC.2 app reports `1.0.0-rc.2`. The Windows x64 package excludes native
VLC and the unused LibVLCSharp.Avalonia package. Preview loads VLC from
`%ProgramFiles%\VideoLAN\VLC` or the absolute directory set in
`SHOTLINK_VLC_DIR`. The ZIP at
`artifacts/rc/rc2/Shotlink-1.0.0-rc.2-win-x64.zip` has SHA-256
`9C3915B827860AE66DB9171085123BA7F4698E9C5C7CA321A73F16D647261CF3`.
All 274 packaged files passed checksums and SPDX validation. The executable
uses the same self-signed test certificate as RC.1 with no timestamp. The ZIP
contains third-party notices and the LibVLCSharp license. The exact
`libvlcsharp-3.10.2-source.tar.gz` is a separate release asset and should be
published alongside the ZIP.

Locked restore, the Release build, all 369 core tests, headless desktop smoke,
and the published SQLite write check passed. A separate NuGet advisory query
reported no known vulnerable packages, including transitive dependencies.
From a verified extraction in
a path with spaces and Unicode, a Windows host harness opened the packaged
player using VLC 3.0.24 x64 from both its standard install and a separate
folder containing spaces through the override. Both runs verified embedded
frames, 105 played audio buffers with zero lost, rapid selection, seek,
end/replay, close and reopen. The unavailable-runtime scenario used a
nonexistent override on that same host. The player reported the setup issue
and project create/reopen, shot persistence and JSON export passed.

The available host has VLC installed. A clean Windows profile with VLC
physically absent, speaker audibility and the full manual checklist remain
open. RC.2 has its own hashes and has not been submitted to VirusTotal.

### RC.2 · Public GitHub prerelease

On 2026-12-23 the maintainer published
[`1.0.0-rc.2`](https://github.com/DeathScytheCoding/shotlink/releases/tag/1.0.0-rc.2)
as a GitHub prerelease. The tag points at `3a34852`, the merge of PR #15. The
release supersedes the private RC.2 ZIP described above. That ZIP was built on
2026-12-15 from an earlier commit and has a different hash.

Locked restores with NuGet audit enabled reported no vulnerable packages. All 375
core tests passed, and the headless desktop smoke checks passed. The self-contained
win-x64 publish has 244 files and 122,260,899 bytes. The executable reports
`1.0.0-rc.2+3a34852a86f3251b0b611d9ab3c5b8b27fd2ecad`. The published SQLite
3.55.0 passed the in-memory write check, and the candidate contains no native VLC
files.

The executable is signed with the self-signed `Shotlink RC Test Signing` certificate
used for RC.1 (thumbprint `F6EBC2561AF2CE3FFC0A5C399680C96AF7571ED4`), with no
timestamp. Authenticode reported an untrusted root. Only the executable was signed
before checksums and packaging. `Package-Candidate.ps1` verified all 244 file hashes
inside `Shotlink-1.0.0-rc.2-win-x64.zip` (54,210,986 bytes). SHA-256
`6EBF6C846A2E650C0F2B981E0F4FE3F0760190F8CE1399189CE5DC1A2922F063`.
An independent certutil hash and the GitHub asset digest match. The release assets
are the ZIP and its `.sha256` file. The local evidence is in
`artifacts/rc/public-rc2`, including `files.sha256.csv`, the public certificate and
`commit.txt`.

The packaging scripts ran under PowerShell 7.5.4 because they need APIs that
Windows PowerShell 5.1 lacks. This build has not been submitted to VirusTotal. It
has no SPDX manifest, third-party inventory or packaged acceptance run, and the
release does not include the LibVLCSharp source archive as a separate asset.

### RC.2 · License and provenance review

Reviewed on 2026-12-24 against the public ZIP, downloaded again from GitHub. Its
SHA-256 matches the value above.

- **Inventory.** The 244 files come from 42 NuGet packages, including the .NET
  runtime pack. 239 files match a restored package file by SHA-256. The other five
  are Shotlink's own outputs. The ZIP contains no native VLC files.
- **LibVLCSharp source.** The shipped `LibVLCSharp.dll` is byte-identical to the
  `net10.0` file in the 3.10.2 NuGet package. The DLL and the package metadata both
  name commit `3082c09ca955131c705fc4767fde03e9c4a14999`, which is the upstream
  `3.10.2` tag. `libvlcsharp-3.10.2-source.tar.gz` was made from that commit using
  VideoLAN's GitHub mirror. SHA-256
  `C035B9DF25D45ECB18F9F70172CF0D65803005B5B9AF00439E7D63CE81B4C727`.
- **Gap in the published ZIP.** RC.2 contains no third-party notices or license
  texts, including the LGPL text for LibVLCSharp and the font licenses. The release
  also has no LibVLCSharp source archive. GitHub rejected an approved upload of both
  on 2026-12-24 because the release is immutable. The next release must carry them.
- **Fix for later builds.** The build now publishes `LICENSE.txt` and a `licenses`
  folder. A local publish of this change had the same file list as RC.2 plus those
  22 files. `Test-ThirdPartyNotices.ps1` found all 42 packages covered.
- **Licenses.** MIT, Apache-2.0, BSD-3-Clause, LGPL-2.1-or-later for LibVLCSharp,
  and public-domain SQLite. Sora, Work Sans and Inter are embedded fonts under the
  SIL Open Font License 1.1.

The components compiled into `av_libglesv2.dll` were identified from strings in the
binary and ANGLE's build files at the package's commit. No upstream build log was
available, so that list may be incomplete. This is a maintainer's review and not
legal advice.

`Review Windows candidate` could not run while the repository was public because it
required a private one. It now runs in public without storing the build. The signing
rehearsal still requires a private repository.

On 2026-12-24 the maintainer decided to ship 1.0 without trusted signing, and to
support Windows 11 25H2 or newer with Windows 10 22H2 on a best-effort basis.

### RC.3 · Public GitHub prerelease

On 2026-12-24 the maintainer asked for
[`1.0.0-rc.3`](https://github.com/DeathScytheCoding/shotlink/releases/tag/1.0.0-rc.3)
to be published as a GitHub prerelease. The tag points at
`5d8e6031667fd7470b6b360905d573e70e2d88dc`. It adds the hardening fixes from PR #19 and
the license notices from PR #18. The release is immutable.

The ZIP was built on Windows from a clean clone of that commit with SDK 10.0.405.
Locked restores with NuGet audit passed. All 395 core tests and the headless smoke
checks passed. The candidate has 266 files and 122,606,844 bytes. The published SQLite
3.55.0 passed its write check, all 42 package signatures verified, and the notices
covered all 42 packages. The executable is unsigned and the ZIP has no native VLC files.

`Shotlink-1.0.0-rc.3-win-x64.zip` is 54,312,720 bytes. SHA-256
`A1629C3F293F9EE57030452D116FAC3FEAC1F60B89296EF074C10A4919DCE3A8`. A separate download
from the public page matches it. The release also has the `.sha256` file and
`libvlcsharp-3.10.2-source.tar.gz`, whose hash matches the RC.2 review above.

No hands-on test of the packaged app was recorded before publication. The full Windows
checklist remains open, and this build has not been submitted to VirusTotal.
