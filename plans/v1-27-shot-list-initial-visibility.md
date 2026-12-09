# V1-27 Shot list hides new/imported shots until a filter is toggled

## Symptom
After creating a project and importing a shot list, or adding shots to a new/empty project, the shot list is empty. Enabling a status filter and disabling it again makes the shots appear and stay visible.

## Likely cause (verify first)
The list bound to the UI is `ShotListViewModel.FilteredShots`, populated only by `SearchShots()`. Toggling a filter fires `SearchShots()` via the `CollectionChanged` handler, which is why it "fixes" the list. The load/import/add paths probably update `Shots` without calling `SearchShots()` (or run it before `Shots` is populated, or run it against a stale project). Confirm by reading `LoadShotsAsync`, the CSV import path, and `AddShotAsync`.

## Fix
- Re-run `SearchShots()` at the end of every path that mutates `Shots`: load, CSV import, add, delete, reorder (V1-06), and project open/switch.
- Prefer one private `RefreshFilteredShots()` called from a single place that mutates `Shots` (for example a `Shots.CollectionChanged` handler) over sprinkling calls.
- Empty search and no status selected must show all shots in stored order.

## Tests (`tests/Shotlink.Tests/ShotListViewModelSearchTests.cs`)
1. New project, import CSV, `FilteredShots` has all imported shots without touching a filter.
2. Add a shot to an empty project; it appears.
3. Add a shot to a populated project; it appears at the end.
4. Add a shot while a status filter is active: shown only if it matches.
5. Switching projects replaces `FilteredShots` with the new project's shots.

## Acceptance
Matches V1-27 in the roadmap. Manual check on Windows: repeat the reported steps (new project, import, add shot) and confirm shots show immediately on the Shot, Link, and Transfer pages.
