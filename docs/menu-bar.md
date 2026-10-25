# Menu Bar, Toolbar & Command Architecture

> Status: Phase 6 menu and toolbar implementation is complete; Phase 7 startup behavior remains.
> See `running-context.md` for a live working note and doc index.
> Related: `implementation.md` (phases, file list), `decisions.md` (open choices).

---

## 1. Implementation Approach (Avalonia idioms)

- Use the **built-in `Menu`** control docked at the top of the main window: `<Menu DockPanel.Dock="Top">`. This is the idiomatic, first-party pattern (no third-party lib).
- Bind every menu command to a **`[RelayCommand]`** on a shared view model (not to `Click` handlers), so menu items and toolbar buttons share one behavior.
- Use `MenuItem.InputGesture` with the Fluent theme's `PlatformKeyGestureConverter` for cross-platform shortcuts; use the `_` prefix for the accelerator (Alt+letter).
- Use `Separator` for grouping. Use `ToggleType="CheckBox"` for show/hide toggles (View menu).
- **Compiled bindings are on** (`AvaloniaUseCompiledBindingsByDefault=true`). Every bound `x:DataType` must be correct or the build fails. This is the single biggest build risk.
- Menu enable/disable reflects view-model state via `CommandCanExecute` (bind `IsEnabled` to a view-model flag or use `[RelayCommand(CanExecute = ...)]`).

---

## 2. Proposed Menu Tree

Legend: `⌘`/`Ctrl` shown as shortcuts; `[ ]` = enabled condition; `Toggle` = checkbox.

### File
- **New Project** — `Ctrl+N` — enabled: always (safe; creates unsaved project)
- **Open Project…** — `Ctrl+O` — enabled: always; opens a file picker filtered to `.shotlink` files
- **Open Recent** (submenu) — enabled: always; one item per recent project, enabled when its file is valid
- —
- **Save** — `Ctrl+S` — enabled: when a project is open and dirty
- **Save Project As…** — `Ctrl+Shift+S` — enabled: when a project is open
- —
- **Close Project** — `Ctrl+W` — enabled: when a project is open
- —
- **Exit** — enabled: always (closes app; prompts to save if dirty)

### Edit
- **Delete Shot** — `Del` — enabled: when a shot is selected
- **Unlink Clip** — enabled: when a clip is linked to the selected shot (maps to existing per-clip unlink)
- —
- **Select All** — `Ctrl+A` — enabled: when a list is visible/focused

> Edit menu intentionally omits Copy/Paste/Cut unless a meaningful implementation exists (see §5). Do not add commands with no implementation.

### View
- **Show Media Files** — `Toggle` — enabled: always
- **Show Shots** — `Toggle` — enabled: always
- **Reset Layout** — enabled: when layout customization exists (currently none → **omit** or implement a simple toggle of the two panes)

> Do not invent panels/views the app does not have.

### Help
- **About Shotlink** — enabled: always
- **Version: {version}** — enabled: always (informational)

### 2.4 Startup Behavior

- **Every app startup:** show the launcher once with no project open. The user can choose a recent project, open another project, create a new project, or close the launcher and continue with no project. Never auto-open the last project. After New/Open succeeds, the launcher closes and does not appear again during that app run; use the File menu to switch projects.
- **File → Open Project…** opens a file picker limited to `.shotlink` files.
- **File → Open Recent** is a dropdown submenu containing one item per recent project; selecting an item opens that project.
- A project is required before scanning (D11=A); Scan is disabled / prompts "open a project first" otherwise.

---

## 3. Help Menu — URL Verification Required

- Do **not** claim documentation exists without verification.
- Verified resources that may be suitable:
  - Avalonia docs: https://docs.avaloniaui.net/
  - .NET docs: https://dotnet.microsoft.com/
- D9 is settled: include About and Version only. Do not add a Documentation link.

---

## 4. Recommended Toolbar Layout

A compact toolbar directly below the menu bar, containing only high-frequency commands. Each button binds to the **same** command as its menu counterpart.

| Order | Button | Command | Shortcut | Notes |
| --- | --- | --- | --- | --- |
| 1 | New | `NewProjectCommand` | `Ctrl+N` | icon + tooltip |
| 2 | Open | `OpenProjectCommand` | `Ctrl+O` | icon + tooltip |
| 3 | Save | `SaveCommand` | `Ctrl+S` | enabled only when dirty |
| — | Separator | | | |
| 4 | Add Shot | `AddShotCommand` | — | maps to existing Add Shot |
| 5 | Link Clip | `LinkClipCommand` | — | maps to existing Link Clip (enabled via `CanLinkClip`) |
| — | Separator | | | |
| 6 | Scan | `ScanCommand` | — | maps to existing scan |

Rules:
- **No redundant buttons.** Only the highest-frequency actions.
- Menu + toolbar button for the same action → **same command** (share implementation).
- Toolbar buttons: icons + `ToolTip.Tip` + keyboard shortcut hints + `IsEnabled` bound to the same state as the menu item.
- Keep the existing per-pane toolbars (media folder path + Browse + Scan, and Add/Edit Shot) as-is; do **not** remove them. Consolidate where a toolbar button duplicates them.

---

## 5. Undo/Redo & Edit Commands — Recommendation

- **Undo/Redo:** the current architecture has **no undo subsystem**. Adding one is a substantial separate effort. **Recommend omitting Undo/Redo for v1** and marking them as a future enhancement (see `decisions.md`). Do not introduce a partial/placeholder undo.
- **Copy/Paste/Cut:** no clear, meaningful implementation for the current shot/clip model. **Recommend omitting** unless the user defines a concrete use case.
- **Delete/Remove:** meaningful (delete selected shot; unlink selected clip). Include with confirmation.
- **Select All:** meaningful for the visible lists. Include.

> Principle: do not add commands that have no meaningful implementation.

---

## 6. Command Architecture

### 6.1 Where commands live

- **Project commands** (New/Open/Save/SaveAs/Close/Exit/Recent) live on a new `ProjectBarViewModel` (Core, Avalonia-free). `MainWindowViewModel` composes it alongside `ShotListViewModel` and `FolderBrowserViewModel`.
- **Edit/View commands** live on `MainWindowViewModel` (or a small `EditViewModel`/`ViewViewModel` it composes), bound to existing shot/clip operations and pane toggles.
- Existing commands (`LinkClipCommand`, scan, create/edit shot) stay where they are; menu/toolbar bind to them.

### 6.2 Sharing behavior

- One `[RelayCommand]` per action; both the menu `MenuItem` and the toolbar `Button` bind to it. **No duplicate logic.**
- Use `RelayCommand(CanExecute: true)` + `[NotifyCanExecuteChangedFor]` when the enable condition depends on a view-model property (e.g., `IsDirty`, `CanLinkClip`).

### 6.3 Enabled/disabled states

| Command | Enabled when |
| --- | --- |
| Save | project open **and** dirty |
| Save As | project open |
| Close Project | project open |
| New Project | always |
| Open Project | always |
| Open Recent items | item is a valid, readable project |
| Delete Shot | a shot is selected |
| Unlink Clip | a clip is linked to the selected shot |
| Select All | a list is focused |
| Exit | always |

### 6.4 Behavior with no project open

- Menu/toolbar: project commands disabled; **New/Open/Exit** remain enabled.
- UI shows a "no project" state (empty shot list; media scan still available as a pre-project action or gated — see **Decision** in `decisions.md`).

### 6.5 During loading / switching

- Disable project commands; show a loading indicator.
- Keep the previous project loadable until the new one loads (no stranded UI).
- On failure, restore previous state and report the error via `ShowTransientStatus`.

### 6.6 Errors & long-running operations

- Errors → log via `ILogger` + surface via status bar; never crash the dispatcher.
- Scanning (long-running) → already off the UI thread (`Task.Run`); keep that; report via status bar.

---

## 7. What NOT to do

- Do not redesign unrelated screens.
- Do not remove existing actions just because they aren't in a menu.
- Do not invent panels/views/URLs.
- Do not add an undo subsystem without a decision.
