# Current-State Assessment

> Phase: Planning only. No source, config, DB, or tests are modified.
> See `running-context.md` for a live working note and doc index.

---

## 1. Verified Architecture

### 1.1 Solution & stack

| Item | Value | Source |
| --- | --- | --- |
| Solution | `Shotlink.slnx` (no root `.sln`) | repo root |
| `Shotlink.Core` | `net10.0`, UI-independent layer | `src/Shotlink.Core/Shotlink.Core.csproj` |
| `Shotlink.Desktop` | `net10.0-windows`, `WinExe`, Avalonia | `src/Shotlink.Desktop/Shotlink.Desktop.csproj` |
| `Shotlink.Tests` | xUnit + NSubstitute | `tests/Shotlink.Tests/` |
| .NET | 10 | both csproj |
| EF Core | 9 (`Microsoft.EntityFrameworkCore.Sqlite 9.0.0`) | `Shotlink.Core.csproj` |
| MVVM | `CommunityToolkit.Mvvm 8.4.2` | both csproj |
| DI/Logging | `Microsoft.Extensions.* 9.0.0` | `Shotlink.Desktop.csproj` |
| UI | Avalonia 12.1.3, Fluent, Inter, compiled bindings on | `Shotlink.Desktop.csproj` |
| SQLite patch | `SQLitePCLRaw.lib.e_sqlite3 3.50.3` (CVE-2025-6965) | `Shotlink.Core.csproj` |

### 1.2 Database & persistence

- **`DatabaseService`** (`src/Shotlink.Core/Database/DatabaseService.cs`):
  - `GetDatabasePath()` → `%APPDATA%/Shotlink/shotlink.db` via `Environment.SpecialFolder.ApplicationData` (creates dir if missing). **Deterministic and stable across runs.**
  - `CreateDbContextOptions()` → `UseSqlite($"Data Source={dbPath}")`, **no `Pooling=False`**, no `PRAGMA` keywords.
  - `InitializeAsync()` → `context.Database.EnsureCreatedAsync()` + idempotent seed of one "Default Project" `Shot` (status `Missing`) if none exist.
- **`ServiceCollectionExtensions.AddShotlinkCore()`** (`src/Shotlink.Core/DependencyInjection/ServiceCollectionExtensions.cs`):
  - Registers `DbContextOptions<ProductionContext>` as **singleton** (immutable config).
  - Registers `IFileScannerService` as **singleton**.
- **ViewModel pattern**: every VM holds the singleton `DbContextOptions<ProductionContext>` and creates a fresh `await using var context = new ProductionContext(_dbOptions);` per operation. This is the correct short-lived pattern.

### 1.3 Entities (`src/Shotlink.Core/Entities/`)

| Entity | Key | Notes |
| --- | --- | --- |
| `Shot` | Guid `Id` | `Name`, `Notes`, `ShotStatus Status`, `int? MinimumClipsWanted`, `DateTime CreatedAt`, `ICollection<ShotClip> Clips`. ctor sets `Id` + `CreatedAt`. |
| `FileEntry` | Guid `Id` | `FileName`, `FilePath` (normalized absolute), `Duration`, `Width`, `Height`, `Codec`, `FileSize`, `LastModifiedUtc`, `Clips`. |
| `ShotClip` | composite (ShotId, ClipId) | `Order`, `Note`. FK `Shot→ShotClip` **Cascade**; FK `FileEntry→ShotClip` **Restrict**. |
| `ShotStatus` | enum (int-backed) | `Missing=0`, `Incomplete=1`, `Complete=2`. |
| `ShotStatusCalculator.Calculate(clipCount, min)` | — | Single source of truth for status; never assigned manually except seeding. |

`Shot.cs`/`ShotList.cs`/`IShotListService.cs` placeholder types were deleted in a prior phase. `Models` folder is gone.

### 1.4 ViewModels (`src/Shotlink.Core/ViewModels/`)

| VM | Responsibility |
| --- | --- |
| `BaseViewModel : ObservableObject` | `StatusChanged` event, `RaiseStatus`. |
| `MainWindowViewModel` | Composes `ShotListViewModel` + `FolderBrowserViewModel`. Properties: `Title="ShotLink"`, `StatusBarMessage`, `CanLinkClip`, `CanEditShot`. `InitializeAsync()` → `ShotList.LoadShotsAsync()`. `LinkClipAsync` command. |
| `ShotListViewModel` | Owns all DB access for shots. `LoadShotsAsync` (re-entry guard), `LinkClipToShotAsync`, `UnlinkClipFromShotAsync`, `CreateShotAsync`, `UpdateShotAsync`. |
| `ShotItemViewModel` | Wraps a `Shot`; `ShotId`, `Name`, `Status`, `MinimumClipsWanted`, `ClipCount`, `LinkedClips`, `UnlinkClipAsync`. |
| `FolderBrowserViewModel` | `ScanFolderAsync`, `CancelScanAsync`, `ToggleScan`. `_scanCts` with Interlocked ownership; scanner on `Task.Run`. |

**DI wiring** (`App.axaml.cs`): `MainWindowViewModel` constructed with injected `DbContextOptions`, `IFileScannerService`, and loggers.

### 1.5 Desktop / UI

- **`App.axaml.cs`** `OnFrameworkInitializationCompleted()`:
  1. Builds DI + logging (Debug + timestamped FileLogger beside the exe).
  2. `AddShotlinkCore()`.
  3. `DatabaseService.InitializeAsync().GetAwaiter().GetResult()`.
  4. Creates `MainWindow` (or a DB-error window on failure).
  5. Last-resort handlers: `Dispatcher.UnhandledException`, `AppDomain.UnhandledException`, `TaskScheduler.UnobservedTaskException`.
- **`Program.cs`**: standard Avalonia `[STAThread]` + `StartWithClassicDesktopLifetime`.
- **`MainWindow.axaml`**: single `Grid` (`RowDefinitions="*,Auto"`). Left = media files pane (folder path + Browse + Scan button, ScannedFiles `ListBox`). Middle = "Link Clip" button. Right = Shots pane (Add/Edit Shot toolbar, Shots `ListBox` with status badge + per-clip unlink). Bottom = center status bar. **No `<Menu>`, `<MenuBar>`, or `<ToolBar>` currently exists.**
- **`MainWindow.axaml.cs`**: `StartStatusBarAutoClear` (1s `DispatcherTimer`, 10s auto-clear), `OnBrowseFolderClicked` (folder picker), `OnAddShotClicked`, `OnEditShotClicked`, `OnUnlinkClipClicked` (walks visual tree).

### 1.6 FileScannerService (`src/Shotlink.Core/Services/FileScannerService.cs`)

- Recursively scans for `.mp4/.mov/.mxf/.avi/.mkv/.webm/.m4v`; skips reparse points; `FileInfo` metadata; ffprobe JSON for first video stream; 30s/file timeout; per-file failure → null metadata + warning, never aborts scan.
- `SaveAsync`: distinguishes Add vs Update via prefetched `existingIds` set (Guid identity matched by normalized absolute path). Preserves existing Guid. Single `SaveChangesAsync` per scan.

### 1.7 Tests

- `DatabaseServiceTests`: path under `ApplicationData/Shotlink`; `InitializeAsync` creates schema + seeds 1 default (idempotent).
- `TestDatabase` helper: temp-file DB, `Pooling=False`, `EnsureCreated`.
- `MainWindowViewModelTests` calls `vm.InitializeAsync()` — proving it is **test-only** today.

---

## 2. Persistence-Across-Restarts Bug — Diagnosis

### 2.1 What we verified

- **DB path is stable and deterministic**: `%APPDATA%/Shotlink/shotlink.db`, created via `GetDatabasePath()`. Nothing recreates it per run at the path level.
- **Writes commit**: `SaveChangesAsync()` is called in `ShotListViewModel` and `FileScannerService` on their own short-lived contexts. `SaveAsync` in the scanner commits.
- **Seed is idempotent**: only adds one default shot if none exist.
- **No code anywhere calls `EnsureDeleted`, `DeleteDatabase`, `DeleteAllAsync`, `File.Delete` on the DB, or `EnsureCreated` on every run in a way that would wipe data.** (Confirmed by repo-wide search.)
- **`MainWindowViewModel.InitializeAsync()` is NOT called by `App.axaml.cs`** — confirmed: the only callers of `InitializeAsync()` are the tests. `ShotListViewModel` has **no auto-load in its constructor**.

### 2.2 What this means (root-cause candidates)

The data-loss claim has **two distinct failure modes**, and they must not be conflated:

1. **Data-loading gap (most likely UX cause).** The app seeds a default shot but **never loads the shot list at startup** because nothing invokes `ShotList.LoadShotsAsync()`. The user opens the app, sees an empty shot list, and concludes "my data is gone." This is a **startup-load wiring defect**, not storage loss.
2. **True storage loss (possible, needs runtime confirmation).** The DB file could be failing to persist because:
   - `%APPDATA%` is not writable in the user's environment (roaming profile, sandbox, temp profile) → a fresh DB each run.
   - The user previously deleted/replaced the DB file.
   - The user's data lives in a DB that a different code path replaced.

We **cannot** distinguish these two without a runtime check. We must **not** delete/reset the DB to test.

### 2.3 Recommended diagnosis (no destructive steps)

1. Confirm the DB file exists at the known path after a normal run and **persists** across process exits.
2. Add a **regression test**: seed a shot via one `ProductionContext`, dispose it, open a **new** context on the **same file**, and assert the shot is present. This proves cross-run persistence at the storage layer.
3. Wire `MainWindowViewModel.InitializeAsync()` into startup (or otherwise trigger a load) — this addresses the loading gap.
4. If the file genuinely does not persist, investigate the environment (writable `%APPDATA%`, permissions) before changing the storage strategy.

### 2.4 Important caveat

`EnsureCreated()` is appropriate only for a brand-new DB. If the user's existing DB was created before any schema change, `EnsureCreated()` will **not** migrate it (and cannot be combined with migrations later). See `persistence.md` for the safe path.

---

## 3. Existing UI Conventions (for menu/toolbar work)

- **Compiled bindings are on** (`AvaloniaUseCompiledBindingsByDefault=true`) — every bound `x:DataType` must be correct or the build fails. This is the single biggest build risk when adding a menu/toolbar.
- **Commands**: `CommunityToolkit.Mvvm` `[RelayCommand]` source generators. Menu/toolbar buttons should bind to these commands, not to `Click` handlers, so they share behavior.
- **Icons/shortcuts**: `MenuItem.InputGesture` + `PlatformKeyGestureConverter` (used in Fluent theme) for cross-platform shortcuts; `_` prefix for accelerator (Alt+letter).
- **Avalonia `Menu`** is the idiomatic built-in control: `<Menu DockPanel.Dock="Top">` with nested `<MenuItem Header="_File">`, `Command`, `Separator`, submenus, `ToggleType` checkboxes. No third-party lib required.
- **Status reporting**: funnel through `MainWindowViewModel.ShowTransientStatus` / `RaiseStatus`.
- **Dialogs**: modal `ShowDialog<bool>` for `AddShotDialog`/`EditShotDialog`.

---

## 4. Outstanding Investigation Items

- [ ] Confirm at runtime whether the DB file persists across a normal exit (environment check).
- [ ] Confirm which SQLite journal mode the app actually uses (see §5.2).
- [ ] Decide whether to auto-load on startup vs. a project launcher.
