# Decisions: Video Preview Player

Planning only. Records fixed decisions, confirmed-by-inspection facts, open questions, and trade-offs.

## Branch note

- The task text referenced branch `feature/video-preview-player`. The repository's current branch is
  **`feature/transfer-page`** (confirmed by the user). This plan is branch-agnostic: it targets the
  feature branch the implementer checks out (`feature/video-preview-player` if creating the feature
  branch, or the current `feature/transfer-page`). No branch change is made by this plan.

---

## Fixed decisions (from the task, non-negotiable)

| # | Decision | Rationale |
| --- | --- | --- |
| D-1 | Use **LibVLCSharp + LibVLCSharp.Avalonia + VideoLAN.LibVLC.Windows**. | Official, maintained, cross-platform-capable, matches the "official VideoView" requirement. |
| D-2 | A **standalone Avalonia `Window`**, not an embedded panel. | Avoids the `VideoView` airspace problem (layering Avalonia controls over a native surface) and matches FR-9. |
| D-3 | A **single app-level player coordinator**. | One `LibVLC` + one `MediaPlayer`; centralizes play/stop/clear/open/close state. |
| D-4 | Use **existing MVVM/DI conventions**. | Core VMs, `App.axaml.cs` manual construction + Desktop delegate glue, short-lived `DbContext`. |
| D-5 | Use **existing clip model + file resolution** (`FileEntry`, `PathResolver`). | No new entities; reuse `TransferPaneViewModel`'s resolution pattern. |
| D-6 | **Checkable `Player` menu item** under **View**; checkmark reflects actual window state. | Matches existing `Show Media Files` / `Show Shots` toggles. |
| D-7 | Follows selected clip on **Link**; idle when none; graceful on invalid/missing. | Core behavioural requirement. |
| D-8 | **Shot/Transfer never play** — stop + clear if open; window state independent of page. | Core behavioural requirement. |

## Confirmed decisions (verified by codebase inspection)

| # | Fact | Evidence |
| --- | --- | --- |
| C-1 | Core must not reference Avalonia. | AGENTS.md architecture invariants; `Shotlink.Core` is `net10.0`. |
| C-2 | Link page clip source of truth = `FolderBrowserViewModel.SelectedFile` (`FileEntry`). | `MainWindowViewModel` composes `FolderBrowser`; Link page binds the media pane to it. |
| C-3 | Active page = `MainWindowViewModel.SelectedPage` (`AppPage` enum: Shot=0, Link=1, Transfer=2). | `MainWindowViewModel.cs`. |
| C-4 | Menu checkable pattern = `ToggleType="CheckBox"` + `IsChecked` + `Command`. | `MainWindow.axaml` View menu (`Show Media Files`, `Show Shots`). |
| C-5 | Startup wiring = `App.axaml.cs` `OnFrameworkInitializationCompleted` builds the container, manually builds `MainWindowViewModel`, assigns Desktop handlers, and opens separate windows via `Show`/`ShowDialog`. | `App.axaml.cs:91-147`, `:232-261`. |
| C-6 | Core↔Desktop glue pattern = Core delegates/handlers assigned by Desktop (e.g. `CopyToFoldersHandler`, `ShowAboutHandler`). | `App.axaml.cs:108-137`; `MainWindowViewModel`. |
| C-7 | No-throw UI pattern: view models log + clear UI on failure. | `TransferPaneViewModel` (logs + clears pane). |
| C-8 | Existing tests use `InternalsVisibleTo("Shotlink.Tests")` + helpers `TestDatabase`, `FakeFfprobe`, `TempFolder`. | `Shotlink.Core.csproj`; `tests/Shotlink.Tests/Helpers/`. |
| C-9 | Media resolution should run off the UI thread. | Existing scan uses `Task.Run`; DB uses async EF Core. |

## Open questions (resolve at build/test time)

| ID | Question | Impact if unresolved | Resolution |
| --- | --- | --- | --- |
| T1 | Do `LibVLCSharp.Avalonia` 3.10.x + Avalonia **12.1.3** build cleanly? The NuGet dependency metadata advertises `Avalonia >= 11.3.13`, though the changelog adds Avalonia 12 support in 3.9.7. | A restore/build conflict would block the feature. | **RESOLVED (web-confirmed, 2026-11-13).** `LibVLCSharp.Avalonia` 3.10.2 targets `net10.0` and its source NEWS records "Avalonia: Add Avalonia 12 compatibility" in 3.9.7 and "Samples: Update Avalonia sample to target Avalonia 12" in 3.10.x. `LibVLCSharp` 3.10.1 also targets `net10.0`. The `>= 11.3.13` metadata is a lower bound, not an upper bound, so 12.1.3 satisfies it. Recommend pinning `LibVLCSharp` 3.10.1 + `LibVLCSharp.Avalonia` 3.10.2 (matching major.minor.patch). Still verify with a real build before Phase 0/1; if a runtime mismatch surfaces, fall back to `3.9.7`. |
| T2 | Does `VideoLAN.LibVLC.Windows` 3.0.24 load on user machines (ARM64 vs x64)? | Native load failure at runtime. | 3.0.23.1+ has ARM64→x64 fallback; 3.0.24 satisfies it. Confirm on target hardware. For the **planned Linux build**, LibVLC ships for Linux via a platform-native libvlc (no official `VideoLAN.LibVLC.Linux` NuGet — use distro `libvlc`/`libvlc-dev` or bundle it). Gate the Windows package conditionally and keep platform selection in Desktop, not Core. |
| T3 | Should the coordinator be DI-registered or constructed manually (like `MainWindowViewModel`)? | Consistency with existing startup style. | Prefer DI singleton (mirrors other Core singletons); fall back to manual construction if it complicates the Core↔Desktop glue. Keep the coordinator in Desktop so its LibVLCSharp dependency never enters Core. |
| T4 | How does Desktop obtain `MainWindowViewModel` as `IActivePlayer` — via the injected `IServiceProvider` or a direct assignment? | Clean wiring without a Core dependency on Desktop. | Either works; prefer direct assignment in `App.axaml.cs` after construction (matches `CopyToFoldersHandler` style). |

## Trade-offs

| Choice | Alternative | Why chosen |
| --- | --- | --- |
| Standalone window vs embedded panel | Embed `VideoView` in the Link page | Standalone avoids airspace layering issues and matches FR-9; the small UX cost of a second window is acceptable. |
| `IActivePlayer` interface vs passing the VM directly | Inject `MainWindowViewModel` into the coordinator | Interface keeps Core decoupled and testable (fake `IActivePlayer` in tests); no Core→Desktop reference. |
| Reused `MediaPlayer` vs new `MediaPlayer` per clip | Construct a new `MediaPlayer` each clip | Reusing is cheaper and matches LibVLCSharp best practices; `LibVLC` is app-lifetime. |
| Resolution in Desktop service vs Core | Resolve paths in Core | `PathResolver` + `ProductionContext` already live in Core/Projects; a Desktop resolver keeps the player's DB access near the coordinator and avoids adding Core UI concerns. Either location is acceptable; Desktop is preferred. |

## Risks & mitigations

| Risk | Mitigation |
| --- | --- |
| `VideoView` airspace breaks a popup/tooltip layered over it | Keep controls inside the player window; no Avalonia control layers over the video. |
| `LibVLC`/`MediaPlayer` leak on rapid close/reopen | Dispose `Media`/`MediaPlayer` on close; keep `LibVLC`; dispose `LibVLC` on shutdown. |
| UI-thread blocking during resolution | Run resolution off the UI thread (`Task.Run`); post UI updates on the dispatcher. |
| Breaking existing Link/Shot/Transfer behaviour | Minimal Core changes (one interface + two properties + one command); existing XAML untouched. |
| Avalonia 12 + LibVLCSharp.Avalonia version mismatch (T1) | Pin to 3.9.7 fallback if needed; verify with build. |
