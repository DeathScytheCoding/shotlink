# V1 manual test checklist

## Automated evidence before manual acceptance

The Release headless desktop smoke checks pass for initial shot rendering,
search and navigation across Shot, Link, Transfer and Media, plus delayed,
synchronous and failed asynchronous shutdown. Run them with
`dotnet run --project tests/Shotlink.Desktop.SmokeTests -c Release`.
These checks use an in-memory Avalonia window backend and disposable project
fixtures. Run the checklist on the current portable candidate. Record
the ZIP digest with the results and repeat acceptance for the exact approved
public candidate if its bytes change. See [release evidence](v1-release-evidence.md).

The [Windows acceptance workflow](../.github/workflows/windows-acceptance.yml) runs once when a
pull request into `main` is opened, each time the `run-acceptance` label is added to one, or on
demand from the Actions tab. It runs a scripted pass over
the functional items below on a GitHub-hosted Windows machine with
`tests/Shotlink.Desktop.Acceptance` (real window and dialogs, headless renderer, screenshots), and
starts and closes the published build with `tests/tools/Test-PackagedLaunch.ps1`. Its report lists
the items it leaves for a person. It does not replace acceptance of the exact candidate ZIP.

Record the candidate SHA-256 list, Windows version, architecture, account type, tester and date with each run. Keep the project and media fixtures outside the application folder. Use synthetic footage and record source hashes before and after each export.

## V1-20 / V1-21 / V1-22 · Packaged acceptance

- [ ] Run the existing checks below against the exact unpacked candidate. Record pass/fail and evidence for each check. Repeat with a realistically sized synthetic project.
- [ ] Create shots and links, reorder under a filter, save as beside same named files with different contents, close and reopen. Compare clip IDs, order, JSON paths and copied hashes with the intended source.
- [ ] Open a received project and decline media locations. Confirm shots remain inspectable and no referenced media is accessed. Approve only selected roots; exercise preview, Explorer, drag, relink and both exports.
- [ ] Exercise Sharing and Full JSON presets, cancel each dialog, and compare parsed output with the schema. Check missing, blocked, ambiguous and external paths.
- [ ] Copy to Folders with collisions and a large size estimate. Cancel mid-copy, verify completed files and counts, and confirm source hashes remain unchanged.
- [ ] Exercise rapid player switching, end/replay, seek, close while playing and reopen. Resize and move the player between displays with different scaling, and verify the video stays within the player. Record missing runtime and unsupported media behavior.
- [ ] In an isolated standard-user VM, capture process, file, registry and network activity during startup, browsing, probing, playback, relink, export and exit. Investigate unexpected access and record child process lifetimes.

## V1-23 / V1-24 · Distribution and clean profile

- [ ] Verify the ZIP against the published SHA-256 checksum. Record the exact ZIP hash and Windows version. Use Windows 11 25H2 or newer for the supported run. Windows 10 22H2 is optional.
- [ ] On a clean standard-user profile without the SDK or FFprobe, extract the ZIP into a folder with spaces and Unicode. Create, close and reopen a project. Confirm organization works without FFprobe.
- [ ] With VLC absent, open **View → Player** and confirm Shotlink displays the setup message and can still create projects and export. Install VLC 3.x x64, restart Shotlink and check embedded video and speaker audio. Also try an absolute VLC folder override and an invalid override using `SHOTLINK_VLC_DIR`.
- [ ] Install a trusted external FFprobe, refresh metadata, and verify failure and timeout messages with a controlled executable.
- [ ] Close the app, back up the project, upgrade a real legacy fixture and reopen it. Verify the retained pre-upgrade copy, links, IDs and order. Exercise failed upgrade recovery in a second session.
- [ ] Extract the next version alongside the previous one. Verify update, rollback and removal leave projects, media and user history intact. Record any remaining files.
- [ ] Record untested environments, failures and maintainer acceptance. Do not mark release ready while required evidence is missing.

Launch `Shotlink.Desktop.exe` from the extracted candidate for packaged acceptance. For development checks, use `dotnet run --project src/Shotlink.Desktop`. Make a test project with about six short video clips, including two with the same filename in different folders, and a CSV of about five shots. Install FFprobe for the metadata checks using the [FFprobe guide](../docs/ffprobe.md).

## V1-27 Shots visible without toggling a filter
- [ ] New project, Import > CSV: all shots appear immediately on Shot, Link and Transfer pages.
- [ ] Add a shot to an empty project: it appears. Add another: it appears at the end.
- [ ] Turn on the Complete filter, add a shot: it stays hidden (it is Missing). Turn the filter off: it shows.
- [ ] Delete a shot: it disappears and another is selected.
- [ ] Open a different project: the list switches to that project's shots.

## V1-26 Delete Shot buttons and confirmation
- [ ] Shot page toolbar has a Delete button; Link page toolbar has Delete Shot. Both are disabled with no shot selected.
- [ ] Clicking either asks for confirmation. Cancel keeps the shot; Delete removes it.
- [ ] Edit menu > Delete Shot and the Delete key also ask first.
- [ ] Media files stay on disk and in the media list after a shot is deleted.
- [ ] Dialog looks right (size, glass styling, buttons).

## V1-28 Player replay after end
- [ ] Open View > Player, select a short clip on the Link page, let it play to the end.
- [ ] Press Play: it restarts from the beginning.
- [ ] Play to the end again, then drag the seek bar back: playback resumes from that point.
- [ ] Pause and Stop still behave normally mid-clip.

## V1-29 Linked/unlinked dot (Link page, Media Files list)
- [ ] Unlinked file shows gray dot + "Unlinked"; linked file shows green dot + "Linked".
- [ ] Link a file to a shot: it flips to Linked immediately.
- [ ] Unlink it (X on the clip row): flips back. Link the same file to two shots, unlink one: stays Linked.
- [ ] Deleting the only shot it was linked to flips it to Unlinked.
- [ ] Close and reopen the project: dots are correct.
- [ ] A missing file still shows its red "File missing" text; the dot is independent.

## V1-30 Media search and filter
- [ ] Search box filters by filename, case-insensitive.
- [ ] Filter > Unlinked shows only unused files; Linked shows only used ones; both or neither shows all.
- [ ] Search and filter combine. "No media files found." appears when nothing matches.
- [ ] Filter updates live when you link a file while the Unlinked filter is on.

## V1-31 Remove media file
- [ ] Remove is disabled with no file selected.
- [ ] Remove an unlinked file: confirm dialog, then it leaves the list. The file is still on disk.
- [ ] Remove a linked file: the dialog warns about shot links; afterwards the shot's clip count and status (Missing/Incomplete/Complete) update.
- [ ] Reopen the project: the file is still gone.

## V1-02 Search by linked clip filename
- [ ] Type part of a linked clip's filename in the shot search: that shot appears with "Matching clip: <name>".
- [ ] Name/notes search still works; clearing the box removes the "Matching clip" line.
- [ ] Check on Shot, Link and Transfer pages.

## V1-04 Missing media filter and indicator
- [ ] Rename or move a linked media file outside the app, then reopen the project.
- [ ] The shot row shows red "⚠ Missing media"; on the Link page the clip shows "(file missing)".
- [ ] Filter > "Has missing media" shows only those shots; it combines with the status pills and search.
- [ ] Restore the file and reopen: indicators clear. (Note: indicators don't update live, only on load/link/relink.)

## V1-05 Per-shot clip count
- [ ] Each row shows "N clip(s)"; it updates on link, unlink, media removal and reload.

## V1-07 Open a clip's folder
- [ ] Link page, "Folder" button on a linked clip opens Explorer with the file selected.
- [ ] On a missing clip it opens nothing and the status bar says the file is missing and where it was expected.

## V1-10 / V1-11 / V1-12 Relink Missing Media
- [ ] Move several media files (including two same-named files in different subfolders) to a new folder tree.
- [ ] Link page > Relink Missing…, choose the new root folder.
- [ ] Preview shows: matched files preselected, the duplicate-name file as ambiguous (nothing preselected), and unmatched files marked not found.
- [ ] Cancel changes nothing. Relink with an ambiguous file left unselected leaves that file missing.
- [ ] After applying: files are no longer missing, shot links and clip counts are unchanged, duration/resolution fill in (needs FFprobe).
- [ ] Project is marked dirty; save and reopen keeps the new paths.
- [ ] With nothing missing, the button reports "No media files are missing."

## V1-32 Media tab
- [ ] New Media tab (after Transfer). Browse… picks a folder; folders list first, then only supported videos.
- [ ] Double-click a folder opens it; Up goes to the parent.
- [ ] With the player open, selecting a video previews it. Switch to Link and select a different clip: only the Link selection plays. Switch back to Media: the Media selection plays.
- [ ] Leaving to Shot or Transfer stops playback.
- [ ] Add to Project adds the file; it then shows "In project" and Add is disabled. It appears in the Link page media list.
- [ ] Add to Project with no project open shows a clear message.
- [ ] A file already in the project (same path) is never duplicated.

## V1-13 to V1-19 Docs
- [ ] README reads correctly: organizer-first, Windows-only, no EDL or cross-platform claims, backup and export sections make sense.
- [ ] `docs/manifest-schema.md`: export a manifest and compare fields and example to the real file.
- [ ] Run Copy to Folders and compare the resulting layout and collision naming with the [Copy to Folders guide](../docs/copy-to-folders.md).
- [ ] `docs/ffprobe.md`: confirm the stated lookup order and that FFprobe is not bundled matches your intent.
- [ ] Transfer page Export menu: placeholder items are labelled "(not in v1.0)".

## V1-25 Version and About
- [ ] Help > About shows the tested build's version (for example, `1.0.0-rc.3`) and explains that projects reference external media. Confirm the dialog fits on screen.
- [ ] Changing `<Version>` in `Directory.Build.props` and rebuilding changes About.

## Interrupted work
Use a project with enough footage that copying takes at least a minute.
- [ ] Start Copy to Folders, then close the project. The status bar reports how many clips were copied and how many were not. Every file in the destination plays or matches its source size.
- [ ] Start Copy to Folders, then exit Shotlink. It closes within about 10 seconds and leaves no partial file.
- [ ] Add many videos with FFprobe installed and press Cancel Scan in the status bar. The scan reports it was cancelled, no `ffprobe.exe` stays in Task Manager, and a second scan works.
- [ ] Use Save As over an existing project that is open in a second Shotlink window. Neither project is damaged.
- [ ] Use Save As into a folder you cannot write to. The status bar explains the failure and the original project stays open.

## Regression sweep
- [ ] V1-06 reorder arrows still work on all three pages, and exports follow the order.
- [ ] Status pill filters, search, link/unlink, Save, Save As and reopen all still work.
- [ ] Check the status bar and the app logs (`%LOCALAPPDATA%\Shotlink\logs`) for unexpected errors during the above.

## Scope

V1-08 and V1-09 are planned for 2.0 and are outside this checklist. Record the packaged checks above against the exact candidate before release.
