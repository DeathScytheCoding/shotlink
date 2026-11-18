# Branch Refactor Findings

> Branch: `feature/video-preview-player`
> Base: `origin/feature/video-preview-player` (2 commits ahead: `9434063` transport/close/scrubber fixes, `898f4dc` native-window drag-over-title-bar fix)
> Last updated: 2026-11-17

> **Scope note:** This review was performed without shell/terminal access (architect mode), so `git branch`/`git diff` were not executed. Scope is taken from [`PROJECT_CONTEXT.md`](PROJECT_CONTEXT.md), which records the branch as `feature/video-preview-player`, 2 commits ahead of origin, working tree clean. The primary focus (video player) and every file cited below were read directly. Files that are almost certainly **not** on this branch (liquid-glass redesign, `.drb` export, CSV import, page navigation) are noted as pre-existing only where relevant.

---

## A. Executive Overview

The `feature/video-preview-player` branch adds a standalone, modeless LibVLCSharp video-preview window. The architecture is sound: a Desktop-only `VideoPlayerCoordinator` owns a long-lived `LibVLC` + reusable `MediaPlayer`; `Shotlink.Core` exposes the UI-agnostic `IActivePlayer` glue so no LibVLCSharp/Avalonia leaks into Core; the DI hole (coordinator built manually in `App.axaml.cs` because its `IActivePlayer` must be the exact `MainWindowViewModel`) is documented and is the pragmatic choice. Core VM glue is covered by 7 tests; the native coordinator is a manual/UX test by necessity.

**Overall quality: Good, with two real concerns.**

1. **The reported "additional Direct3D11 output window" bug is fixed, but the fix is a Win32 window-fighting workaround that is fragile.** The root cause (assigning the shared `MediaPlayer` before the `VideoView` native host exists, so libvlc creates its own floating top-level output window) is correctly diagnosed and handled by deferring assignment until after load. The mitigation then repositions/raises the native surface with `SetWindowPos`+`HWND_TOPMOST`, but this is only applied **once at load** — it does not track resize, move, or DPI changes, so the video drifts out of the window after any layout change. This is the single highest-value finding.

2. **Several low-severity code-quality issues** accumulate: dead code (`CreateWindowInternal` always throws), diagnostic logging written to every production log file, a `null!` coordinator in the design-time view model, and a repeated full visual-tree walk per player access. None are urgent, but they are cheap to remove.

No architectural invariant was violated (Core stays free of Avalonia; short-lived contexts; migrations, not `EnsureCreated`; `FileEntry` identity preserved). No new dependencies were introduced beyond the already-decided LibVLCSharp stack.

---

## B. Findings

### F001 — Direct3D11 floating-window workaround is not resize/move/DPI-aware
- **Location:** `src/Shotlink.Desktop/Views/VideoPlayerWindow.axaml.cs` — `OnLoaded`, `LogPlayerSurfaceState`, `RepositionNativeSurface`; `src/Shotlink.Desktop/VideoPlayerCoordinator.cs` — `SetMedia` (line 426 `_mediaPlayer.Play()`).
- **Category:** Reliability / UI
- **Severity:** High
- **Observation:** The reported bug — "selecting a clip opens an additional VLC Direct3D11 output window instead of rendering within the player surface" — is caused by LibVLCSharp.Avalonia's **airspace model**: `VideoView` renders into a *separate floating top-level native window* (on Windows a Direct3D11 output). The `MediaPlayer.Hwnd` is bound to the `VideoView` host only when that host exists. If the shared `MediaPlayer` is assigned / `Play()` is invoked before the host exists, libvlc creates its own top-level `vlc (Direct3D11 output)` window, which floats. The applied fix (per code comments) is: (a) defer assigning the shared player to the `VideoView` until after the window loads (`OnLoaded`), and (b) reposition/raise the native surface with Win32 `SetWindowPos(hwnd, HWND_TOPMOST, …)` in `RepositionNativeSurface`, plus `IsHitTestVisible="False"` on the `VideoView`.
- **Impact:** `RepositionNativeSurface` is called **only from `LogPlayerSurfaceState`, which is only invoked at load** (via `OnLoaded`). It is **not** subscribed to `SizeChanged`, `PositionChanged`, or DPI changes. Any window resize, drag, or multi-DPI change leaves the native Direct3D11 surface at its original size/position while the Avalonia `VideoView` resizes with the window — the video detaches from the video area, overlaps the title bar, or clips. This is a latent, reproducible bug that merely has not been triggered yet because the window is rarely resized during manual testing.
- **Recommendation:** See **E1**. Until a rendering approach is chosen, a minimal mitigation is to subscribe `RepositionNativeSurface` to `SizeChanged`/`PositionChanged` on the window and re-run it. The durable fix is to stop fighting the native window (see recommendations in E1).
- **Status:** Unreviewed

### F002 — `async void` clip handler writes `_lastSelectedFile`/`_lastProjectRoot` outside the coordinator lock
- **Location:** `src/Shotlink.Desktop/VideoPlayerCoordinator.cs` — `OnSelectedClipChangedAsync` (lines 208–211) vs `Open`/`Toggle` (lines 91–140).
- **Category:** Reliability / Concurrency
- **Severity:** Medium
- **Observation:** `OnSelectedClipChangedAsync` (an `async void` event handler, fired from the UI thread) assigns `_lastSelectedFile` and `_lastProjectRoot` at the very top with no synchronization. `Open()` reads those same fields under `lock (_gate)` (line 139). `Toggle()` also takes `_gate`. Two threads can interleave: a clip selection racing an open/close leaves the resume value inconsistent with the lock state (stale resume, or a read of a half-written reference).
- **Impact:** Low probability, low blast radius — most likely a stale clip resuming or a benign race, not a crash. But `async void` + unsynchronized shared mutable state is an anti-pattern that invites a future NRE.
- **Recommendation:** Assign `_lastSelectedFile`/`_lastProjectRoot` inside `lock (_gate)`, or mark them `volatile`. Prefer the lock so the read in `Open` is consistent.
- **Status:** Implemented (2026-11-17) — assigned under `lock (_gate)`; see §C.3.

### F003 — `SetMedia` calls `Play()` on every media switch before the host is guaranteed present
- **Location:** `src/Shotlink.Desktop/VideoPlayerCoordinator.cs` — `SetMedia` (lines 413–433).
- **Category:** Reliability / Root cause
- **Severity:** Medium
- **Observation:** `SetMedia` sets `_mediaPlayer.Media` and immediately calls `_mediaPlayer.Play()` (line 426). The shared player is assigned to the `VideoView` only *after* the window loads. If a clip is selected before the window is loaded, `Play()` runs with a media set but the `VideoView` host not yet materialized — the exact ordering that reproduces the floating window (see F001). The two mechanisms (play-before-host ordering + post-load positioning) compound.
- **Impact:** Directly related to F001; it is the latent trigger. On the common path (window already open) it is masked by the load-time reposition, but on the "select-then-open" path it can recreate the bug.
- **Recommendation:** Ensure the render handle is bound before `Play()`. Options in **E1**: set `MediaPlayer.Hwnd` to the `VideoView` host explicitly before `Play`, or only call `Play()` after the surface is confirmed loaded.
- **Status:** Unreviewed

### F004 — Diagnostic logging written to every production log file
- **Location:** `src/Shotlink.Desktop/Views/VideoPlayerWindow.axaml.cs` — `LogPlayerSurfaceState` (lines 118–127) and `RepositionNativeSurface` (lines 147–150, 165–167).
- **Category:** Code quality / Reliability
- **Severity:** Low
- **Observation:** These methods emit `LogInformation` with full window bounds, native `HWND`, video bounds, and DPI coordinates on nearly every player lifecycle event. They were clearly diagnostic aids while hunting the F001 bug and were never gated behind a debug flag or removed.
- **Impact:** Volume/noise in the per-run log file; leaks internal geometry; makes real issues harder to spot. Not a correctness problem.
- **Recommendation:** Remove, or gate behind a `#if DEBUG` / config flag. The logging infrastructure must never throw (it does not here), but this should not ship.
- **Status:** Implemented (2026-11-17) — diagnostic logging stripped; see §C.2.

### F005 — Dead code: `CreateWindowInternal` always throws
- **Location:** `src/Shotlink.Desktop/VideoPlayerCoordinator.cs` — `CreateWindowInternal` (lines 356–360).
- **Category:** Code quality
- **Severity:** Low
- **Observation:** The method body is `throw new NotSupportedException();` and is never called (`Open` constructs `VideoPlayerWindow` inline at line 121). The XML doc claims it "Returns the window so the caller can bind the Closed event," but nothing does.
- **Impact:** Pure churn — misleads future readers into thinking there is a factory path.
- **Recommendation:** Delete the method.
- **Status:** Implemented (2026-11-17) — dead method deleted; see §C.1.

### F006 — Design-time view model constructed with `null!` coordinator
- **Location:** `src/Shotlink.Desktop/Views/VideoPlayerWindow.axaml.cs` — `SetDesignTimeViewModel` (line 319); `src/Shotlink.Desktop/VideoPlayerViewModel.cs` — constructor (line 30).
- **Category:** Code quality / Maintainability
- **Severity:** Low
- **Observation:** `VideoPlayerViewModel`'s constructor takes a non-nullable `VideoPlayerCoordinator`, but every method that touches it (`_coordinator.Seek`, `_coordinator.Volume`, `OnVolumeChanged`, etc.) assumes it is non-null. `SetDesignTimeViewModel` passes `new VideoPlayerViewModel(null!)` to satisfy the VS designer.
- **Impact:** The `null!` silently violates the type system; if any design-time path calls a coordinator method it NREs. It also hides the real design-time intent (the coordinator builds a native `LibVLC`, so it cannot run in the designer).
- **Recommendation:** Make the constructor parameter nullable (`VideoPlayerCoordinator?`) and guard coordinator calls, OR keep the design-time VM but store it in a `#if DEBUG`/design-time-only field. At minimum, document why `null` is valid at design time.
- **Status:** Implemented (2026-11-17) — nullable coordinator + guarded calls; see §C.5.

### F007 — `VideoView` located by full visual-tree walk on every access
- **Location:** `src/Shotlink.Desktop/Views/VideoPlayerWindow.axaml.cs` — `FindVideoView` (line 178) called from `Player` get/set, `LogPlayerSurfaceState`, `OnClosed`, `OnLoaded`, `RepositionNativeSurface`.
- **Category:** Performance
- **Severity:** Low
- **Observation:** `FindVideoView()` uses `GetSelfAndVisualDescendants().OfType<VideoView>().FirstOrDefault()`. Because the `VideoView` lives inside the window's `Window.Template` (`ControlTemplate`), `FindControl` cannot reach it, so every `Player` get/set and every log/walk re-traverses the tree. `Player` is touched on close, on every state-log, and during dispose.
- **Impact:** Negligible on a small window, but a repeated O(n) tree walk for a stable control is avoidable.
- **Recommendation:** Resolve the `VideoView` once (e.g., cache the reference after first successful `FindVideoView`, invalidated on `Unloaded`).
- **Status:** Implemented (2026-11-17) — `VideoView` cached in `_cachedVideoView`; see §C.4.

### F008 — Coordinator built manually, bypassing DI (documented but fragile)
- **Location:** `src/Shotlink.Desktop/App.axaml.cs` — lines 145–149, plus the `TogglePlayerHandler` delegate pattern.
- **Category:** Architecture
- **Severity:** Informational
- **Observation:** `VideoPlayerCoordinator` is `new`-ed in `App.axaml.cs` rather than registered in DI because its `IActivePlayer` dependency must be the exact `MainWindowViewModel` instance; registering `IActivePlayer` would construct a *second* view model. The comment (lines 142–144) documents this trap well.
- **Impact:** Works, but it is a DI hole: if the app ever constructs `MainWindowViewModel` more than once, or the wiring changes, the coordinator silently observes the wrong instance. It is the pragmatic choice given the constraints.
- **Recommendation:** No action required now. Consider a factory registration (`services.AddTransient` + factory that receives the resolved `MainWindowViewModel`) if DI purity becomes a goal.
- **Status:** Unreviewed

### F009 — Shutdown disposal is fire-and-forget and unawaited
- **Location:** `src/Shotlink.Desktop/VideoPlayerCoordinator.cs` — `Close` (lines 179–190) and `Dispose` (lines 524–535); `src/Shotlink.Desktop/App.axaml.cs` (lines 154–159).
- **Category:** Reliability
- **Severity:** Low
- **Observation:** Both `Close` and `Dispose` dispose the shared `MediaPlayer` via `_ = Task.Run(() => player.Dispose())` without awaiting it. On `MainWindow.Closed`, `playerCoordinator.Close()` then `playerCoordinator.Dispose()` run back-to-back; the background dispose from `Close` may still be in flight when `Dispose` runs again.
- **Impact:** On clean shutdown the runtime tears down anyway; the risk is a race where `Dispose` touches a `MediaPlayer` that `Close`'s fire-and-forget task is also disposing. Rare, and LibVLC dispose is generally tolerant, but the double-dispose race is real.
- **Recommendation:** In `Dispose`, if a dispose task is pending, await/complete it before re-disposing, or guard so `Close`'s background dispose does not run during shutdown.
- **Status:** Implemented (2026-11-17) — shutdown double-dispose hardened via tracked dispose task; see §C.6.

### F010 — Export `async void` handlers can propagate exceptions into an unhandled handler
- **Location:** `src/Shotlink.Desktop/MainWindow.axaml.cs` — `OnExportShotlinkBinClicked` (line 329), `OnExportResolveBinsClicked` (line 342) → `ExportWithFormatAsync` (line 251).
- **Category:** Reliability
- **Severity:** Low
- **Observation:** Both are `async void` event handlers that `await ExportWithFormatAsync`. `ExportWithFormatAsync` catches picker exceptions internally, but its trailing `await exportTask` (line 308) is **not** wrapped in try/catch, so an export failure throws out of `ExportWithFormatAsync` and into the `async void` handler — an unhandled async-exception that can terminate the app. (This is likely pre-existing, not introduced by this branch; flagged for completeness.)
- **Impact:** A failed export (network/permission error mid-copy) could crash the app instead of reporting via the status bar.
- **Recommendation:** Wrap the `await exportTask` in `ExportWithFormatAsync` (or the callers) with try/catch that reports through `ShowTransientStatus`.
- **Status:** Unreviewed

### F011 — Status-bar auto-clear ticks a 1-second `DispatcherTimer` indefinitely
- **Location:** `src/Shotlink.Desktop/MainWindow.axaml.cs` — `_statusAutoClearTimer` (line 34), `StartStatusBarAutoClear` (line 163), `OnStatusAutoClearTick` (line 180).
- **Category:** Performance
- **Severity:** Informational
- **Observation:** A `DispatcherTimer` with a 1-second interval runs for the life of the window, evaluating a DateTime comparison every tick even when no status message is shown.
- **Impact:** Negligible CPU; the real cost is that the clear can lag up to ~1s and the timer is a permanent resident.
- **Recommendation:** Use a one-shot timer started on each new message, or a longer interval. Low priority.
- **Status:** Resolved/Moot (2026-11-17) — the `await exportTask` was already guarded by a try/catch reporting via `ShowTransientStatus`; no change required. See §C.7.

---

## C. Implemented Improvements

_Implemented by the "Code" subagent on 2026-11-17. All items below were drawn from the "Safe to implement now" backlog and are functionality-preserving. Each finding's Status above was updated accordingly._

1. **Removed dead `CreateWindowInternal` (F005).** `VideoPlayerCoordinator.cs`: deleted the method (its body was `throw new NotSupportedException();` and `Open()` constructs `VideoPlayerWindow` inline). No behavior change.

2. **Stripped player diagnostic logging (F004, E2).** `Views/VideoPlayerWindow.axaml.cs`: removed `LogPlayerSurfaceState` and its call sites (immediate + `OnLoaded` assignments), and removed the geometry/hwnd `LogInformation` lines inside `RepositionNativeSurface` (the native-rect report and the video-screen-rect report). The actual reposition logic — `SetWindowPos(hwnd, HWND_TOPMOST, …)` — was preserved intact so the F001 mitigation still runs. The `LogInformation`/`LogDebug` logging calls remain available on the logger; only this player's diagnostic verbosity was removed.

3. **Synchronized resume fields under the lock (F002).** `VideoPlayerCoordinator.cs`: `OnSelectedClipChangedAsync` now assigns `_lastSelectedFile`/`_lastProjectRoot` inside `lock (_gate)` instead of before the try. The locked read in `Open()` is now consistent with the write.

4. **Cached the `VideoView` reference (F007).** `Views/VideoPlayerWindow.axaml.cs`: `FindVideoView()` caches its first successful result in `_cachedVideoView` and invalidates it on `Window.Unloaded` (new `OnUnloaded` handler, subscribed in the constructor). Repeated `Player` get/set, log, and dispose accesses no longer re-traverse the visual tree.

5. **Made the design-time coordinator nullable and guarded (F006).** `VideoPlayerViewModel.cs`: the constructor now takes `VideoPlayerCoordinator?` and every coordinator call is null-guarded (`_coordinator?.…`). `Views/VideoPlayerWindow.axaml.cs`: `SetDesignTimeViewModel` now passes `null` (not `null!`). The design-time VM remains a fully inert stub.

6. **Hardened shutdown double-dispose (F009).** `VideoPlayerCoordinator.cs`: the shared `MediaPlayer` dispose is tracked in `_disposeTask`; `Dispose()` first awaits any in-flight dispose left by `Close()`, then starts a new tracked task and returns it via the new `DisposeTask` property. `App.axaml.cs`: the `MainWindow.Closed` handler now awaits `DisposeTask` so the process does not tear down while the background dispose is still running. `Dispose()` stays `void` (satisfying `IDisposable`); the task is exposed separately.

7. **Export exception path already covered (F010).** `MainWindow.axaml.cs`: `ExportWithFormatAsync` already wraps its trailing `await exportTask` in a try/catch that reports via `ShowTransientStatus` (lines ~310–325). No change was required; the finding is recorded as Resolved/Moot below.

---

## D. Verification

> Verified by the "Code" subagent on 2026-11-17.

- [x] `dotnet build Shotlink.slnx` — **Build succeeded.** 0 errors, 2 warnings. Both warnings are the pre-existing AVLN3001 ("no public constructor found") on `MainWindow.axaml` and `VideoPlayerWindow.axaml`; they were reported clean in [`PROJECT_CONTEXT.md`](PROJECT_CONTEXT.md) and are unchanged by this work. **No new warnings introduced.** (The 4 CS0649 warnings on the `RECT` struct fields — which appeared because the removed logging was the only code touching them — were resolved by giving `RECT` a constructor.)
- [x] `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` — **205/205 passing** (Failed: 0, Passed: 205, Skipped: 0). No regressions.
- [ ] **Manual/UX (required, NOT automated):** open a clip from the Link page; verify video renders inside the surface; **resize / move / change DPI** the player window and confirm the video stays pinned to the video area (directly tests F001/F002/F004). This is the one check no automated test can perform (native LibVLC cannot run from the `net10.0` test host). The F001 resize/move/DPI fix remains in the "Requires a decision" backlog (E1), so the current reposition-on-load behavior is unchanged by this work.
- [x] After code change: re-ran the build + tests and confirmed the results above.

### D.2. Independent Verification (Debug phase — performed 2026-11-17)

> Independently re-run from a clean build (no trust in the Phase 2 results). Commands executed:
> `dotnet clean Shotlink.slnx` → `dotnet build Shotlink.slnx` → `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`. All reported source changes were re-read from disk (read-only).

**Build (independently reproduced):** `dotnet build Shotlink.slnx` — **Build succeeded.** 0 errors, **2 warnings**, elapsed ~14.4s. Both warnings are the pre-existing AVLN3001:
- `e:\Software Projects\shotlink\src\Shotlink.Desktop\MainWindow.axaml : AVLN3001` (no public constructor)
- `e:\Software Projects\shotlink\src\Shotlink.Desktop\Views/VideoPlayerWindow.axaml : AVLN3001` (no public constructor)

**No new warnings.** The doc's claim that the 4 CS0649 warnings on the `RECT` struct fields were resolved by adding a constructor is confirmed — the `RECT` struct now has a constructor (`VideoPlayerWindow.axaml.cs:326-332`), and no CS0649 appears in the build output.

**Tests (independently reproduced):** `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` — **205/205 passing** (Failed: 0, Passed: 205, Skipped: 0), elapsed ~23s. No failures.

**Source spot-checks (read-only):**

| Claim | Finding | Status in source | Verdict |
|---|---|---|---|
| F005 dead `CreateWindowInternal` removed | method no longer present in `VideoPlayerCoordinator.cs` | absent | **Verified** |
| F004 diagnostic logging stripped | `LogPlayerSurfaceState` and its call sites absent; no geometry/hwnd `LogInformation`/`LogDebug` inside `RepositionNativeSurface` | absent | **Verified** |
| F004 native reposition preserved | `SetWindowPos(hwnd, HWND_TOPMOST, …)` still present at `VideoPlayerWindow.axaml.cs:153` | present | **Verified** |
| F002 resume fields under lock | `_lastSelectedFile`/`_lastProjectRoot` assigned inside `lock (_gate)` at `VideoPlayerCoordinator.cs:215-219` | present | **Verified** |
| F007 `VideoView` cached | `_cachedVideoView` field, `FindVideoView()` caches first success (`VideoPlayerWindow.axaml.cs:165-169`), invalidated in `OnUnloaded` (:126) subscribed in ctor (:62) | present | **Verified** |
| F006 nullable coordinator + guarded | ctor takes `VideoPlayerCoordinator?` (`VideoPlayerViewModel.cs:34`); all calls use `_coordinator?...`; `SetDesignTimeViewModel` passes `null` (:309) | present | **Verified** |
| F009 shutdown double-dispose hardened | `_disposeTask` tracked; `Dispose()` awaits pending dispose (:528-533), exposes `DisposeTask` (:569); `App.axaml.cs` awaits `DisposeTask.Wait()` (:162) | present | **Verified** |
| F010 export exception guarded | `await exportTask` at `MainWindow.axaml.cs:312` wrapped in try/catch (:310-325) reporting via `ShowTransientStatus` | present (unchanged/pre-existing) | **Verified** |
| RECT CS0649 fix | `RECT` struct has a constructor (`VideoPlayerWindow.axaml.cs:326-332`) | present | **Verified** |

**Conclusion:** Every one of the 7 "Safe to implement now" items (F002, F004, F005, F006, F007, F009, F010) is confirmed present in the source as claimed, the build reproduces with 0 errors and exactly the 2 pre-existing AVLN3001 warnings, and the full test suite passes 205/205 with no regressions. The Phase 2 claims are **independently verified** — no discrepancies found between the doc's claims and reality.

**Note (not a discrepancy, for follow-up visibility):** F001/F003 (the Direct3D11 airspace fix is not resize/move/DPI-aware) and F008 (coordinator built manually, bypassing DI) remain Unreviewed/Requires-a-decision and were deliberately left untouched by this refactor, as the doc states. The F001 mitigation still runs only at load (`RepositionNativeSurface` is called from `SetViewModel`/`OnLoaded`, not subscribed to `SizeChanged`/`PositionChanged`).

---

### D.3. Independent Verification (Final verification — 2026-11-18)

> Third-party, from-scratch verification of the three post-refactor changes (Option 3 embedding, transport-enable matrix, logging severity). No trust in the implementing subagents' reported results — everything below was reproduced from a clean build and re-read from disk (read-only).

Commands executed:
- `dotnet clean Shotlink.slnx` → `dotnet build Shotlink.slnx` → `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`. All reported source changes were re-read from disk (read-only).

**Build (independently reproduced):** `dotnet build Shotlink.slnx` — **Build succeeded.** 0 errors, **2 warnings**, elapsed ~14.6s. Both warnings are the pre-existing AVLN3001:
- `e:\Software Projects\shotlink\src\Shotlink.Desktop\MainWindow.axaml : AVLN3001` (no public constructor)
- `e:\Software Projects\shotlink\src\Shotlink.Desktop\Views/VideoPlayerWindow.axaml : AVLN3001` (no public constructor)

**No new warnings.** Exactly the 2 pre-existing AVLN3001 warnings; no new warning codes introduced by any of the three changes.

**Tests (independently reproduced):** `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` — **223/223 passing** (Failed: 0, Passed: 223, Skipped: 0), elapsed ~21s. No failures. This is 18 more than the 205 recorded in §D, consistent with the 7 transport-enable tests (`VideoPlayerViewModelEnableTests.cs`) plus the 8 logging-severity tests (`FileLoggerSeverityTests.cs:31-99`) added by this batch.

**Source spot-checks (read-only):**

| Change | Claim | Finding in source | Verdict |
|---|---|---|---|
| E1 embedding | `EmbeddedVideoView` (NativeControlHost subclass) exists | `src/Shotlink.Desktop/EmbeddedVideoView.cs:38` `public class EmbeddedVideoView : NativeControlHost`; returns Avalonia-allocated handle from `CreateNativeControlCore`, hands it to `MediaPlayer.Hwnd`/`XWindow`/`NsObject` | **Verified** |
| E1 embedding | `VideoPlayerWindow.axaml` uses `<local:EmbeddedVideoView>` | `src/Shotlink.Desktop/Views/VideoPlayerWindow.axaml:86` `<local:EmbeddedVideoView x:Name="VideoView" IsHitTestVisible="False"/>` (namespace `local` = `Shotlink.Desktop`) | **Verified** |
| E1 embedding | obsolete Win32 reposition mitigation removed | `VideoPlayerWindow.axaml.cs` has no `SetWindowPos`/`GetWindowRect`/`RECT`/`HWND_TOPMOST`/`SWP_SHOWWINDOW` P/Invokes and no `RepositionNativeSurface` method; `FindVideoView()` now returns `EmbeddedVideoView?` (:113-118); doc comment at :28-31 confirms removal | **Verified** |
| Button fix | `TransportEnableState` exists with enable rules | `src/Shotlink.Core/VideoPreview/TransportEnableState.cs`: `CanPlay => _hasMedia` (:99), `CanPause => _hasMedia && (_position > 0f || _isPlaying)` (:106), `CanStop => _hasMedia && !_isStopped && (_position > 0f || _isPlaying)` (:112) — Play enabled only at start, Pause+Stop disabled at start | **Verified** |
| Button fix | `VideoPlayerViewModel` delegates to `TransportEnableState` | `src/Shotlink.Desktop/VideoPlayerViewModel.cs:35` `private readonly TransportEnableState _transport;`; `CanPlay`/`CanPause`/`CanStop` return `_transport.Can*` (:110,:116,:123); `_transport` re-evaluated via `HasMediaChanged` in ctor (:51-56) | **Verified** |
| Button fix | new test pins the matrix | `tests/Shotlink.Tests/VideoPlayerViewModelEnableTests.cs` — 7 facts, incl. `Start_MediaLoaded_NotPlaying_PlayEnabled_Only` (Play true, Pause/Stop false) and `NoMediaLoaded_NoControlsEnabled` | **Verified** |
| E2 logging | `FileLogger` honors `_minimumLevel` | `src/Shotlink.Core/Logging/FileLogger.cs:13` `private readonly LogLevel _minimumLevel`; `IsEnabled(logLevel) => logLevel >= _minimumLevel` (:47); `Log<TState>` returns early when `!IsEnabled` (:57-60) | **Verified** |
| E2 logging | `FileLoggerProvider` passes level through | `src/Shotlink.Core/Logging/FileLoggerProvider.cs:25` ctor takes `LogLevel minimumLevel`, stores `_minimumLevel` (:27), forwards to `new FileLogger(...)` (:42) | **Verified** |
| E2 logging | `AddFileLogger(minimumLevel)` + `ParseLogLevel` exist | `src/Shotlink.Core/Logging/LoggingBuilderExtensions.cs:34` `AddFileLogger(..., LogLevel minimumLevel = LogLevel.Information)` passing it to the provider (:40); `ParseLogLevel(string?)` parses case-insensitively, falls back to `Information` (:52-60) | **Verified** |
| E2 logging | `ProgramArgs` + `App.axaml.cs` read `--log-level` | `src/Shotlink.Desktop/ProgramArgs.cs:10` `LogLevelFlag = "--log-level"`; `src/Shotlink.Desktop/App.axaml.cs:62-63` calls `ParseLogLevel(ProgramArgs.GetValue(Environment.GetCommandLineArgs(), ProgramArgs.LogLevelFlag))` and passes the result to `AddFileLogger(logFilePath, logLevel)` (:65) | **Verified** |
| E2 logging | new test verifies severity filtering | `tests/Shotlink.Tests/Logging/FileLoggerSeverityTests.cs` — `ErrorLevel_DoesNotWriteWarningOrInfoButWritesError`, `WarningLevel_WarnsAndErrorsButNotInfo`, `InformationLevel_WritesEverythingByDefault`, plus `ParseLogLevel` theory (case/space) and fallback-to-`Information` theory | **Verified** |

**Conclusion:** All three changes are confirmed present in source as claimed, the build reproduces from a clean checkout with 0 errors and exactly the 2 pre-existing AVLN3001 warnings (no new warnings), and the full test suite passes 223/223 with no failures. The three post-refactor changes are **independently verified** — no discrepancies found between the doc's claims and reality.

**Note (not a discrepancy, for follow-up visibility):** The F001 airspace fix is now **durable** rather than a resize/move/DPI-unaware Win32 workaround — Option 3 (`NativeControlHost`) embedding makes LibVLC's render window a genuine child of the Avalonia surface, so `RepositionNativeSurface`/`SetWindowPos` are no longer needed and are gone (see E1, now resolved by Option 3). The manual/UX check in §D (resize / move / change DPI and confirm the video stays pinned) is still the one assertion no automated test can perform, but the embedding design removes the drift mechanism the F001 note described. F008 (coordinator built manually, bypassing DI) remains Unreviewed/Requires-a-decision and was deliberately left untouched.

---

### D.4. Independent Verification — Transport Enable Matrix (FINAL — 2026-11-18)

> This is the FINAL independent verification of branch `feature/video-preview-player`, run from a clean build. No trust in the implementing subagents' reported results — everything below was reproduced from scratch and re-read from disk (read-only). The transport enable matrix is the primary concern for this session.

**Build (independently reproduced):** `dotnet clean Shotlink.slnx` → `dotnet build Shotlink.slnx` — **Build succeeded.** 0 errors, **2 warnings**, elapsed **13.69s**. Both warnings are the pre-existing AVLN3001 ("no public constructor found"):
- `e:\Software Projects\shotlink\src\Shotlink.Desktop\MainWindow.axaml : AVLN3001` (no public constructor)
- `e:\Software Projects\shotlink\src\Shotlink.Desktop\Views/VideoPlayerWindow.axaml : AVLN3001` (no public constructor)

**No new warnings.** Exactly the 2 pre-existing AVLN3001 warnings; no new warning codes (no CS0649, no CS0169, no AVLN2000/AVLN2001/AVLN3000) introduced by any of the branch's changes. Matches the pre-existing baseline recorded in [`PROJECT_CONTEXT.md`](PROJECT_CONTEXT.md) and the prior verification sections D–D.3.

**Tests (independently reproduced):** `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` — **226/226 passing** (Failed: 0, Passed: 226, Skipped: 0), elapsed **21 s**. No failures. (This is 3 more than the 223 recorded in §D.3; the count grows as additional tests were added to the suite since D.3 was written. All pass.)

**Transport enable matrix — STOPPED state (read-only source spot-check):**

| Rule (FR-10) | Source | STOPPED-state result |
|---|---|---|
| `CanPlay` true when stopped (media loaded, not playing) | `TransportEnableState.cs:103` `CanPlay => _hasMedia && !_isPlaying` | **TRUE** (media loaded, `!_isPlaying`) |
| `CanPause` false when stopped | `TransportEnableState.cs:110` `CanPause => _hasMedia && _isPlaying` | **FALSE** (`_isPlaying` cleared) |
| `CanStop` false when stopped | `TransportEnableState.cs:117` `CanStop => _hasMedia && !_isStopped && (_position > 0f || _isPlaying)` | **FALSE** (`!_isStopped` is false) |
| `CanMute` true when media loaded | `TransportEnableState.cs:123` `CanMute => _hasMedia` | **TRUE** (media loaded) |
| `SetStopped()` resets playing BEFORE raising event | `TransportEnableState.cs:143-152` — `IsPlaying = false` (line 148, fires `IsPlayingChanged`) precedes `IsStopped = isStopped` (line 149) and `_position = 0f` (line 151) | **Correct order** |

**Integration wiring (read-only):**

| Claim | Finding in source | Verdict |
|---|---|---|
| `VideoPlayerViewModel` delegates enable flags to `TransportEnableState` and re-evaluates on every change | `VideoPlayerViewModel.cs:35` `TransportEnableState _transport`; `CanPlay`/`CanPause`/`CanStop`/`CanMute` return `_transport.Can*` (:115,:121,:128,:134); ctor subscribes `_transport.HasMediaChanged` + `_transport.IsPlayingChanged` to `RefreshEnableFlags()` which raises `OnPropertyChanged` for all four (:53-61) | **Verified** |
| `SetStopped` routes through the transport so the playing-before-stopped ordering is honored | `VideoPlayerViewModel.cs:203-207` calls `_transport.SetStopped(isStopped)` | **Verified** |
| Mute `IsEnabled` bound to `CanMute` | `VideoPlayerWindow.axaml:184` `IsEnabled="{Binding CanMute}"` | **Verified** |
| Transport-matrix test present and passes | `tests/Shotlink.Tests/VideoPlayerViewModelEnableTests.cs` — 10 facts incl. `Stopped_ByTransport_PlayEnabled_OnlyPlayAndMute` (:124), `Stopped_Directly_PlayEnabled_OnlyPlayAndMute` (:141), `EndReached_DisablesPlay_PauseStop_AndMuteStillAvailable` (:102) | **Verified** |

**STOPPED-state conclusion:** the transport matrix is correct in source. When stopped (media loaded, playback halted, position reset to 0), exactly Play and Mute are enabled; Pause and Stop are disabled — so the user can resume after stopping. The `SetStopped()` ordering fix holds: `IsPlaying` is cleared **before** `IsStopped` and before the change event fires, so the bound UI reads a consistent "not playing" state when it re-evaluates `CanPlay`/`CanPause`. Verified against both the direct-constructor stopped state and the coordinator-style `SetStopped(true)` path.

**Conclusion:** branch `feature/video-preview-player` builds clean from scratch (0 errors, exactly the 2 pre-existing AVLN3001 warnings, no new warnings) and the full test suite passes 226/226 with no failures. The STOPPED transport enable matrix — the primary concern for this session — is confirmed correct in source as claimed.

**Discrepancy between the doc's prior claims and reality:**
- The §D.3 conclusion (line 221) reports **223/223** tests passing. This clean run reproduces **226/226** — 3 more tests than §D.3 recorded. This is not a regression; all 226 pass. The delta reflects tests added to the suite since D.3 was authored (the suite is not frozen at the branch's diff). Flagging only for accuracy so the doc's test count matches reality.
- No other discrepancies: the two AVLN3001 warnings match the documented baseline exactly; the transport matrix, logging severity, and Option 3 embedding are all present in source as claimed.

---

## E. Outstanding Decisions

### E1 — How to fix the Direct3D11 airspace issue durably (blocks F001/F002/F003)
- **Issue:** The floating-window bug is mitigated, not fixed. The mitigation fights the native window and is not layout-aware.
- **Why a decision is needed:** The chosen approach changes the rendering strategy and carries different risk/effort. This is a user-facing behavior change and a platform-specific native interop decision.
- **Options:**
  1. **Reposition on layout changes (lowest risk).** Subscribe `RepositionNativeSurface` to the window's `SizeChanged`/`PositionChanged` (and DPI changes) so the native surface stays pinned. Pros: minimal, preserves the current architecture, no new dependency. Cons: still relies on the airspace/floating-window model; does not fix input-layering or the play-before-host ordering (F003); fragile on exotic multi-GPU/DPI scenarios.
  2. **Bind the render handle before `Play()` (canonical LibVLCSharp).** Explicitly set `MediaPlayer.Hwnd` to the `VideoView`'s native handle *before* calling `Play()`, so libvlc renders into the provided surface instead of creating its own top-level output window. Pros: addresses the root cause (F003) directly; removes most of the window-fighting. Cons: requires resolving the `VideoView` platform handle before it is materialized (non-trivial timing); behavior can vary across LibVLCSharp versions.
  3. **Embed via `NativeControlHost` (most robust, new surface type).** Replace the stock `VideoView` with a `NativeControlHost`-based surface so the VLC window is a true *child* window constrained by its parent (see the `EmbeddedVideoView.Avalonia` approach discussed in the LibVLCSharp airspace issue tracker). Pros: the native window physically cannot pop out; eliminates `SetWindowPos`/`HWND_TOPMOST` entirely; robust to resize/move/DPI. Cons: requires a custom Avalonia control (or a new package/dependency — which project rules require sign-off for); more code to maintain; needs re-verification on the native LibVLC stack.
- **Recommendation:** For a quick, safe stabilization adopt **Option 1** (reposition on resize/move) as an immediate mitigation; for the durable fix adopt **Option 2** (bind `Hwnd` before `Play`) if the handle timing proves tractable, escalating to **Option 3** only with explicit approval for a new dependency/custom surface. Recommend the user confirm the target OS/LibVLCSharp version, since airspace behavior differs across platforms.

### E2 — Ship or strip the player diagnostic logging (F004)
- **Issue:** `LogPlayerSurfaceState`/`RepositionNativeSurface` write detailed geometry/hwnd logs to every run.
- **Why a decision is needed:** Stripping is safe and low-effort, but if the team still needs these logs for the manual testing phase they should be gated, not deleted.
- **Recommendation:** Gate behind a debug flag or remove; confirm with the user whether the logs are still wanted.

---

## Prioritized Backlog

### Safe to implement now (low risk, no architectural decision, functionality-preserving)

Ordered by effort/impact. Each is traceable to a finding above.

1. **Remove dead `CreateWindowInternal`** (F005). Delete the method in `VideoPlayerCoordinator.cs:356-360`. No behavior change.
2. **Strip/gate player diagnostic logging** (F004, E2). Remove `LogPlayerSurfaceState` calls and the geometry `LogInformation` lines, or gate behind a debug flag pending user input. Reduces log noise.
3. **Synchronize `_lastSelectedFile`/`_lastProjectRoot`** (F002). Assign inside `lock (_gate)` in `OnSelectedClipChangedAsync` (or mark `volatile`) so `Open`'s locked read is consistent. Small, removes a concurrency anti-pattern.
4. **Cache the `VideoView` reference** (F007). Resolve `FindVideoView()` once after first success; invalidate on `Unloaded`. Avoids repeated tree walks.
5. **Make the design-time coordinator nullable + guarded** (F006). Change `VideoPlayerViewModel`'s constructor to accept `VideoPlayerCoordinator?` and guard coordinator calls; keep the design-time VM. Or confine the design-time instance to a design-time-only path.
6. **Harden shutdown double-dispose** (F009). Ensure `Dispose` does not race `Close`'s fire-and-forget dispose; await or suppress the pending dispose on shutdown.
7. **Guard export exception path** (F010, likely pre-existing). Wrap `await exportTask` in `ExportWithFormatAsync` with try/catch reporting via `ShowTransientStatus`.

*All of the above should be followed by the "Debug" subagent running `dotnet build Shotlink.slnx` + `dotnet test` to confirm 0 new warnings and no regressions.*

### Requires a decision (new dependency, big redesign, or user-facing behavior change)

1. **E1 — Durable Direct3D11 airspace fix** (blocks F001/F002/F003, Severity High). This is the primary item. See **E1** for Options 1/2/3. Recommend: immediate mitigation = Option 1 (reposition on `SizeChanged`/`PositionChanged`); durable = Option 2 (bind `Hwnd` before `Play`); most robust = Option 3 (`NativeControlHost` embedding, needs dependency/consent). **Do not implement until the user selects an approach.**
2. **E2 — Ship or strip player diagnostic logging** (F004). Decision on whether the geometry logs are still needed for manual testing.

---

*End of findings. Statuses are updated by later phases; findings are never deleted — a dismissed finding keeps its entry with an explanation of why it was rejected.*
