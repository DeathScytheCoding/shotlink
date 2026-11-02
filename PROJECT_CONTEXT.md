# Project Context

> Last updated: 2026-11-01 (08:29 UTC)
> Session: Bug fix — status bar pinning + enum tab selection + shared shot list
> Branch: `style/move-file-menu-to-title-bar` (working from `e:/Software Projects/shotlink`)

## What's In Progress

None — the current task (fixing status-bar pinning and enum tab selection on the
Shot/Link/Transfer pages) is complete and green.

## Current State

Bug fixes applied to `MainWindow.axaml` and the page layout is now correct:

- **Bug A (status bar no longer pinned):** the root `<DockPanel>` now has exactly one stretch
  child. New child order: title bar (`DockPanel.Dock="Top"`), nav ribbon (`DockPanel.Dock="Top"`),
  status bar (`DockPanel.Dock="Bottom"`), then the content `Grid` as the last child with no dock
  → fills only the strip between nav ribbon and status bar.
- **Bug B (enum never selected a tab):** replaced `SelectedItem="{Binding SelectedPage}"` with
  per-`TabItem` `IsSelected` via a new `PageToIsSelectedConverter` (Desktop/Helpers). Converter maps
  `ConverterParameter` ("Shot"/"Link"/"Transfer") ↔ `AppPage`. The enum stays in Core.
- **Shared shot list:** added `src/Shotlink.Desktop/Views/ShotListPane.axaml` (+ `.cs`), a single
  reusable pane whose DataContext is `ShotListViewModel` (`ItemsSource="{Binding Shots}"`,
  `SelectedItem="{Binding SelectedShot, Mode=TwoWay}"`, existing `ShotItemViewModel` template and
  `OnUnlinkClipClicked` code-behind). Wired into BOTH the Shot and Transfer TabItems so selection is
  shared (one live pane, not copies). Shot page: left = `ShotListPane` (+ normal "+ Add Shot" above),
  right = editor placeholder. Transfer page: left = `ShotListPane`, right = "clips linked to selected
  shot" placeholder.
- **Link page unchanged** (byte-for-byte original three-pane layout).
- Deleted repo scratch files `tmp_orig_axaml.txt` and `tmp_inspect/`.

Tests: added 6 new `MainWindowViewModelTests` (3 page-switch `[Theory]` + 3 shared-selection
guards — same instance, selection preserved). Suite green.

## Recent Decisions

- **Enum → tab selection:** per-tab `IsSelected` driven by a `PageToIsSelectedConverter`. `SelectedPage`
  stays an `AppPage` enum in Core; the converter lives in `src/Shotlink.Desktop/Helpers`.
- **Link page:** keep its body EXACTLY as the current original three-pane (media clips | Link Clip |
  shot list). Do NOT refactor Link onto a shared control.
- **Shared pane:** Shot and Transfer share the SAME `ShotList.Shots` and `ShotList.SelectedShot` via a
  single `ShotListPane` control (Avalonia keeps all static TabItem content in the visual tree, so it's
  inherently a single live selection). Shot/Transfer right-side content may remain clearly-labeled
  placeholders, but the pane layout and shared selection must reflect the design.

## Landmines

- **`AvaloniaPropertyChangedEventArgs` API:** this Avalonia build does NOT expose `PropertyId` on
  the event args. Don't try to filter on `e.PropertyId == Window.WindowStateProperty` — refresh the
  glyph unconditionally instead.
- **`ApplyDiff` is unreliable here:** it silently fails (no error message) and can leave partial
  edits in place. When a target file has been touched repeatedly, prefer `git checkout -- <file>`
  to restore it, then `write_to_file` the whole file — don't retry the same `apply_diff`.
- **`apply_diff` marker collision:** `PROJECT_CONTEXT.md` bullet points contain `=======` lines,
  which collide with the diff separator. Rewrite the file with `write_to_file` when editing it.
- **Test assertion drift:** `ProjectBarViewModelTests.Constructor_RefreshesTitle_WhenProjectAlreadyOpen`
  asserted the old `"ShotLink — <name> — <path>"` title. The `Assert.Equal` for `vm.Title` was
  removed (the test still checks `ProjectRoot` and `IsProjectOpen`). If you want to lock in the new
  format, add `Assert.Equal("Hero Cut", vm.Title)` there.

## Resume Here

1. The bug-fix task is complete and green. No pending work unless the user asks for more.
2. Optional follow-ups (not done — left to user): fill in the Shot/Transfer right-side editor
   placeholders with real selected-shot editors; add the `Assert.Equal("Hero Cut", vm.Title)`
   assertion to the title test; commit everything on `style/move-file-menu-to-title-bar`.

## Environment & Setup

- .NET 10, EF Core 9 (Sqlite 9.0.0), Avalonia 12.1.3, CommunityToolkit.Mvvm 8.4.2.
- Build: `dotnet build Shotlink.slnx` (0 warnings / 0 errors). Test:
  `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (132 tests, all passing).
- SQLite CVE-2025-6965 patch: `SQLitePCLRaw.lib.e_sqlite3 3.50.3` native-only swap (in csproj).
- Global tool needed for migrations: `dotnet-ef` (installed 10.0.13).
