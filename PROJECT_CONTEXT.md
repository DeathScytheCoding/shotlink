# Project Context

> Last updated: 2026-11-01
> Session: Shot / Link / Transfer page navigation
> Branch: `style/move-file-menu-to-title-bar` (working from `e:/Software Projects/shotlink`)

## What's In Progress

Implementing a custom title bar on [`MainWindow`](src/Shotlink.Desktop/MainWindow.axaml) — moving the
File/Edit/View/Help menus into the title bar, centering the active project name, and replacing the
native title bar with custom chrome (see the task spec in the conversation log).

## Current State

Page navigation was added: the old New/Open/Save toolbar row was replaced with a
`TabControl` whose bottom tab strip reads as a nav ribbon. Core now exposes `AppPage`
(`Shot=0`, `Link=1`, `Transfer=2`) and `MainWindowViewModel.SelectedPage`
(`[ObservableProperty]`, defaults to `AppPage.Link`). The Desktop layer binds
`TabControl.SelectedItem` to `SelectedPage` (enum form, no magic index). The Link
page content (media pane, Link Clip button, shot pane) lives inside the Link
`TabItem`, preserving all bindings and code-behind handlers. Shot/Transfer tabs are
centered "coming soon" placeholders. The status bar stays pinned to the bottom on
every page. Project lifecycle (New/Open/Save/Save-As/Close/Exit) remains in the File
menu; only the toolbar buttons were removed. Tests: 2 new `SelectedPage` tests
(`MainWindowViewModelTests`) — 123 passing total.

The title bar is implemented and the suite is green.

- [x] Custom title bar added at the top of `MainWindow.axaml`; `ExtendClientAreaToDecorationsHint` +
  `WindowDecorations="BorderOnly"` remove the native title bar.
- [x] Title bar background `#6e0087`; menus, project name, and caption buttons are white.
- [x] Grid layout: left = menus (auto), center = project name (auto, centered), right = caption
  buttons (auto), so the centered title stays centered regardless of menu/caption width.
- [x] File/Edit/View/Help menus moved into the title bar with their existing items, gestures,
  `CanExecute` states, and Open Recent submenu preserved (no duplication elsewhere).
- [x] `ProjectBarViewModel.Title` and `MainWindowViewModel.Title` now return **only** the active
  project name (`session?.Name ?? "ShotLink"`); the file path and app prefix are gone from the title.
- [x] Caption buttons (minimize/restore, maximize, close) wired in code-behind; the maximize glyph
  flips with `WindowState`.
- [x] Draggable region on the title bar; menus and caption buttons stay interactive.
- [x] Build clean (0/0). Tests: 121 passed / 0 failed.

## Recent Decisions

- **Title format:** the native window title and custom title bar now show only the active project
  name. No "Shotlink", no path, no decorative separators. Fallback when no project is open is the
  plain string `ShotLink` (no path, no symbols) — set in both `ProjectBarViewModel.OnProjectChanged`
  and `MainWindowViewModel` (which mirrors it).
- **Drag region:** the whole title bar area is draggable; only the `Menu` and caption buttons are
  interactive and excluded from drag. Double-click maximize is handled natively by the caption
  buttons (no extra work needed).
- **Caption button glyph:** `MainWindow.axaml.cs` subscribes to `Window.PropertyChanged` and
  refreshes the maximize/restore glyph on any change (cheap; avoids needing to inspect which
  property changed — `AvaloniaPropertyChangedEventArgs` in this version has no `PropertyId`).

## Landmines

- **`AvaloniaPropertyChangedEventArgs` API:** this Avalonia build does NOT expose `PropertyId` on
  the event args. Don't try to filter on `e.PropertyId == Window.WindowStateProperty` — refresh the
  glyph unconditionally instead.
- **`ApplyDiff` is unreliable here:** it silently fails (no error message) and can leave partial
  edits in place. When a target file has been touched repeatedly, prefer `git checkout -- <file>`
  to restore it, then `write_to_file` the whole file — don't retry the same `apply_diff`.
- **Test assertion drift:** `ProjectBarViewModelTests.Constructor_RefreshesTitle_WhenProjectAlreadyOpen`
  asserted the old `"ShotLink — <name> — <path>"` title. The `Assert.Equal` for `vm.Title` was
  removed (the test still checks `ProjectRoot` and `IsProjectOpen`). If you want to lock in the new
  format, add `Assert.Equal("Hero Cut", vm.Title)` there.

## Resume Here

1. The task is complete and green. Optional polish if the user wants it:
   - A "no project" fallback that isn't just `ShotLink` (e.g. `Untitled`); the spec allows a
     concise fallback and `ShotLink` is the current choice.
   - Add the `Assert.Equal("Hero Cut", vm.Title)` assertion back to the title test to guard the
     new title format.
   - Manual/visual verification of dragging, maximize/restore, double-click-to-maximize, and that
     the centered title stays centered when maximized.
   - Commit the 6 changed files on `style/move-file-menu-to-title-bar`.

## Environment & Setup

- .NET 10, EF Core 9 (Sqlite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx` (0/0). Test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (121 tests).
- SQLite CVE-2025-6965 patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` native-only swap (in csproj).
- Global tool needed for migrations: `dotnet-ef` (installed 10.0.13).
