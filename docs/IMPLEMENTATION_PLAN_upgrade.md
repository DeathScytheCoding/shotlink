# Implementation Plan: Open Recent wiring + project-file Upgrade + Launcher hardening

Date: 2026-10-25
Status: Ready to implement. Three related items, all driven by final user decisions.

## Background

The full plan (Phases 0–7) is implemented. Three issues surfaced and were resolved by the user:

- **GAP-1 (functional):** `File → Open Recent` is dead at runtime. `HasRecentProjects` is never set to
  `true` because [`ProjectBarViewModel.LoadRecentAsync()`](src/Shotlink.Core/ViewModels/ProjectBarViewModel.cs:357)
  has no runtime call site, and [`MainWindowViewModel.LoadRecentAsync()`](src/Shotlink.Core/ViewModels/MainWindowViewModel.cs:276)
  (a passthrough) is likewise never invoked. The submenu is therefore always disabled.
- **CONCERN-2 (functional):** the D14 older-project modal said "Open Anyway / Cancel" with "upgraded in
  place" text. The user wants it to say: *"You are trying to open a project from an older version. If you
  choose to upgrade it, you will not be able to open it in older versions."* with a **Cancel** button and an
  **enabled Upgrade** button. Upgrade must actually migrate the chosen `.shotlink` file in place.
- **CONCERN-3 (UX):** the startup launcher should not be closable at all. It should only show **New
  Project**, **Open Project**, and a recent-projects list, and only disappear once a project is opened.

## Key context (verified in code)

- `OpenAsync` (ProjectService.cs:102) switches the active session and returns `IProjectResult` with
  `IsLegacyStore = true` for legacy stores (no manifest or `FormatVersion < CurrentFormatVersion`).
- `OpenProjectInternal` (ProjectBarViewModel.cs:420) currently shows the legacy modal after a successful
  open; `false` reverts via `RevertToPrevious()`. The project is ALREADY open when the modal is shown.
- `StampManifest` (ProjectExporter.cs:147) runs `ctx.Database.Migrate()`, writes a fresh manifest with
  `FormatVersion = CurrentFormatVersion`, re-points `FileEntry.RelativePathHint` values, and returns `void`.
  This is exactly the in-place upgrade operation (same call `CreateAsync` uses).
- `IProjectResult` (IProjectResult.cs) has `Ok(session, message)`. No new result type is required.
- `LauncherResult` (LauncherResult.cs) has `Cancel=0` (unreachable after removing the button).
- `ShowLegacyProjectWarning` signature is `Func<IProjectResult, Task<bool>>?`. No test references it.
- WireProjectDialogs (MainWindow.axaml.cs:33) wires New/Open/Save-As/legacy-warning handlers.
- `ShowLauncherAsync` (App.axaml.cs:125) handles Create/Open/Cancel; Cancel is a no-op.

## Changes

### 1. GAP-1 — Open Recent wiring

**`src/Shotlink.Desktop/MainWindow.axaml.cs`** — in `WireProjectDialogs`, add the Open Recent handler
(next to the other handler assignments):

```csharp
vm.ProjectBar.OpenRecentProjectHandler = () => dialogService.ShowOpenProjectDialogAsync(this);
```

**`src/Shotlink.Desktop/App.axaml.cs`** — after `mainWindow.WireProjectDialogs(...)` and before
`ShowLauncherAsync`, populate the submenu once:

```csharp
_ = vm.ProjectBar.LoadRecentAsync();
```

(Use fire-and-forget; `LoadRecentAsync` catches and logs its own errors and updates the bound
`HasRecentProjects`/`RecentProjects` on the dispatcher.)

No Core changes required. `OpenRecentProject` command calls `OpenProjectInternal` directly and does not
require the handler; assigning it keeps the handler-wiring pattern uniform.

### 2. Upgrade feature

**Core — `IProjectService` / `ProjectService`:** add

```csharp
Task<IProjectResult> UpgradeAsync();
```

Implementation (`ProjectService.UpgradeAsync`): guard on active project; call
`_exporter.StampManifest(path, projectId, name)` (in-place migration + manifest stamping, current format
version); clear the dirty flag; return `IProjectResult.Ok(_activeProject, "Upgraded project '…'.")`. On
exception return `IProjectResult.Fail(...)`. Do not change the session's ProjectId or path.

Add to the `IProjectService` interface (and update the XML doc).

**`src/Shotlink.Core/ViewModels/ProjectBarViewModel.cs`** — in `OpenProjectInternal`, after the legacy
modal: on `false` revert (existing); on `true` call `_projectService.UpgradeAsync()` and show its message
(project stays open). Keep the existing `IsBusy`/`finally` handling.

**`src/Shotlink.Desktop/Views/Dialogs/OlderProjectWarningModal.axaml`** — rewrite body to the user's text
and replace the "Open Anyway" button with an enabled **Upgrade** button; keep **Cancel**. Keep
`IsDefault` on Upgrade.

**`src/Shotlink.Desktop/Views/Dialogs/OlderProjectWarningModal.axaml.cs`** — wire the Upgrade button to
`Close(true)` and Cancel to `Close(false)`; update the class summary.

### 3. Launcher hardening (CONCERN-3)

**`src/Shotlink.Desktop/Views/Dialogs/LauncherModal.axaml`** — remove the Cancel button (the third button
in the Actions StackPanel, lines 90–95). Keep New Project, Open Project, and the recent-projects list.
Optionally disable the window's system close to honor "not closable" (low priority; not required).

**`src/Shotlink.Desktop/Views/Dialogs/LauncherModal.axaml.cs`** — remove the `OnCancelClicked` handler
and its registration. `LauncherResult.Cancel` remains an (now unreachable) enum value; `ShowLauncherAsync`
Cancel case stays a harmless no-op.

## Testing

- **GAP-1:** add a test asserting `LoadRecentAsync()` sets `HasRecentProjects = true` and populates
  `RecentProjects` (the existing `LoadRecentAsync_PopulatesSubmenu` likely covers the populate behavior;
  add a focused assertion if needed).
- **Upgrade:** add a `ProjectServiceTests` test — create a legacy store (schema + migration history, no
  manifest), open it (legacy flagged), call `UpgradeAsync()`, assert the manifest now exists at
  `CurrentFormatVersion` and `DetectLegacyProject` returns `false`. Add a `ProjectBarViewModelTests` test
  that the Upgrade path calls `UpgradeAsync` when the modal returns `true` and reverts when it returns
  `false`.
- Full suite + `dotnet build` must remain green (no warnings introduced).

## Docs to update

- `docs/current-state.md` — mark Phases 5–7 complete; note the upgrade feature landed.
- `docs/implementation.md` — add a Phase 8 (or note) documenting the Open Recent wiring, the in-place
  upgrade, and the launcher change.
- `docs/decisions.md` — record the D14 upgrade decision (Upgrade now migrates in place).
- `PROJECT_CONTEXT.md` — record the run and mark GAP-1 / CONCERN-2 / CONCERN-3 resolved.

## Order of implementation

1. Core `UpgradeAsync` (interface + implementation).
2. `ProjectBarViewModel.OpenProjectInternal` upgrade wiring.
3. `OlderProjectWarningModal` rewrite (XAML + code-behind).
4. GAP-1 wiring (MainWindow + App).
5. Launcher hardening (XAML + code-behind).
6. Tests.
7. Build + full test suite; update docs.
