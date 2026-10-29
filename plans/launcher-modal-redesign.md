# Launcher Modal Redesign — Implementation Plan

**Project:** Shotlink (Avalonia desktop). **Mode:** Architect (plan only — no code changes in this session).
**Goal:** Make the launcher a true dimmed, unclickable modal that is always the first thing shown at startup, shows recent projects, and offers "New Project" / "Open Existing Project" actions. Stop auto-creating `shotlink.db` / the default project.

---

## 1. Current State (as investigated)

- **Startup flow (`App.axaml.cs` `OnFrameworkInitializationCompleted`):**
  - `DatabaseService.InitializeAsync()` runs (line 64) → creates `%APPDATA%/Shotlink/shotlink.db` and seeds a **"Default Project"** shot. This is the "auto-creates a default project + `shotlink.db`" the user objects to.
  - `MainWindow` + `MainWindowViewModel` are built (lines 87–110).
  - `ShowLauncherAsync(mainWindow, vm)` runs (line 116) **before** `desktop.MainWindow = mainWindow` (line 117). So the launcher already appears first.
- **Launcher (`LauncherModal.axaml` / `.cs`):** a `Window` with `CanResize="False"`, `SizeToContent="WidthAndHeight"`, `WindowStartupLocation="CenterOwner"`, shown via `launcher.ShowDialog<LauncherResult>(owner)`. **It is NOT a true modal backdrop** — Avalonia's `ShowDialog` disables the owner but does **not** dim it, so the main window stays fully visible. The reported "isn't showing properly / needs a dimmed unclickable backdrop" is because there is no dimming layer.
- **Launcher content:** header, "Recent Projects" `ListBox` (`RecentList`), "New Project" (`NewProjectBtn`) + "Open Project…" (`OpenProjectBtn`) buttons, error `TextBlock`. Existing layout already matches the desired structure (recent list on top, New/Open below).
- **Launcher result wiring (`App.ShowLauncherAsync`):** `NewProjectHandler → DesktopProjectDialogService.ShowNewProjectDialogAsync`, `OpenProjectHandler → ShowOpenProjectDialogAsync`. On `Create` calls `ProjectService.CreateAsync`, on `Open` calls `OpenAsync`, on `Cancel` shows empty main window.
- **`NewProjectDialog`:** name + browse-location → returns `.shotlink` destination path. **`OpenProjectDialog`:** recent list + Browse (already `.shotlink`-filtered via `ShotlinkFileFilter` = `*.shotlink`). Both already exist and work.
- **`ShotListViewModel`:** when no project is open (`session == null`), `SetProjectSessionAsync` calls `ClearShots()` — production DB shots are never loaded at startup. So removing `DatabaseService.InitializeAsync()` is safe; the production DB is effectively unused.
- **Tests:** `DatabaseServiceTests.InitializeAsync_CreatesSchemaAndSeedsDefaultProject` asserts the default seed (must change). No launcher-modal tests exist.

---

## 2. Key Technical Decision — How to make a *dimmed, unclickable* modal

Avalonia 12.1.3 has **no built-in dimmable backdrop** for windows. `ShowDialog(owner)` makes the owner non-interactive but does **not** dim it. `Show(owner)` is modeless with neither effect. Therefore the dimming must be a **custom layer**.

**Chosen approach — a single full-window overlay window (`LauncherModal`):**

The launcher's root becomes a **full-screen (owner-covering) window** with two layers:

```
Window (full-screen overlay, Manual placement, CanResize=False)
└─ Grid
   ├─ Border   ← the "backdrop": full-window, semi-transparent (#CC101010), IsHitTestVisible=True (captures clicks → main window unclickable; translucent → main window dimmed). Clicking it cancels.
   └─ Grid     ← the centered, opaque launcher card (existing content: header, recent list, New/Open buttons)
```

- **Unclickable:** the translucent `Border` is `IsHitTestVisible=True` and covers the owner; combined with `ShowDialog` (which disables the owner), the main window cannot be clicked/focused.
- **Dimmed:** the `Border` is semi-transparent, so the main window shows through, darker.
- **Sizing/positioning:** the overlay is sized/positioned to cover the owner window. Set `Left/Top/Width/Height` from `owner.Bounds` in an `OnPlatformInitialized(bool up)` override (guard `up == true`); fall back to a sane default if bounds are still zero. `CanResize=False`, `WindowStartupLocation=Manual`. (Full-screen-to-owner is sufficient to satisfy "the main window behind it should be dimmed"; it is also cross-platform and needs no platform-specific monitor APIs.)
- **Cancellation:** clicking the backdrop calls `Close()` (cancel). This also removes the need for the existing "uncloseable launcher" behavior — see §4.

> Alternative considered: a separate full-screen dimmer window behind the card (two windows). Rejected — one overlay window is simpler and easier to test.

---

## 3. Step-by-Step Changes

### 3.1 `src/Shotlink.Desktop/Views/Dialogs/LauncherModal.axaml` — make it a dimmed overlay
- Change root `<Window>`:
  - `WindowStartupLocation="Manual"`
  - `CanResize="False"`
  - Remove `SizeToContent="WidthAndHeight"` (we size to the owner in code-behind).
  - Keep `Title`, add nothing that constrains size.
- Replace the root `<Grid ...>` with a two-layer `Grid`:
  - **First child — backdrop `Border`** covering the window:
    ```xml
    <Border Background="#CC101010" IsHitTestVisible="True" Click="OnBackdropClicked"/>
    ```
  - **Second child — the existing launcher `Grid`** (the header/recent list/New/Open content), centered via `VerticalAlignment="Center"` / `HorizontalAlignment="Center"` (already `VerticalAlignment="Center"`). Keep its `RowDefinitions="Auto,Auto,Auto,*,Auto,Auto"` and all existing children.

### 3.2 `src/Shotlink.Desktop/Views/Dialogs/LauncherModal.axaml.cs` — overlay sizing + backdrop cancel
- Add a `Window _owner` field and a constructor overload `LauncherModal(IRecentProjectStore? recentStore, Window owner)`.
- In an override:
  ```csharp
  protected override void OnPlatformInitialized(bool up)
  {
      base.OnPlatformInitialized(up);
      if (!up || _owner is null) return;
      var b = _owner.Bounds;
      if (b.Width <= 0 || b.Height <= 0) return; // not laid out yet; let default show
      Left = b.Left; Top = b.Top; Width = b.Width; Height = b.Height;
  }
  ```
- Add `OnBackdropClicked` → `Close()` (cancel).
- Keep existing `LoadRecentAsync`, `RefreshState`, `OnNewProjectClicked`, `OnOpenProjectClicked`, selection handling.
- Re-enable the Cancel/backdrop-to-cancel path: the Phase-7 "uncloseable" rule can be relaxed now that a backdrop cancel is desired (`OpenProjectBtn`/`NewProjectBtn` logic unchanged; backdrop provides an explicit exit).

### 3.3 `src/Shotlink.Desktop/App.axaml.cs` — pass owner + remove default-project/DB auto-creation
- **Stop auto-creating `shotlink.db` / default project:** remove the `DatabaseService.InitializeAsync()` call and its try/catch (lines 60–70). Remove the now-dead `CreateDatabaseInitializationErrorWindow` branch + method (the DB can be created lazily on first project create/open, which `ProjectService` already does via `MigrateAsync`).
  - After removal, the `else` branch (create main window + launcher) always runs; simplify the `if (databaseInitializationException ...)` structure.
- **Pass the owner to the launcher:** change `new LauncherModal(Services.GetRequiredService<IRecentProjectStore>())` → `new LauncherModal(Services.GetRequiredService<IRecentProjectStore>(), mainWindow)`.
- Everything else in `ShowLauncherAsync` (`NewProjectHandler`/`OpenProjectHandler`, `ShowDialog<LauncherResult>(owner)`, Create/Open/Cancel handling) stays the same.

### 3.4 Dialogs & wiring — no logic change required
- **`NewProjectDialog`** (create-new): unchanged. "New Project" already launches it.
- **`OpenProjectDialog`** (open existing): unchanged; its Browse button already filters to `*.shotlink` (`ShotlinkFileFilter`). "Open Existing Project" already opens it.
- **`DesktopProjectDialogService` / `IDesktopProjectDialogService`:** unchanged.
- **`LauncherResult` / `App.ShowLauncherAsync`:** unchanged (Create/Open/Cancel semantics stay).
- No Core ViewModel changes are required for the launcher (it owns its own `IRecentProjectStore` and returns a `LauncherResult`).

> The requirement "clicking a recent project opens it" is already satisfied by the existing `OnRecentSelected` → `OnOpenProjectClicked` path (selecting a recent project enables "Open Project…", which opens it). If a direct double-click/open-on-select is desired, that is a minor enhancement to `LauncherModal` (see §5.1).

---

## 4. Startup Flow (after changes)

```mermaid
flowchart TD
  A[App.OnFrameworkInitializationCompleted] --> B[AddShotlinkCore + DesktopProjectDialogService]
  B --> C[Build ServiceProvider]
  C --> D[Create MainWindow + MainWindowViewModel]
  D --> E[WireProjectDialogs + ProjectBar commands + LoadRecentAsync]
  E --> F[ShowLauncherAsync: build LauncherModal(owner)]
  F --> G[ShowDialog<LauncherResult> with dimmed backdrop]
  G --> H{Result?}
  H -->|Create| I[ProjectService.CreateAsync → makes active]
  H -->|Open| J[ProjectService.OpenAsync → makes active]
  H -->|Cancel / backdrop click| K[empty main window, no DB/default project]
  I --> L[desktop.MainWindow = mainWindow]
  J --> L
  K --> L
```

Key point: **no `DatabaseService.InitializeAsync()`** → no `shotlink.db`, no default project. The production DB is created lazily only when a project is created/opened (`ProjectService.CreateAsync`/`OpenAsync` call `MigrateAsync`).

---

## 5. Test Changes

### 5.1 Required
- **`tests/Shotlink.Tests/DatabaseServiceTests.cs`** — `InitializeAsync_CreatesSchemaAndSeedsDefaultProject` asserts the default seed. Since startup no longer seeds the default project, **update/remove** this test to reflect that startup no longer creates/creates-and-seeds the production DB. Keep `GetDatabasePath_ReturnsPathUnderApplicationData_Shotlink` (path helper still exists).
  - Note: `DatabaseService.InitializeAsync` itself can remain as an internal API (used by tests/`TestDatabase` may reference it), but **startup must not call it.** Decide whether to keep the public entrypoint.

### 5.2 Recommended
- **New launcher-modal behavior test** (Core-only or Desktop, per project conventions) verifying:
  - A `LauncherResult.Create(path)` → `ProjectService.CreateAsync` is invoked with the derived name/directory.
  - A `LauncherResult.Open(path)` → `ProjectService.OpenAsync` is invoked with the path.
  - `Cancel` → neither service is invoked (empty main window).
  - These can be written as unit tests against `App.ShowLauncherAsync`'s switch logic if it is refactored into a testable static/`internal` helper, or via an integration-style test. If the switch stays private in `App`, keep it out of unit tests and rely on the existing behavior; the main required change is §5.1.

---

## 6. Verification

- `dotnet build Shotlink.slnx` — clean (0 warnings/errors).
- `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` — all pass (after §5.1).
- Manual: on launch, the main window is **dimmed and unclickable** behind the launcher; the launcher shows recent projects with **New Project** and **Open Existing Project** below the list; `shotlink.db` is **not** created in `%APPDATA%/Shotlink/` until a project is actually created/opened.

---

## 7. Files to Change (summary)

| File | Change |
|------|--------|
| `src/Shotlink.Desktop/Views/Dialogs/LauncherModal.axaml` | Root window → manual placement, no `SizeToContent`; root Grid → full-window translucent backdrop Border + centered existing card. |
| `src/Shotlink.Desktop/Views/Dialogs/LauncherModal.axaml.cs` | Add `Window owner` ctor + `OnPlatformInitialized` sizing to owner; add backdrop-click-to-cancel. |
| `src/Shotlink.Desktop/App.axaml.cs` | Remove `DatabaseService.InitializeAsync()` + error-window branch; pass `mainWindow` as owner to `LauncherModal`. |
| `tests/Shotlink.Tests/DatabaseServiceTests.cs` | Update/remove the default-seed assertion (startup no longer seeds). |
| *(new, optional)* Launcher-modal service-wiring test | Verify Create/Open/Cancel → correct `ProjectService` calls. |

No changes required to: `NewProjectDialog`, `OpenProjectDialog`, `DesktopProjectDialogService`, `IDesktopProjectDialogService`, `LauncherResult`, `ProjectService`, `RecentProjectStore`, `ShotListViewModel`, `MainWindowViewModel`, `ProjectBarViewModel`.
