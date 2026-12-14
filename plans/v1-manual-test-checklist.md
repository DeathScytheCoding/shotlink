# V1 manual test checklist (overnight session, 2026-12-10)

Setup: `dotnet run --project src/Shotlink.Desktop`. Make a test project with ~6 short video clips (at least two with the same filename in different folders), plus a CSV of ~5 shots. Install FFprobe (see `docs/ffprobe.md`) for the metadata checks.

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
- [ ] `docs/copy-to-folders.md`: run Copy to Folders and compare layout and collision naming (`name.ext - 1.ext`) to the doc.
- [ ] `docs/ffprobe.md`: confirm the stated lookup order and that FFprobe is not bundled matches your intent.
- [ ] Transfer page Export menu: placeholder items are labelled "(not in v1.0)".

## V1-25 Version and About
- [ ] Help > About shows "Version 1.0.0" and the project-vs-media sentence; the dialog fits on screen.
- [ ] Changing `<Version>` in `Directory.Build.props` and rebuilding changes About.

## Regression sweep
- [ ] V1-06 reorder arrows still work on all three pages, and exports follow the order.
- [ ] Status pill filters, search, link/unlink, Save, Save As and reopen all still work.
- [ ] Check the status bar and the app log (`%APPDATA%/Shotlink`) for unexpected errors during the above.

## Not covered tonight (still open)
V1-08, V1-09 (need scope decisions), V1-20 to V1-22 (your validation), V1-23, V1-24 (distribution and upgrade test).
