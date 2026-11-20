# Requirements: Video Preview Player

Planning only. Each requirement maps to an implementation task (IMPLEMENTATION_PLAN.md) and at least
one test (TEST_PLAN.md). Requirement IDs are the cross-reference key.

## Functional requirements

| ID | Requirement | Task(s) | Test(s) |
| --- | --- | --- | --- |
| FR-1 | A **checkable** `Player` menu item exists under **View**. Clicking it toggles the player open/close; a checkmark indicates the window is open. | IMP-3.1, IMP-3.2 | T-FR-1 |
| FR-2 | The **checkmark always reflects the actual window state**: opening the window checks it, closing (close button, Escape, or a second toggle) unchecks it. | IMP-3.1, IMP-3.3 | T-FR-2, T-FR-3 |
| FR-3 | On the **Link** page, selecting a clip (`FolderBrowserViewModel.SelectedFile` changes) plays that clip; changing selection replays the new clip. | IMP-1.4, IMP-2.2 | T-FR-4 |
| FR-4 | When **no clip is selected** on the Link page, the player is idle (no media loaded, playback stopped, no error shown). | IMP-2.3 | T-FR-5 |
| FR-5 | Selecting an **invalid / missing / inaccessible** file plays nothing and shows a clear user-facing message (status bar / player banner); it never throws to the UI. | IMP-2.4 | T-FR-6, T-FR-7 |
| FR-6 | On the **Shot** page, the player **stops and clears** playback if open. The Shot page never initiates playback. | IMP-3.4, IMP-3.5 | T-FR-8, T-FR-9 |
| FR-7 | On the **Transfer** page, the player **stops and clears** playback if open. The Transfer page never initiates playback. | IMP-3.4, IMP-3.5 | T-FR-8, T-FR-9 |
| FR-8 | The player window's open/close state is **independent** of the active page: switching Shot↔Link↔Transfer keeps the window open/closed as-is (except FR-6/FR-7 stop+clear), and the menu checkmark stays correct. | IMP-3.4, IMP-3.6 | T-FR-10 |
| FR-9 | The player is a **standalone Avalonia `Window`**, not an embedded panel; it can be moved, resized, minimized, and closed. | IMP-2.1 | T-FR-11 (manual) |
| FR-10 | Playback controls are provided: **Play / Pause / Stop**, a scrubber, and a volume control. | IMP-2.2 | T-FR-12 (manual) |
| FR-11 | Playback works for Shotlink's supported container/codec set (`.mp4/.mov/.mxf/.avi/.mkv/.webm/.m4v`). | IMP-2.2 | T-FR-12 (manual) |
| FR-12 | The player window can be **closed and reopened** (toggle) repeatedly without leaking `LibVLC`/`MediaPlayer` resources. | IMP-2.1, IMP-5.1 | T-FR-13 |

## Non-functional requirements

| ID | Requirement | Task(s) | Test(s) |
| --- | --- | --- | --- |
| NFR-1 | **No LibVLCSharp/Avalonia dependency in `Shotlink.Core`.** All UI-framework types live in `Shotlink.Desktop`. | IMP-1.1, IMP-1.2 | T-NFR-1 (build gate) |
| NFR-2 | **No `DbContext` sharing.** Media resolution uses a short-lived `ProductionContext` per operation. | IMP-2.4 | T-NFR-2 (code review) |
| NFR-3 | **No UI-thread blocking.** Media resolution and playback setup run off the UI thread. | IMP-2.4 | T-NFR-3 (manual / review) |
| NFR-4 | **No new entities/migrations/schema.** No `FileEntry`/`Shot` changes; no DB writes from the player. | IMP-2.x | T-NFR-4 (build/schema check) |
| NFR-5 | **Logging.** Failures and lifecycle transitions are logged via `ILogger`; failures are surfaced to the user, not swallowed. | IMP-2.4 | T-NFR-5 |
| NFR-6 | **Resource safety.** `LibVLC`/`MediaPlayer`/`Media` are disposed on close; no unobserved task exceptions. | IMP-5.1 | T-FR-13 |
| NFR-7 | **Backwards compatible.** Existing Link/Shot/Transfer pages, menu checkmarks, and project lifecycle keep working. | IMP-3.x | T-FR-10, T-NFR-7 |

## Acceptance criteria (definition of done)

- `View > Player` is checkable; the checkmark matches the real window state after every interaction
  (toggle, close button, Escape, page switch).
- Selecting a clip on Link plays it; switching clips replays; deselecting stops.
- Missing/invalid/inaccessible files produce a status message and no crash.
- Switching to Shot or Transfer stops + clears playback; those pages never start playback.
- The window is a normal Avalonia window (move/resize/minimize/close).
- `dotnet build Shotlink.slnx` is clean; new unit tests pass; no warnings introduced.
- `Shotlink.Core` contains zero LibVLCSharp/Avalonia references.
