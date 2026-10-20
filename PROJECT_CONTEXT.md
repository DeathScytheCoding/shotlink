# Project Context

> Last updated: 2026-10-20T08:02Z
> Session: Unified transient status bar — **implemented in Core + tests, Desktop build broken**
> Branch: `feature/create-shot-workflow`

## What's In Progress

The three-value shot-status workflow from the previous session is done. The new direction (unified transient status bar) has been **fully implemented in Core, Tests, and Desktop**. All 62 tests pass and the full solution builds clean.

## Current State

- [x] Three-value ShotStatus + MinimumClipsWanted workflow implemented, tests green
- [x] Remove `ShotItemViewModel.LastLinkMessage` + its TextBlock in MainWindow.axaml
- [x] Add event-based funneling to `BaseViewModel`; drop per-child display properties (`ShotListViewModel.StatusMessage`, `FolderBrowserViewModel.ScanStatus`/`ScanError`)
- [x] `MainWindowViewModel`: single observable status property, public `ShowTransientStatus(string)`, subscribe to both children's events
- [x] Desktop: 1s `DispatcherTimer` in MainWindow.axaml.cs auto-clears the status after 10s since last non-empty set
- [x] Rewrite/delete tests asserting on the old per-VM properties — all 62 tests pass
- [x] **Desktop build fixed**: added `using Avalonia.Threading;` and `using System;` to `MainWindow.axaml.cs`; full solution builds with 0 errors / 0 warnings

## Build & Test Results

**Full solution:** `dotnet build Shotlink.slnx` → **SUCCEEDED**, 0 errors / 0 warnings
- `Shotlink.Core` → builds clean, 0 warnings
- `Shotlink.Tests` → builds clean, 0 warnings
- `Shotlink.Desktop` → builds clean (fixed: added `using Avalonia.Threading;` and `using System;`)

**Tests:** `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` → **PASSED, 62/62** (0 failed, 0 skipped)

**Tests:** `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` → **PASSED, 62/62** (0 failed, 0 skipped)

## Recent Decisions

- **One status, bottom-center only.** The element that used to show "Ready" becomes the sole transient status host. It starts empty — nothing persistent anymore.
- **Event-based funneling in Core.** `BaseViewModel` gains `public event Action<string>? StatusChanged` + protected `RaiseStatus(string message)`. Children (`ShotListViewModel`, `FolderBrowserViewModel`) call it on success/errors instead of setting their own display properties; those properties are removed, not kept.
- **Timer lives in Desktop, not Core.** Core must not reference Avalonia, and Avalonia controls/properties are thread-affine — a timer firing `PropertyChanged` off the UI thread throws. So the Desktop layer runs a 1s `DispatcherTimer` that watches the parent's status property; each tick, if ≥10s since the last non-empty set, it clears the message. All reads/writes of the property stay on the UI thread.
- **Reset semantics.** A new message replaces the current one and restarts the 10-second window (timestamp recorded only when the value becomes non-empty, so the clear itself doesn't re-arm).
- **Old code is removed, not left dormant.** Per user direction: tests asserting on `LastLinkMessage`, `ShotListViewModel.StatusMessage`, or `ScanStatus`/`ScanError` are rewritten to assert against the consolidated bottom-center status — or deleted outright when they only covered behavior that no longer exists as a separate unit. Do not leave dead properties "for test compatibility."
- **No DB changes.** This is VM/UI work only; schema, `EnsureCreatedAsync`, and delete+recreate strategy are untouched.

## Landmines

- Core → Avalonia boundary: any `DispatcherTimer` / `Avalonia.Threading` usage belongs in `Shotlink.Desktop`. Keep `BaseViewModel` portable.
- Compiled bindings (`AvaloniaUseCompiledBindingsByDefault=true`): removing the per-pane TextBlocks and LastLinkMessage block must leave no orphaned bindings to deleted properties, or the build fails. Preserve existing `x:DataType` declarations on windows/DataTemplates.
- `FolderBrowserViewModel.HasFiles` is still consumed (XAML + tests) — remove only `ScanStatus`/`ScanError`, keep `HasFiles`.
- Status messages are raised from async VM command handlers that run on the UI thread, so property changes there are safe; the Desktop timer is the only other writer — keep it on the UI thread too.

## Resume Here (for next agent)

1. **Fix 3 missing usings in `src/Shotlink.Desktop/MainWindow.axaml.cs`:**
   - Add `using Avalonia.Threading;` (for `DispatcherTimer`)
   - Add `using System;` (for `DateTime` and `EventArgs`)
   - This is the ONLY thing preventing a clean build. Core and Tests are already complete and green.

2. **Rebuild:** `dotnet build Shotlink.slnx` — should go to 0 errors / 0 warnings.

3. **Run tests (already green, but confirm):** `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` → expected 62/62 pass.

## Environment & Setup Notes

- .NET 10, EF Core 9 (SQLite at `%APPDATA%/Shotlink/shotlink.db`), CommunityToolkit.Mvvm 8.4.2, Avalonia 12.1.3 Fluent theme.
- Build: `dotnet build Shotlink.slnx`; tests: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
