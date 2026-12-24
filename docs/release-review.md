# Windows candidate review

The `Review Windows candidate` workflow rebuilds the release on a clean GitHub-hosted Windows machine. It runs on pull requests that change dependencies, license notices or release tools, and on demand from the default branch. On-demand runs use the `release-candidate` environment. Configure required reviewers and restrict deployment branches in that environment. Pull request runs have read-only access and no environment.

The job performs locked restores with a dependency audit, runs the tests, publishes a self contained win-x64 build, checks its files, packages the ZIP and validates an SPDX file manifest. While the repository is public it stores the commit, runner details, checksums, SBOM and third-party inventory for 30 days, without the build. In a private repository it stores an **unsigned review artifact** that also includes the ZIP, for seven days. The signing rehearsal needs that ZIP, so it works only in a private repository. The SBOM package detector can include Debug-only dependencies; reconcile package and native asset licenses against the actual Release files.

The rehearsal does not sign or publish a release. Before public distribution, the maintainer must select the supported Windows versions and publisher identity, complete license and source review, configure the signing or authenticated distribution method, and run the [packaged acceptance checklist](../plans/v1-manual-test-checklist.md). Sign and timestamp the executable before generating the final inventory and ZIP. Authenticate the final ZIP checksum and record provenance. Any rebuild or signature change requires fresh validation and acceptance of the resulting artifact.

## Third-party review inventory

After publishing the Release candidate, run the inventory script with an empty output directory outside the candidate.

```powershell
./tools/Write-ThirdPartyInventory.ps1 -Candidate artifacts/rc/win-x64-1.0-review20 -OutputDirectory artifacts/third-party-review20-notices
./tools/Test-NugetPackageSignatures.ps1 -Declarations artifacts/third-party-review20-notices/package-declarations.csv -Report artifacts/third-party-review20-notices/nuget-signature-verification.txt
```

The inventory records package declarations from the Release dependency manifest and matches published files against restored package files by SHA-256. This includes build assets such as VLC that may be absent from the dependency manifest. It records package archive hashes, checks them against the local NuGet cache records and copies package-provided notice files. The signature check verifies the NuGet archive signatures. The origins CSV may list multiple identical files from different package paths.

The output includes a draft notice document and canonical license texts. Review unmatched files, VLC plugins and scripts, embedded fonts, native libraries and missing license texts individually. Package metadata and signatures require a separate review of source availability, replacement rights and redistribution terms before the notices can be approved for distribution.

## Notices in the ZIP

The files in `licenses/third-party` are published into the ZIP's `licenses` folder, and Shotlink's own license becomes `LICENSE.txt`. After changing a dependency, update `licenses/third-party/THIRD-PARTY-NOTICES.md` and the matching texts, then check a published candidate against its inventory.

```powershell
./tools/Test-ThirdPartyNotices.ps1 -Candidate <candidate> -Inventory <inventory-directory>
```

The check compares every package, version and declared license, and confirms that notices supplied by the packages reach the ZIP. It can't detect a new embedded font or a new library compiled into a native DLL. Review those by hand.

LibVLCSharp is LGPL, so each release needs its matching source beside the ZIP. Published releases here are immutable. Create a draft, attach the ZIP, its checksum and the source archive, check all three, and only then publish. Recreate the archive from the commit recorded in the package metadata.

```powershell
git clone https://code.videolan.org/videolan/LibVLCSharp.git
git -C LibVLCSharp archive --format=tar.gz --prefix=libvlcsharp-3.10.2/ -o libvlcsharp-3.10.2-source.tar.gz 3082c09ca955131c705fc4767fde03e9c4a14999
```

Keep the previous working ZIP and project backups for rollback. Promote only the exact artifact accepted by the maintainer. Public tagging, upload and announcement require explicit release authorization.

## Private signing rehearsal

Version 1.0 ships without trusted signing, so this workflow is not part of the 1.0 release. It is kept for a later signed release.

The `Sign private Windows candidate` workflow takes the run ID of a successful
`Review Windows candidate` run on the same default-branch commit. It checks the
run identity, verifies the downloaded file hashes before extraction, signs and
timestamps the executable, packages the result once, and generates a new SPDX
manifest. The source third-party inventory is retained as source-review evidence.
The final file list is signed with a detached CMS signature. The workflow stores
the result as a private, seven-day artifact and has no publication step.

Before dispatch, configure the `release-signing` environment with required
reviewers and default-branch deployment restrictions. Limit access to its secrets.
The environment needs `RELEASE_PFX_BASE64` and `RELEASE_PFX_PASSWORD` secrets and
`RELEASE_CERT_THUMBPRINT`, `RELEASE_TIMESTAMP_URL` and `RELEASE_PUBLISHER` variables.
Use an approved code-signing identity and HTTPS timestamp service. If the publisher
uses a hardware-backed signing service, adapt and review the signing integration
with that provider before running the workflow. Never commit the PFX or its password.
The `release-candidate` environment also needs its own reviewer and branch rules.

After downloading the private artifact independently, obtain the expected publisher
thumbprint through a trusted channel. From a trusted checkout, verify the signed
manifest and all listed files before inspecting the ZIP.

```powershell
./tools/Write-ReleaseManifest.ps1 -Directory <downloaded-artifact> -Verify -Thumbprint <trusted-thumbprint>
./tools/Expand-VerifiedCandidate.ps1 -ZipPath <downloaded-artifact>/Shotlink-win-x64.zip -Checksums <downloaded-artifact>/files.sha256.csv -Destination <new-directory>
Get-AuthenticodeSignature -LiteralPath <new-directory>/Shotlink.Desktop.exe
```

Confirm the executable has the expected publisher and a valid timestamp with
Windows SDK SignTool verification. Check the provenance and review the final SPDX
and third-party obligations. Perform packaged acceptance on these exact bytes.
The detached CMS signature requires a trusted certificate chain at verification
time. Long-term archival validation needs a separate timestamping and certificate
retention policy. The protected workflow still requires a real private CI run
and independent download verification before R6 can be marked verified.

The [VLC redistribution review](vlc-redistribution-review.md) records upstream
binary correspondence and outstanding source and license work.

## Local native playback smoke test

On Windows x64, use a trusted development FFmpeg with the libx264 and libvpx-vp9 encoders to create synthetic fixtures in an empty directory. This tool is for candidate testing and is not distributed with Shotlink.

```powershell
$candidate = (Resolve-Path artifacts/rc/win-x64-1.0-review20).Path
$fixtures = [IO.Path]::GetFullPath('artifacts/playback-smoke-new')
./tools/New-PlaybackFixtures.ps1 -OutputDirectory $fixtures
dotnet build tools/PlaybackProbe/PlaybackProbe.csproj "-p:CandidateDirectory=$candidate"
dotnet tools/PlaybackProbe/bin/Debug/net10.0/PlaybackProbe.dll $candidate $fixtures
dotnet tools/PlaybackProbe/bin/Debug/net10.0/PlaybackProbe.dll $candidate $fixtures --rapid
./tools/Test-PublishedSqlite.ps1 -Candidate $candidate
```

The playback probe uses the published VLC libraries with dummy outputs. It checks video output, seek and replay for the generated containers, rejects a disguised playlist, and can exercise rapid switching. It does not verify Avalonia surface embedding, audible output, network isolation or real production codecs. MXF is supported for organization and export, and the shipped VLC build cannot preview it. Complete the packaged manual checklist for those remaining acceptance checks.
## Deferred installer prototype

The initial GitHub release uses the portable ZIP. The Inno Setup prototype is
outside the initial release, and Microsoft Store MSIX is the planned installed
option after launch.

Build the per-user x64 setup executable from the same verified publish tree as
the ZIP. Supply Inno Setup 6.3 or later and an output directory outside that
tree. The build verifies the payload against its checksum list before compiling.

```powershell
./tools/Build-WindowsInstaller.ps1 -Candidate <publish-tree> -Checksums <files.sha256.csv> -OutputDirectory <installer-output> -Compiler <path-to-ISCC.exe>
```

Setup installs to `%LOCALAPPDATA%\Programs\Shotlink` without elevation and adds
a Start menu entry. Keep the application identity stable across updates. Include
the approved third-party notices in the final payload and regenerate its
checksum list before packaging. Sign the app payload and setup executable
before recording the final installer hash.

Check first install, installed file hashes, embedded playback, update while
Shotlink is open, rollback and uninstall on a clean standard-user Windows x64
profile. Check that uninstall removes the Start menu entry and installed files
and leaves projects, media, recent history and logs available. An installer
candidate requires its own acceptance run.
