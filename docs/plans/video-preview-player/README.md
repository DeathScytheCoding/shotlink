# Plan: Video Preview Player

**Status:** Planning only — no source, project, XAML, NuGet, or database changes have been made.
**Branch target:** `feature/video-preview-player`
**Scope:** UI-only player window. No database schema, no new entities, no migration.

## What this is

A **Video Preview Player** for Shotlink: a small standalone window that plays the currently selected
clip on the **Link** page using [LibVLCSharp](https://github.com/videolan/libvlcsharp) + the official
[`LibVLCSharp.Avalonia`](https://www.nuget.org/packages/LibVLCSharp.Avalonia) `VideoView`. The window

- is toggled open/close from a **checkable** `Player` option under the **View** menu,
- **follows** the selected clip whenever `FolderBrowserViewModel.SelectedFile` changes on the Link page,
- is **idle** when no clip is selected and handles invalid/missing/inaccessible media gracefully,
- **stops and clears** when the active page is **Shot** or **Transfer** (those pages never initiate playback),
- stays **independent** of the active page — opening/closing or switching pages does not close the window,
  and the window can be dragged, resized, minimized, and closed like any other Shotlink window.

## Why (the core constraint)

Shotlink enforces a hard architectural rule: **`Shotlink.Core` must never reference Avalonia.** The
LibVLCSharp/Avalonia stack is a UI framework, so it lives **only** in `Shotlink.Desktop`. The design
below keeps every LibVLCSharp/Avalonia dependency in the Desktop project and keeps the coordination
logic behind a UI-agnostic interface that Core can implement without knowing anything about the player.

## How it is built (integration approach, one line)

A new Desktop-only `VideoPlayerWindow` hosts a `VideoView`. A Desktop-only `VideoPlayerCoordinator`
owns the `LibVLC`/`MediaPlayer` lifecycle and decides when to play, stop, or clear. Core exposes a
`IActivePlayer` interface (no Avalonia); `MainWindowViewModel` publishes Link-clip changes onto it,
and the Desktop layer wires the interface to the real coordinator/window. The **View > Player** check
binds to a `IsPlayerOpen` boolean on `MainWindowViewModel` and calls a `TogglePlayerCommand`, exactly
mirroring the existing `Show Media Files` / `Show Shots` toggles.

## The eight planning documents

| File | Purpose |
| --- | --- |
| [`REQUIREMENTS.md`](REQUIREMENTS.md) | Functional + non-functional requirements, each with an ID, mapped to a task and a test. |
| [`TECHNOLOGY_EVALUATION.md`](TECHNOLOGY_EVALUATION.md) | Package compatibility for Avalonia 12.1.3 / .NET 10, `VideoView` airspace trade-offs, lifecycle, error handling. |
| [`ARCHITECTURE.md`](ARCHITECTURE.md) | Project/class responsibilities, DI/window wiring, the Core↔Desktop glue, state machine, sequence flows. |
| [`UI_SPECIFICATION.md`](UI_SPECIFICATION.md) | Exact View menu checkmark state + behaviour, `VideoPlayerWindow` layout, controls, `x:DataType`, accessibility. |
| [`IMPLEMENTATION_PLAN.md`](IMPLEMENTATION_PLAN.md) | Ordered, per-file change list across 5 phases, with the concrete code shape. |
| [`TEST_PLAN.md`](TEST_PLAN.md) | Unit + integration + manual test matrix mapping every requirement. |
| [`DECISIONS.md`](DECISIONS.md) | Record of fixed/confirmed decisions, open questions, and trade-offs. |

## How to read this set

Start with **REQUIREMENTS.md** (what), then **ARCHITECTURE.md** (how it fits), then **IMPLEMENTATION_PLAN.md**
(the ordered steps). **TECHNOLOGY_EVALUATION.md** backs every technology choice; **UI_SPECIFICATION.md**
is the visual contract; **TEST_PLAN.md** is the verification matrix; **DECISIONS.md** captures the
reasoning and open questions.

## Constraints carried forward (from AGENTS.md / PROJECT_CONTEXT.md)

- **Planning only.** No application source, project files, XAML, NuGet references, or database files may
  be modified by this plan. This set of documents is the deliverable.
- **Core must not reference Avalonia.** LibVLCSharp/Avalonia and the player window live in `Shotlink.Desktop`.
- **Short-lived `DbContext` per operation** (`await using var context = new ProductionContext(_dbOptions)`).
- **Reuse existing clip model + resolution.** The selected clip is a `FileEntry`; its media path is
  resolved through `PathResolver` exactly as `TransferPaneViewModel` already does. Missing/unavailable
  handling uses `FileEntry.IsMissing(projectRoot)` / `IsUnavailable`.
- **No-throw UI pattern.** View models log and clear the UI on failure rather than throwing to the user.
- **Off-UI-thread work.** Media resolution and playback setup run off the UI thread (existing scan/ffprobe
  precedent uses `Task.Run`; DB uses async EF Core).
- **Don't break existing behaviour.** The Link page, Shot page, Transfer page, menu checkmarks, and
  project lifecycle must all keep working.

## Validation summary

- All 8 documents exist in `docs/plans/video-preview-player/`.
- Requirements ↔ tasks ↔ tests are cross-referenced by ID (see REQUIREMENTS.md §6, TEST_PLAN.md §4).
- Every path is checked against actual code: `FolderBrowserViewModel.SelectedFile` (Link clip source of
  truth), `PathResolver.Resolve` (media path), `MainWindowViewModel.SelectedPage` / `AppPage` (active
  page), `ToggleType="CheckBox"` + `IsChecked` + `Command` (menu check pattern), `App.axaml.cs` (startup
  and separate-Window pattern), `Shotlink.Desktop.csproj` (Avalonia-only project).
- Shot/Transfer never initiate playback (ARCHITECTURE.md §5, IMPLEMENTATION_PLAN.md phase 3).
- LibVLC lifecycle + native runtime deployment addressed (TECHNOLOGY_EVALUATION.md §4–6).
- No source/project/XAML/DB files modified by this plan.
