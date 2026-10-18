# Project Context

> Last updated: 2026-10-18T05:05Z
> Session: Shot notes display + "Linked" status (post-wrap-up feature completion)
> Branch: `feature/create-shot-workflow`

## What's In Progress

The shot workflow UX feature is complete. Shot notes now display on shot cards, and shots with linked clips use a `Linked` DB status with no status text shown in the UI. The code is ready to commit.

## Current State

- [x] Added `ShotStatus.Linked` to `src/Shotlink.Core/Entities/ShotStatus.cs`
- [x] `ShotItemViewModel`: added `Notes` property, `HasNotes` derived, `ShowStatus` derived, plus change notifications
- [x] `MainWindow.axaml` DataTemplate: notes TextBlock (wrapped, IsVisible=`HasNotes`) below shot name; status visibility driven by `ShowStatus`; clip count always visible
- [x] `ShotListViewModel.LinkClipToShotAsync`: transitions DB status Missing→Linked on first link, updates VM
- [x] `ShotListViewModel.LoadShotsAsync`: self-heals stale rows (Missing + clips → Linked) with a single SaveChanges
- [x] Tests added to `tests/Shotlink.Tests/ShotItemViewModelTests.cs` (4 tests: notes mapping, HasNotes false cases, ShowStatus only-false-for-Linked, ShowStatus change notification)
- [x] All 41 tests pass

## Recent Decisions

- New enum member instead of removing/repurposing `Missing`: keeps the int-backed column compatible, and "no status shown when Linked" is implemented via a VM flag rather than XAML converters.
- Self-healing normalization at load time chosen over an EF migration — project uses `EnsureCreatedAsync` with no migrations pipeline.
- Status transition happens only on the first link (`if Missing → Linked`); a shot that was Pending/InProgress/etc. is NOT overwritten by linking.

## Landmines

- `ShotListViewModelTests.CreateShotAsync_CreatesNewShotAndUpdatesViewModel` asserts `Status == ShotStatus.Missing` after create — still valid, but future test seeding must remember the default constructor status is Missing, which now auto-flips to Linked on first link or next load.
- The existing test `LinkClipToShotAsync_UpdatesShotViewModel_OnSuccess` does NOT assert status; don't assume it covers the transition.
- `MainWindowViewModelTests.LinkClipCommand_LinksSelectedClipToSelectedShot` seeds a shot with default (Missing) status and links one clip — should still pass.
- `Shotlink.Core.Models.Shot` / `ShotList` are placeholder types; the EF entity is `Shotlink.Core.Entities.Shot`. Don't conflate them in tests.

## Resume Here

None — feature is complete. The branch is ready to commit.

## Environment & Setup Notes

- Build with `dotnet build Shotlink.slnx` from repo root (`e:/Software Projects/shotlink`, Windows 11, cmd.exe).
- DB lives at `%APPDATA%/Shotlink/shotlink.db`; tests use the in-memory/temp `TestDatabase` helper and never touch it.
