# Implementation Plan: Video Preview Player

Planning only. Ordered, per-file change list across 5 phases. Each step maps to a task ID used in
REQUIREMENTS.md. Build and test after each phase.

## Prerequisites

- Branch `feature/video-preview-player` checked out with a clean working tree (no uncommitted changes).
- Read the other seven documents in this folder.
- Package versions are set (DECISIONS.md T1 RESOLVED): `LibVLCSharp` 3.10.1, `LibVLCSharp.Avalonia`
  3.10.2, `VideoLAN.LibVLC.Windows` 3.0.24. Pin these; the fallback is `3.9.7` for both LibVLCSharp
  packages if a runtime mismatch appears (unlikely — see T1).

---

## Phase 0 — Packages + solution sanity (IMP-0)

**Goal:** add the LibVLCSharp stack to `Shotlink.Desktop` only and confirm a clean build.

### `src/Shotlink.Desktop/Shotlink.Desktop.csproj`

1. Add three `<PackageReference>` entries (conditionalized to `net10.0-windows` if the project has a
   Windows-only condition, else added directly):
   - `LibVLCSharp` → latest 3.10.x (e.g. `3.10.1`).
   - `LibVLCSharp.Avalonia` → latest 3.10.x (e.g. `3.10.2`), same line as `LibVLCSharp`.
   - `VideoLAN.LibVLC.Windows` → latest 3.0.x (e.g. `3.0.24`), **conditionalized to Windows** so it does
     not leak into cross-platform restore.
2. Ensure `LibVLCSharp.Avalonia` namespace alias will be available (`xmlns:vlc="using:LibVLCSharp.Avalonia"`).

### Build gate

- `dotnet build Shotlink.slnx` — expect **0 warnings introduced**. If Avalonia 12.1.3 conflicts with
  `LibVLCSharp.Avalonia` 3.10.x, fall back to `3.9.7` (DECISIONS.md T1) and rebuild.

---

## Phase 1 — Core glue (IMP-1)

**Goal:** add the UI-agnostic `IActivePlayer` interface and make `MainWindowViewModel` publish clip/page
changes. **No Avalonia, no LibVLCSharp in Core.**

### `src/Shotlink.Core/VideoPreview/IActivePlayer.cs` (NEW)

1. Define `IActivePlayer` + `SelectedClipChangedHandler` (see ARCHITECTURE.md §2). No Avalonia/LibVLCSharp
   using clauses. `ActivePage` exposes the `AppPage` enum value; `SelectedClipChanged` carries
   `FileEntry?` + `string? projectRoot`.

### `src/Shotlink.Core/ViewModels/MainWindowViewModel.cs` (MODIFY)

1. Implement `IActivePlayer`.
2. Raise `SelectedClipChanged` in the existing `OnPanelSelectionChanged` hook (which already fires on
   `ShotList.SelectedShot` / `FolderBrowser.SelectedFile` changes) — pass `FolderBrowser.SelectedFile`
   and `ProjectRoot`.
3. Expose `ActivePage` (return the current `SelectedPage` as the `AppPage` value) for Desktop to detect
   Shot/Transfer.
4. Add `[ObservableProperty] bool _isPlayerOpen = false;` — the single source of truth for the menu
   checkmark (FR-2).
5. Add `[RelayCommand] TogglePlayer()` — flips `IsPlayerOpen` and calls the Desktop handler set by
   `App.axaml.cs` (see IMP-3.2). Keep the Core VM free of any window reference.

### Build gate

- `dotnet build Shotlink.slnx` — Core must still contain **zero** LibVLCSharp/Avalonia references
  (T-NFR-1 build gate).

---

## Phase 2 — Desktop player window + coordinator (IMP-2)

**Goal:** the standalone window, the `VideoView`, the coordinator, and play/stop/clear logic.

### `src/Shotlink.Desktop/Views/VideoPlayerWindow.axaml` (NEW)

1. Standalone `<Window>` per UI_SPECIFICATION.md §2: `Title="Video Player"`, `CanResize=true`,
   `x:DataType="vm:VideoPlayerViewModel"`.
2. Video area hosting `vlc:VideoView x:Name="VideoView"` (stretch).
3. Control bar: Play/Pause/Stop buttons, scrubber `Slider`, time label, clip-name `TextBlock`, volume
   `Slider`, mute button. Empty-state `TextBlock` bound to `HasMedia` inverse.

### `src/Shotlink.Desktop/Views/VideoPlayerWindow.axaml.cs` (NEW)

1. `partial class VideoPlayerWindow : Window`. Set `VideoView.Player` from the coordinator (code-behind
   receives the coordinator or a setter). Wire the window `Closed` event → coordinator.Close().

### `src/Shotlink.Desktop/VideoPlayerViewModel.cs` (NEW, Desktop)

1. `[RelayCommand] Play/Pause/Stop`, `[ObservableProperty] PlaybackPosition, Volume, ClipLabel, HasMedia`.
2. Bound to transport/scrubber/volume controls. Reflects `IsPlaying`/`HasMedia` for control enablement
   and the empty state.

### `src/Shotlink.Desktop/VideoPlayerCoordinator.cs` (NEW, Desktop)

1. Owns `LibVLC` (singleton) + reusable `MediaPlayer`.
2. `Toggle()` — show/hide window, set/clear `IsPlayerOpen`.
3. `OnSelectedClipChanged(FileEntry?, string?)` — if Shot/Transfer active → stop+clear (FR-6/7); else
   resolve + play (FR-3), or idle (FR-4) / message (FR-5).
4. `OnPageChanged(AppPage)` — Shot/Transfer → stop+clear, keep window open (FR-6/7/8).
5. `CreateWindow(owner)` — builds `VideoPlayerWindow`, assigns coordinator, `Show()`.
6. `Close()` — disposes `Media`/`MediaPlayer`, sets `IsPlayerOpen=false`.
7. Logs every transition/failure (NFR-5).

### `src/Shotlink.Desktop/VideoMediaResolver.cs` (NEW, Desktop)

1. Resolves `FileEntry + projectRoot` → `PathResolution` via `PathResolver` + short-lived
   `ProductionContext` (NFR-2). Runs off the UI thread. Returns `null` for deselected (FR-4).

### Build gate

- `dotnet build Shotlink.slnx`.

---

## Phase 3 — Menu wiring + window lifecycle (IMP-3)

**Goal:** the `View > Player` checkmark, the toggle command, and window lifecycle in `App.axaml.cs`.

### `src/Shotlink.Desktop/MainWindow.axaml` (MODIFY)

1. Add to the **View** menu, after the existing `Show Media Files` / `Show Shots` toggles:
   ```xml
   <MenuItem Header="_Player"
             ToggleType="CheckBox"
             IsChecked="{Binding IsPlayerOpen}"
             Command="{Binding TogglePlayerCommand}" />
   ```

### `src/Shotlink.Desktop/App.axaml.cs` (MODIFY)

1. Register `LibVLC` (singleton) and `VideoPlayerCoordinator` (singleton) before building the container.
2. After building `MainWindowViewModel`, assign the Core↔Desktop glue:
   - `var coordinator = Services.GetRequiredService<VideoPlayerCoordinator>();`
   - Register/assign `mainWindowViewModel` as the `IActivePlayer` the coordinator observes.
   - `vm.TogglePlayerHandler = () => coordinator.Toggle();` (Desktop delegate, mirroring
     `CopyToFoldersHandler`).
   - Build the `playerWindow = coordinator.CreateWindow(mainWindow)`.
   - `playerWindow.Closed += (_, _) => coordinator.Close();`
3. Dispose the coordinator (and `LibVLC`) on app shutdown.

### Build gate

- `dotnet build Shotlink.slnx`.

---

## Phase 4 — Tests (IMP-4)

**Goal:** unit + integration tests mapping every requirement (see TEST_PLAN.md).

### `tests/Shotlink.Tests/VideoPlayerCoordinatorTests.cs` (NEW)

- `T-FR-4` clip change → play; `T-FR-5` deselected → idle; `T-FR-6/7` missing/unavailable → message +
  no throw; `T-FR-8/9` Shot/Transfer → stop+clear; `T-FR-10` page switch keeps window open; `T-FR-13`
  close/reopen disposes resources.
- Use a fake `IActivePlayer`, a fake resolver, and a fake window (no native surface) so tests are
  non-visual and fast.

### `tests/Shotlink.Tests/MainWindowViewModelPlayerTests.cs` (NEW)

- `T-FR-1` toggle flips `IsPlayerOpen`; `T-FR-2/3` window-close path updates `IsPlayerOpen`; clip-change
  raises `SelectedClipChanged`.

### `tests/Shotlink.Tests/VideoMediaResolverTests.cs` (NEW)

- `T-FR-5` null/unavailable/missing → correct `PathResolution`; `T-NFR-2` short-lived context.

### Build + test gate

- `dotnet build Shotlink.slnx` (0 warnings).
- `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (expect the new tests pass; existing suite
  unaffected).

---

## Phase 5 — Shutdown safety + docs (IMP-5)

**Goal:** guarantee no resource leaks and update project memory.

### `src/Shotlink.Desktop/App.axaml.cs` (MODIFY, final)

1. Ensure `VideoPlayerCoordinator` (and `LibVLC`) are disposed on app shutdown; verify no unobserved task
   exceptions from playback setup (NFR-6).

### `PROJECT_CONTEXT.md` (optional housekeeping)

1. Add a dated entry: `feature/video-preview-player` adds a standalone LibVLCSharp player window,
   `View > Player` checkable toggle, `VideoPlayerCoordinator` (Desktop), `IActivePlayer` (Core glue).
   Note the `LibVLCSharp.Avalonia` 3.10.x + Avalonia 12.1.3 compatibility confirmation (or the 3.9.7
   fallback).

### Final build + test gate

- `dotnet build Shotlink.slnx` — 0 warnings, Core has zero LibVLCSharp/Avalonia references.
- `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` — all green.

---

## Summary of files touched

| File | Project | Action |
| --- | --- | --- |
| `Shotlink.Desktop.csproj` | Desktop | Add 3 packages (Phase 0) |
| `VideoPreview/IActivePlayer.cs` | Core | New interface (Phase 1) |
| `ViewModels/MainWindowViewModel.cs` | Core | Implement `IActivePlayer`, `IsPlayerOpen`, `TogglePlayerCommand` (Phase 1) |
| `Views/VideoPlayerWindow.axaml` | Desktop | New window (Phase 2) |
| `Views/VideoPlayerWindow.axaml.cs` | Desktop | New code-behind (Phase 2) |
| `VideoPlayerViewModel.cs` | Desktop | New VM (Phase 2) |
| `VideoPlayerCoordinator.cs` | Desktop | New coordinator (Phase 2) |
| `VideoMediaResolver.cs` | Desktop | New resolver (Phase 2) |
| `MainWindow.axaml` | Desktop | Add `View > Player` toggle (Phase 3) |
| `App.axaml.cs` | Desktop | DI + window lifecycle + glue (Phase 3, 5) |
| `VideoPlayerCoordinatorTests.cs` | Tests | New (Phase 4) |
| `MainWindowViewModelPlayerTests.cs` | Tests | New (Phase 4) |
| `VideoMediaResolverTests.cs` | Tests | New (Phase 4) |

**No Core entities, migrations, or DB files change.**
