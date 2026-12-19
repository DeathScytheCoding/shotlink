# VLC redistribution review

This is a working review record. Public distribution remains on hold pending a
complete component and corresponding-source review.

## Binary correspondence

The review19 Windows candidate contains 420 files under `libvlc/win-x64`.
Each file matched the corresponding entry in the official
[VideoLAN 3.0.24 win64 ZIP](https://downloads.videolan.org/videolan/vlc/3.0.24/win64/vlc-3.0.24-win64.zip)
by SHA-256. The archive matched the published checksum
`FCF30850371AD10C9373CC4F0F4501E7DEE49E3E9AE9F20C72FB2661A1CA6323`.
The two import libraries supplied by the NuGet package are excluded from the
Release publish because the application does not load them.

Run the correspondence check with a locally obtained official archive.

```powershell
./tools/Test-VlcUpstreamCorrespondence.ps1 -Candidate <candidate> -OfficialZip <official-zip> -Report <new-report.csv>
```

The script pins the archive hash and checks every bundled VLC file. The local
review report is `artifacts/vlc-upstream-review/review19-correspondence.csv`.
The archive checksum and correspondence establish byte identity with the
downloaded upstream archive. They do not establish all applicable licenses.

## Source and license review

The official [3.0.24 source archive](https://downloads.videolan.org/videolan/vlc/3.0.24/vlc-3.0.24.tar.xz)
matched its published SHA-256
`E7CAB503D1D7D5849B89D2CF0E1EE60D0EF6D012407791B644B9CFC0CC225FDF`.
The source archive and official Windows ZIP both passed GnuPG signature
verification in an isolated keyring. The key fingerprint
`A341FD7684DBC1FFD69BC25A1D77C0AE835B911E` matches the separately archived
[VideoLAN release-key announcement](https://www.mail-archive.com/vlc-commits@videolan.org/msg71537.html).
The public key was extracted from the source header and checked against that
fingerprint before signature verification. Verification logs are in
`artifacts/vlc-upstream-review/review19-source-signature.txt` and
`artifacts/vlc-upstream-review/review19-binary-signature.txt`.

VideoLAN describes the engine as LGPL and cautions that some plugins have more
restrictive licenses. See the [upstream licensing statement](https://images.videolan.org/press/lgpl-libvlc.html).
The source headers for the MP4, Matroska, AVI and avcodec modules identify
LGPL version 2.1 or later. These headers provide review leads for the matching
plugin names. Linked codec libraries and other modules have their own terms.

The `Find-VlcPluginSourceLeads.ps1` tool checks the pinned source archive hash,
then collects source files named in the upstream Makefile recipes for the
321 bundled plugin DLLs. The review19 report is
`artifacts/vlc-upstream-review/review19-plugin-recipe-leads-expanded.csv`.
It contains 566 source leads, including 35 GPL mentions and 15 unclassified
headers. The recipes include conditional sources and the header classifications
are text matches. Review the actual Windows build configuration and linked
dependencies before assigning a license to a binary.

Before approving redistribution, review the complete plugin and script list,
the upstream build configuration and the corresponding sources for linked
dependencies. Record applicable copyright notices, license texts, source access
and replacement rights. Verify that the source and build information covers the
actual Windows binaries. Include approved notices and source instructions with
the distributed package. Resolve any incompatible or uncleared components and
repeat playback and inventory validation after changes.

## Exact self-signed RC.1

The bundled VLC tree contains 420 files, all byte-identical to the official
VideoLAN win64 ZIP. The inventory includes 321 plugin DLLs, two engine DLLs,
35 compiled Lua files, two JARs and other resources. RC.1 contains neither
`COPYING` nor `COPYING.LIB` in its VLC runtime directory.

The two engine DLLs embed the changeset `3.0.24-rc1-0-g6de05adcba`. The
verified upstream source archive reports the exact same string in
`src/revision.txt`. The embedded configuration in `libvlccore.dll` targets
`x86_64-w64-mingw32` and identifies the Windows contrib directory and
enabled codec and playback dependencies. These checks link the VLC source
revision and Windows build configuration to the exact binaries in RC.1.

VideoLAN's [3.0.24 CI configuration](https://raw.githubusercontent.com/videolan/vlc/3.0.24/extras/ci/gitlab-ci.yml)
selects a prebuilt contrib archive keyed to the Windows job and the latest
Git revision affecting contrib. The [selection script](https://raw.githubusercontent.com/videolan/vlc/3.0.24/extras/ci/get-contrib-sha.sh)
requires Git history, and the source tarball includes contrib recipes and
patches but lacks the archive contents. The [upstream contrib mirror](https://download.videolan.org/contrib/)
provides individual source tarballs. It does not identify what went into this
build. The missing evidence is the exact Win64 contrib manifest or build log
and the corresponding source and notices for the linked libraries, JARs and
other shipped resources. Use the actual build revision when requesting these
materials from VideoLAN.

The local `artifacts/vlc-upstream-review/rc1-review-material` directory
contains the verified VLC source tarball, signature, SHA-256, upstream
copyright and license files, and the report for all 420 binary matches.
These review materials are separate from the signed ZIP. They do not include
the missing contrib source and notices. VideoLAN's
[redistribution guidance](https://docs.videolan.me/vlc-user/desktop/3.0/en/support/faq/legalconcerns.html)
calls for making the corresponding sources available with the binaries.
Hold public distribution of this bundled ZIP until the missing materials
are verified and the final notices and source assets are prepared.

## Feasibility of preview with a separate VLC install

An isolated copy of the RC.1 payload with its native VLC tree omitted did not
automatically find the installed VLC 3.0.24 x64 runtime. Shotlink's existing
unavailable-preview message appeared. Calling LibVLCSharp's supported
`Core.Initialize(directory)` from the test harness with the local VideoLAN
installation directory enabled the production player window with that same
payload. The run reported 28 displayed frames, 104 played audio buffers and
zero lost audio buffers. Rapid selection, seek, end/replay, close and reopen
passed. It used the real Windows player window on the existing host profile.

The test establishes feasibility. A new public RC still needs explicit runtime
discovery on first preview, packaging that excludes the native VLC tree,
notice and source review for the shipped managed bindings and other dependencies,
and validation of the exact new package with and without VLC installed.
