# Project Context

> Last updated: 2026-10-19T12:07Z
> Session: Three-value shot status + minimum-clips workflow — IMPLEMENTED + BUGS FIXED
> Branch: `feature/create-shot-workflow`

## Status: DONE (implementation complete, all tests green)

All 14 planned todos are complete. The full three-value shot-status replacement is implemented, tests were written per the plan, and the solution builds with **0 errors / 0 warnings**. Test suite reports **60 passed / 0 failed**. All four previously-failing tests have been resolved (see "Resolved bugs" below).

## What Was Implemented

1. `ShotStatus` enum: replaced 5 values with **Missing=0, Incomplete=1, Complete=2**. All references updated across codebase.
2. `Shot` entity: added optional `int? MinimumClipsWanted`.
3. New `ShotStatusCalculator` static class in `Shotlink.Core.Entities`: `Calculate(int clipCount, int? minimumClipsWanted)`. Single source of truth for status derivation.
4. `DatabaseService` seed: changed `Pending` → `Missing`.
5. `ShotListViewModel` rework:
   - `LoadShotsAsync`: load-time self-heal — recomputes every shot's status via the calculator and persists any drift in one `SaveChanges()`.
   - `LinkClipToShotAsync`: inserts ShotClip, recomputes + persists status, updates the in-memory view model.
   - `CreateShotAsync(name, notes, minimumClipsWanted)`: validates minimum ≥ 0; new shots always Missing but store the minimum.
   - `UpdateShotAsync(shotId, name, notes, minimumClipsWanted)`: persists fields, recomputes status, updates VM.
   - `UnlinkClipFromShotAsync(shotId, clipId)`: deletes only the ShotClip row (FileEntry preserved), recomputes + persists status, updates VM.
6. `ShotItemViewModel`: removed `ShowStatus`; added `MinimumClipsWanted`, `HasMinimum`, `ObservableCollection<LinkedClip> LinkedClips` (record `LinkedClip(Guid ClipId, string FileName)`), and `[RelayCommand] UnlinkClipAsync(clipId)` delegating to parent.
7. `AddShotDialog`: added optional "minimum clips wanted" field + validation + pass-through.
8. New `EditShotDialog`: pre-filled (Name required, Notes, MinimumClipsWanted); save via `UpdateShotAsync`. Opened from an "Edit Shot" button enabled on selection.
9. `StatusToBadgeBrushConverter` in `Shotlink.Desktop.Helpers.DisplayConverters.cs`; registered in Window.Resources. Badge colors: red (#DC2626) / amber (#D97706) / green (#16A34A).
10. `MainWindow.axaml`: rounded pill badge (CornerRadius 9), "min N" hint, Edit Shot button, linked-clips section with per-clip Unlink buttons.
11. `MainWindowViewModel`: `CanEditShot` property + `OnEditShotClicked` handler opening EditShotDialog for the selected shot.
12. Tests: new `ShotStatusCalculatorTests` (rule matrix); rewrote `ShotItemViewModelTests`; updated `ShotListViewModelTests`.

## Test Status — 60 passed / 0 failed

All tests green. Build: 0 errors, 0 warnings.

### Resolved bugs (all code-wrong, not test-wrong)

**Root cause:** `ShotListViewModel.LinkClipToShotAsync` and `UnlinkClipFromShotAsync` computed the post-operation clip count incorrectly. EF Core's `CountAsync` queries the database, not the change tracker — so a newly-added row wasn't counted before `SaveChangesAsync`, and a removed row may not have been reflected in memory immediately after `Remove()`.

1. **LinkClipToShotAsync** (FIXED):
   - Was: `context.ShotClips.Add(...)` then `CountAsync` → returned existing count only (new row unsaved)
   - Now: queries `existingCount = await context.ShotClips.CountAsync(...)`, adds the row, computes `newCount = existingCount + 1`

2. **UnlinkClipFromShotAsync** (FIXED):
   - Was: `context.ShotClips.Remove(link)` then `shot.Clips.Count` → may not reflect removal with composite keys
   - Now: queries `existingCount = await context.ShotClips.CountAsync(...)`, removes the row, computes `newCount = existingCount - 1`

3. **XAML nested type resolution** (FIXED):
   - Extracted `LinkedClip` record from nested type inside `ShotItemViewModel` to a top-level file: [`src/Shotlink.Core/ViewModels/LinkedClip.cs`](src/Shotlink.Core/ViewModels/LinkedClip.cs)
   - Updated all references in tests and XAML

4. **Per-clip Unlink button command binding** (FIXED):
   - Compiled bindings cannot resolve `UnlinkClipCommand` through the `object`-typed `DataContext` property in a nested DataTemplate
   - Solution: replaced `Command="{Binding DataContext.UnlinkClipCommand, ...}"` with a Click handler [`OnUnlinkClipClicked`](src/Shotlink.Desktop/MainWindow.axaml.cs) that walks up the visual tree to find the enclosing `ShotItemViewModel` and calls `UnlinkClipAsync(clipId)` directly

## Recent Decisions (carried from prior session)

1. **DB strategy: delete + recreate.** Pre-release; no migration/backfill. Delete `%APPDATA%\Shotlink\shotlink.db`, let `EnsureCreatedAsync()` build a fresh schema with the new enum ints and the `MinimumClipsWanted` column.
2. **Enum int mapping.** Missing=0, Incomplete=1, Complete=2. Old Pending/InProgress/Linked removed.
3. **Single source of truth: `ShotStatusCalculator`.** Every status transition funnels through `Calculate(int clipCount, int? minimumClipsWanted)`. Call sites: LinkClipToShotAsync, UnlinkClipFromShotAsync, CreateShotAsync, UpdateShotAsync, LoadShotsAsync self-heal.
4. **`int? MinimumClipsWanted` on Shot.** Nullable; null = "no minimum". Never use 0 as a sentinel (ambiguous).
5. **`ShowStatus` removed** from `ShotItemViewModel`; the badge is always visible now.
6. **Self-heal generalized** to full calculator recompute + single SaveChanges for drifted rows.

## Critical architectural constraints (unchanged)

- ViewModels stay in `Shotlink.Core.ViewModels`; Core must not reference Avalonia. UI deps live in `Shotlink.Desktop`.
- Short-lived context per operation: `await using var context = new ProductionContext(_dbOptions);`. Never share across unrelated/concurrent operations.
- FileEntry identity: stable Guid matched via normalized absolute path (`Path.GetFullPath`); re-scan updates in-place, preserving the Guid.
- `Shot → ShotClip`: Cascade delete. `FileEntry → ShotClip`: Restrict (no cascade) — unlinking deletes only the ShotClip row; the FileEntry is preserved.
- SaveAsync: distinguish existing (update) from new (add); `Update()` on a new row throws a concurrency exception.
- `EnsureCreatedAsync` does NOT alter schema of an existing DB — hence the delete+recreate strategy.
- Compiled bindings enabled (`AvaloniaUseCompiledBindingsByDefault=true`). Display converters in `Shotlink.Desktop.Helpers`; `StatusToBadgeBrushConverter` added here.
- Logging must never throw; keep long-running work off the UI thread (scan uses `Task.Run`, DB uses async EF Core).

## Entity/relationship reference

```
Shot (Guid Id, string Name [Required], string? Notes, ShotStatus Status, DateTime CreatedAt, int? MinimumClipsWanted)
  └── ICollection<ShotClip> Clips  (Cascade delete)

ShotClip (composite key: Guid ShotId + Guid ClipId, int Order, string? Note)

FileEntry (Guid Id, string FileName, string FilePath, ...)
  └── linked to ShotClip via Restrict (no cascade)
```

## Environment & Setup Notes

- Build: `dotnet build Shotlink.slnx` from repo root (`e:/Software Projects/shotlink`, Windows 11, cmd.exe).
- Tests: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (xUnit + NSubstitute; temp-file SQLite via `TestDatabase` helper with Pooling=False).
- DB at `%APPDATA%\Shotlink\shotlink.db` — deleted before next app run; tests never touch it.
- .NET 10, EF Core 9, CommunityToolkit.Mvvm 8.4.2, Avalonia 12.1.3 (Fluent theme, Inter font).
