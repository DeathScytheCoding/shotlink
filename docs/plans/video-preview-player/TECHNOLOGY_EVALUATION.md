# Technology Evaluation: Video Preview Player

Planning only. All package versions below are verified against the NuGet gallery and the LibVLCSharp
`3.x/NEWS` release notes (retrieved 2026-11-13). This document justifies the fixed technology decisions
and records the compatibility caveats the implementer must respect.

## 1. Package compatibility matrix

| Package | Version | TFM targets | Avalonia dep | Notes |
| --- | --- | --- | --- | --- |
| `LibVLCSharp` | **3.10.1** (or latest 3.10.x) | `net6.0`, `net8.0`, `net9.0`, **`net10.0`**, `netstandard2.0` | — | `net10.0` support landed in 3.9.6; 3.10.x is the current stable line. No dependencies on `net10.0`/`net8.0`/`net9.0`. |
| `LibVLCSharp.Avalonia` | **3.10.2** (or latest 3.10.x) | `netstandard2.0`, **`net8.0`** | `Avalonia >= 11.3.13` | Avalonia **12 compatibility** was added in **3.9.7**. The 3.10.x line therefore supports Avalonia 12. |
| `VideoLAN.LibVLC.Windows` | **3.0.24** (or latest 3.0.x) | native (x64/x86/ARM64) | — | Ships the native LibVCLib DLLs for Windows. ARM64 native loading with x64 fallback requires **>= 3.0.23.1**; 3.0.24 satisfies this. |

### The version-alignment rule (critical)

`LibVLCSharp` and `LibVLCSharp.Avalonia` must be the **same major.minor.patch** because the Avalonia
package wraps the core assembly. Pin them together:

```xml
<PackageReference Include="LibVLCSharp" Version="3.10.1" />
<PackageReference Include="LibVLCSharp.Avalonia" Version="3.10.2" />
```

> **T1 RESOLVED (web-confirmed, 2026-11-13).** The concern was that `LibVLCSharp.Avalonia` dependency
> metadata advertises `Avalonia >= 11.3.13` while Shotlink ships **Avalonia 12.1.3**. Confirmed:
> - `LibVLCSharp.Avalonia` **3.10.2** targets `net10.0`; `LibVLCSharp` **3.10.1** targets `net10.0`.
> - The `3.x/NEWS` changelog records "Avalonia: Add Avalonia 12 compatibility" in **3.9.7** and
>   "Samples: Update Avalonia sample to target Avalonia 12" in **3.10.x**.
> - The `>= 11.3.13` metadata floor is a *lower* bound, so 12.1.3 satisfies it. No conflict expected.
>
> Recommend pinning `LibVLCSharp` 3.10.1 + `LibVLCSharp.Avalonia` 3.10.2 (same major.minor.patch,
> per the alignment rule). Still verify with a real `dotnet build` at Phase 0/1; if a runtime mismatch
> surfaces, fall back to `3.9.7` for both, or pin via `Directory.Packages.props` / `PackageVersion`.

### Why these three packages

- `LibVLCSharp` — the C# binding that calls the native LibVLC engine (playback, decode, filters).
- `LibVLCSharp.Avalonia` — the official Avalonia `VideoView` control (the rendering surface).
- `VideoLAN.LibVLC.Windows` — the native LibVLC runtime for Windows (ships `libvlc.dll` /
  `libvlccore.dll`). This is a **Windows-only** runtime package; it must be conditionalized to
  `net10.0-windows` so it does not leak into cross-platform restore.

## 2. `VideoView` — the official Avalonia view

`LibVLCSharp.Avalonia` ships `VideoView`, the officially supported Avalonia rendering control. It is
the correct choice over community forks (`OrbitVideoControl`, `VlcVideoPlayer.Avalonia`,
`HeBianGu.AvaloniaUI.VlcPlayer`) because:

- it is maintained by VideoLAN alongside `LibVLCSharp`,
- it owns the `MediaPlayer` binding and the native surface lifecycle,
- the LibVLCSharp docs point to it as the canonical Avalonia path.

### `VideoView` usage shape (Desktop layer only)

```xml
<vlc:VideoView x:Name="VideoView"
               VerticalAlignment="Stretch"
               HorizontalAlignment="Stretch" />
```

```csharp
// Desktop layer. VideoView.Player is the MediaPlayer the coordinator owns.
VideoView.Player = _mediaPlayer;
```

The `VideoView` reads its `MediaPlayer` from the `Player` property; setting/clearing that property
starts/stops rendering. The coordinator owns the `MediaPlayer`; the view merely hosts it.

### Airspace trade-off (must be understood, not worked around by layering)

`VideoView` is a **native surface**, not a rendered Avalonia control. On Windows this means an
**airspace limitation**: other Avalonia controls cannot reliably layer *over* the `VideoView` — popups,
menus, tooltips, and dialogs may appear behind it or clip it. This is inherent to the native-surface
model (documented in the LibVLCSharp Avalonia README and the FAQ) and applies equally to Avalonia.

**How the plan avoids the airspace problem:**

- The player window is **standalone** (FR-9), not embedded inside the main window's page content, so
  there is no competing Avalonia control layered over it.
- The playback controls live **inside** the player window, on the same surface the video renders in,
  so they are never layered over the video.
- The window's own close button and caption are native window chrome, not Avalonia controls over the
  video.

**If** future work needs a control over the video (e.g. a settings overlay), the plan is to either
render it as an overlay *inside* the player window's own tree (accepting airspace quirks within one
window) or move it off the video surface — **not** to layer Avalonia controls from the parent window.

## 3. LibVLCSharp lifecycle

LibVLCSharp has a two-tier native resource model:

- `LibVLC` — the shared native engine instance. **Expensive** to create/destroy (loads the native lib,
  initialises decoders). Should be created **once** per application and disposed on shutdown.
- `MediaPlayer` — owns playback. Cheap to create per media. Set a new `Media` to switch clips.
- `Media` — represents one file. Dispose after setting it on a `MediaPlayer` you no longer need.

**Decision:** the coordinator holds **one** `LibVLC` for the app lifetime and **one** reusable
`MediaPlayer`, re-pointing the `Media` on each clip. Closing the window stops playback and disposes the
`MediaPlayer` and current `Media` but **keeps** the `LibVLC` alive (it is cheap to reuse on reopen).
`LibVLC` is disposed on app shutdown.

This directly satisfies NFR-6 (resource safety) and FR-12 (repeated close/reopen without leaks).

### Correctness notes (from LibVLCSharp best practices)

- Create `LibVLC`/`MediaPlayer` on a stable thread and treat the `MediaPlayer` on the UI thread for
  property binding, but perform the `Media` construction and `SetMedia` off the UI thread.
- Set `MediaPlayer.Media` (via a new `Media`) to switch clips; do not construct a new `MediaPlayer`
  per clip.
- Dispose in the reverse order: `Media` → `MediaPlayer` → `LibVLC`, and dispose `LibVLC` last.
- Register no unobserved task continuations; observe every `Task` from async setup so failures surface
  (NFR-5).

## 4. Media-path resolution and missing-file handling

The player must play the **same clip** the user selected on Link, resolved the **same way** the app
already resolves clip paths.

- **Source of truth:** `FolderBrowserViewModel.SelectedFile` (a `FileEntry`) on the Link page — verified
  as the media-files pane's `SelectedItem` binding.
- **Resolver:** `PathResolver.Resolve(FileEntry, string? projectRoot)` returns a `PathResolution` with
  `ResolvedPath` and `Exists`. This is the exact pattern `TransferPaneViewModel` already uses.
- **Validation before play:**
  - If `selectedFile is null` → idle (FR-4).
  - If `selectedFile.IsUnavailable` → play nothing, show message (FR-5).
  - Else `PathResolution.Exists == false` → play nothing, show "file missing" (FR-5).
  - Else resolve to absolute (`PathResolver.ResolveToAbsolute`) and hand the path to the player.
- **Re-scan safety:** re-scanning updates the existing `FileEntry` in place and preserves its Guid; the
  coordinator keys off `SelectedFile` identity, so a re-scanned-but-same clip does not create duplicates.

`ProjectRoot` for resolution comes from `MainWindowViewModel.ProjectRoot` (bound to the active project),
the same value `TransferPaneViewModel` uses.

## 5. Cross-cutting concerns

| Concern | Decision |
| --- | --- |
| **Threading** | Resolution + playback setup run off the UI thread (`Task.Run`), mirroring the existing scan/ffprobe precedent. UI state updates post back on the UI dispatcher. |
| **Error handling** | No-throw UI pattern: log via `ILogger`, set a status/banner message, clear the UI on failure — never throw to the user. App-level last-resort handlers (`Dispatcher.UnhandledException`, etc.) still catch anything that escapes. |
| **Logging** | Uses the existing `ILogger` infrastructure (`AddDebug` + `AddFileLogger`). Every lifecycle transition (open/close/toggle) and every media failure is logged. |
| **No DB writes** | The player only reads media paths; it writes nothing to the database (NFR-4). |
| **Cross-platform** | `VideoLAN.LibVLC.Windows` is Windows-only; the player feature is effectively Windows-only by virtue of the runtime package. Core stays platform-agnostic. |

## 6. Open technology questions

- **T1 (RESOLVED):** See §1 caveat above — `LibVLCSharp.Avalonia` 3.10.2 + `LibVLCSharp` 3.10.1 target
  `net10.0` and reach Avalonia 12 compatibility in 3.9.7; `>= 11.3.13` is a lower bound. Confirmed.
- **T2 (Windows-only now, Linux future):** `VideoLAN.LibVLC.Windows` 3.0.24 covers ARM64→x64 fallback
  (3.0.23.1+), so it loads on all current Windows hardware. For the planned Linux build, LibVLC ships
  for Linux via a platform-native libvlc (no official `VideoLAN.LibVLC.Linux` NuGet — use the distro
  `libvlc`/`libvlc-dev` or bundle it). Gate the coordinator so the Windows package is conditional
  (`<PackageReference ... Condition="$([MSBuild]::IsOsPlatform('Windows'))">`) and the Linux path loads
  the system libvlc; `LibVLCSharp` itself is cross-platform. Do **not** hard-code Windows-only logic
  into Core — keep the platform selection in Desktop.
- **T3 (optional):** If a richer player UI is desired, consider a community wrapper (`Screenbox`-style)
  as a later enhancement — out of scope now; the official `VideoView` + hand-built controls are the
  chosen, lowest-risk path.
