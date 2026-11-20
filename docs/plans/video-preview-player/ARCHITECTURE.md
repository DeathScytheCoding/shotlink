# Architecture: Video Preview Player

Planning only. Describes where each responsibility lives, how the pieces wire together, and the runtime
state machine. No code is changed by this document.

## 1. Project boundaries (the hard rule)

```
Shotlink.Core (net10.0, NO Avalonia)        Shotlink.Desktop (net10.0-windows, Avalonia)
-----------------------------------        --------------------------------------------
ViewModels/                                Views/VideoPlayerWindow.axaml (+ .cs)
  MainWindowViewModel                        VideoPlayerViewModel (Desktop)
    + IActivePlayer          <---implements---   VideoPlayerCoordinator (Desktop)
    + SelectedPage / AppPage                   VideoPlayerWindow (Avalonia Window)
Entities/  PathResolver/  Projects/           Helpers/ (new converters if needed)
                                            Program.cs / App.axaml.cs (wiring)
```

- **`Shotlink.Core`** knows only about an interface `IActivePlayer` (plain C#) that `MainWindowViewModel`
  publishes Link-clip changes onto. It knows **nothing** about LibVLCSharp, Avalonia, or a window.
- **`Shotlink.Desktop`** owns everything UI-framework-related: the `VideoPlayerWindow`, the coordinator,
  the `VideoView`, and the DI/window wiring.
- **No LibVLCSharp/Avalonia reference is added to `Shotlink.Core`** (NFR-1). The `LibVLCSharp.Avalonia`
  `using` appears only in Desktop.

## 2. The Core↔Desktop glue (`IActivePlayer`)

Core defines a tiny, UI-agnostic interface so the Link page can *push* the current clip without knowing
how it is consumed:

```csharp
// Shotlink.Core — no Avalonia, no LibVLCSharp
namespace Shotlink.Core.VideoPreview;

public interface IActivePlayer
{
    /// <summary>
    /// The active page. Desktop uses this to stop+clear playback on Shot/Transfer (FR-6/FR-7).
    /// </summary>
    object ActivePage { get; }

    /// <summary>
    /// Raised when the selected clip on the Link page changes. Payload is the selected
    /// FileEntry (nullable) plus the active project root, so Desktop can resolve the media path.
    /// </summary>
    event SelectedClipChangedHandler? SelectedClipChanged;
}

public delegate void SelectedClipChangedHandler(FileEntry? selectedFile, string? projectRoot);
```

- `MainWindowViewModel` **implements** `IActivePlayer`. It raises `SelectedClipChanged` whenever
  `FolderBrowser.SelectedFile` changes (the existing `OnPanelSelectionChanged` hook fires on that
  property), passing the `FileEntry?` and `ProjectRoot`.
- It also exposes `ActivePage` (the `AppPage` enum value) so Desktop can detect Shot/Transfer.
- The interface deliberately carries a `FileEntry` + `projectRoot` (not a resolved path): resolution
  stays in Desktop, where `PathResolver` and the DB already live, exactly as `TransferPaneViewModel`
  does.

## 3. The coordinator (Desktop)

`VideoPlayerCoordinator` is a Desktop-only, UI-agnostic orchestrator that owns the LibVLCSharp lifecycle
and the open/close decision logic. It has three collaborators, injected via constructor:

1. **`IActivePlayer`** (the `MainWindowViewModel`, registered/observed by Desktop) — receives clip
   changes and page changes.
2. **`VideoPlayerWindow`** (the Avalonia window + `VideoView`) — the rendering surface.
3. **A media resolver** (Desktop service) — resolves `FileEntry + projectRoot` → absolute path via
   `PathResolver` and a short-lived `ProductionContext` (see §5).

### Responsibilities

- **Play/stop/clear** on clip change (FR-3, FR-4, FR-5).
- **Stop+clear** when `ActivePage` is Shot or Transfer (FR-6, FR-7).
- **Keep window open/closed** independent of page (FR-8).
- **Dispose** `Media`/`MediaPlayer` on close; keep `LibVLC` alive across reopen (FR-12, NFR-6).
- **Log** every transition and failure (NFR-5).

### The coordinator decides, the window renders

The coordinator owns the `LibVLC` + `MediaPlayer`. It sets/clears `VideoView.Player` to start/stop
rendering, and sets/clears the `Media` to switch clips. The window is a dumb host.

## 4. Window lifecycle & DI wiring

`App.axaml.cs` (`OnFrameworkInitializationCompleted`) is the single wiring site, mirroring the existing
manual-construction pattern (`MainWindowViewModel` is built there, not via DI, and Desktop handlers are
assigned to Core delegates).

### New registrations (in `OnFrameworkInitializationCompleted`, before the VM is built)

- `LibVLC` → registered as a **singleton** (app-lifetime native engine).
- `VideoPlayerCoordinator` → registered as a **singleton** (owns one `LibVLC` + one `MediaPlayer`).
- The media resolver → a **singleton** or scoped resolver (short-lived `ProductionContext` per op).

### New window (mirrors the existing `errorDialog` at App.axaml.cs:232-261)

```csharp
var coordinator = Services.GetRequiredService<VideoPlayerCoordinator>();
var playerWindow = coordinator.CreateWindow(owner: mainWindow);
```

- The window is shown with `playerWindow.Show()` (not `ShowDialog`) so it is a **modeless, draggable,
  resizable** independent window (FR-9).
- On `playerWindow.Closed`, call `coordinator.Close()` so the coordinator disposes resources and
  syncs `IsPlayerOpen` back to the menu (FR-2, FR-12).
- The coordinator is disposed on app shutdown (disposing `LibVLC`).

### Binding the interface to the VM

`MainWindowViewModel` is constructed manually in `App.axaml.cs:93`. The Desktop layer registers/assigns
it as the `IActivePlayer` the coordinator observes. Because `MainWindowViewModel` already holds an
`IServiceProvider` (the `Services` singleton), the coordinator can resolve the media resolver from it;
alternatively Desktop wires the interface directly at construction. Either way, the coordinator receives
the `MainWindowViewModel` (as `IActivePlayer`) and the window handle.

## 5. Media resolution (Desktop-only)

A Desktop service `VideoMediaResolver` resolves the clip:

```csharp
// Desktop only. Uses PathResolver + a short-lived ProductionContext.
public sealed class VideoMediaResolver
{
    public async Task<PathResolution?> ResolveAsync(FileEntry? file, string? projectRoot, CancellationToken ct)
    {
        if (file is null) return null;                       // idle (FR-4)
        if (file.IsUnavailable) return unavailable;           // FR-5
        var ctx = new ProductionContext(_dbOptions);         // short-lived (NFR-2)
        try { return await _pathResolver.ResolveAsync(file, projectRoot, ct); }
        finally { await ctx.DisposeAsync(); }
    }
}
```

- Resolution runs off the UI thread (`Task.Run`), matching the scan/ffprobe precedent.
- The resolved path is handed to `VideoView` via the coordinator.
- No new entities, no migrations, no DB writes (NFR-4).

## 6. State machine

```
                     toggle/menu open/close (FR-1, FR-2)
        [CLOSED] ───────────────────────────────────────────▶ [OPEN, idle]
           ▲  │                                                     │  ▲
           │  │ Link clip changes (FR-3)          Shot/Transfer     │  │
           │  │ play media                       active (FR-6,7)   │  │
           │  ▼                                                     │  │
        [OPEN, playing] ──────── stop+clear ──────────────────────┘  │
           ▲                                                          │
           └──── clip deselected / new clip (FR-3, FR-4) ─────────────┘
```

- **CLOSED → OPEN:** menu toggle or first toggle; window shown, `LibVLC` ensured alive, `MediaPlayer`
  created. If a clip is already selected, it plays immediately (FR-3).
- **OPEN, idle → OPEN, playing:** Link clip selected.
- **OPEN, playing → OPEN, idle:** clip deselected or invalid/missing (FR-5).
- **any → CLOSED:** close button, Escape, or second toggle; `MediaPlayer` disposed (keep `LibVLC`).
- **Shot/Transfer active (any OPEN state):** stop + clear playback but **keep the window open** (FR-6,
  FR-7, FR-8). Playback only resumes if the user returns to Link with a selection.

## 7. Sequence flows

### 7a. Toggle the player on (FR-1, FR-2)

```
View > Player clicked ──▶ MainWindowViewModel.TogglePlayerCommand
                          ──▶ coordinator.Toggle()
                              ──▶ if closed: show window; else: close window
                          ──▶ coordinator.IsPlayerOpen updates IsPlayerOpen (ObservableProperty)
                          ──▶ View > Player IsChecked rebinds (FR-2)
```

### 7b. Select a clip on Link (FR-3)

```
FolderBrowser.SelectedFile changes ──▶ MainWindowViewModel.OnPanelSelectionChanged
                                        ──▶ raise SelectedClipChanged(file, projectRoot)
                                            ──▶ coordinator.OnSelectedClipChanged
                                                ──▶ if Shot/Transfer active: stop+clear (FR-6/7)
                                                ──▶ else resolve media + play (FR-3)
```

### 7c. Switch to Shot page (FR-6, FR-8)

```
SelectedPage → Shot ──▶ MainWindowViewModel.ActivePage updates
                          ──▶ raise page change (or coordinator reads ActivePage)
                              ──▶ coordinator.StopAndClear() (keeps window open)
```

## 8. What does NOT change

- `Shot` / `ShotClip` / `FileEntry` entities (no schema, NFR-4).
- EF migrations / `MigrateAsync` strategy.
- The Link/Shot/Transfer page XAML content (the player is a separate window).
- Project lifecycle, menu File/Edit/Help items, or the status bar contract.
