# Test Plan: Video Preview Player

Planning only. Unit + integration + manual tests. Every test maps to a requirement ID (REQUIREMENTS.md)
and a task (IMPLEMENTATION_PLAN.md). Non-visual tests use fakes (fake `IActivePlayer`, fake resolver,
fake window) so no native LibVLC surface is required.

## Test strategy

1. **Unit tests (fast, no UI, no native):** coordinator logic, VM publish/subscribe, resolver outcomes.
2. **Integration/build tests:** Core has zero LibVLCSharp/Avalonia references (build gate); new tests
   pass in `dotnet test`.
3. **Manual/UX tests:** window behaviour, airspace, controls, playback on real media. These are the only
   tests needing a display + native LibVLC; they are listed explicitly and are not automated here.

## Unit test matrix

| Test ID | Requirement | Task | What it asserts |
| --- | --- | --- | --- |
| T-FR-1 | FR-1 | IMP-3.1 | `MainWindowViewModel.TogglePlayerCommand` flips `IsPlayerOpen` and invokes the Desktop handler. |
| T-FR-2 | FR-2 | IMP-3.3 | After the coordinator/window `Closed` path, `IsPlayerOpen` becomes `false` (checkmark re-syncs). |
| T-FR-3 | FR-2 | IMP-3.3 | The coordinator sets `IsPlayerOpen = true` on open and `false` on close — single source of truth. |
| T-FR-4 | FR-3 | IMP-2.2 | Coordinator `OnSelectedClipChanged(valid)` → play called; clip change replays new media. |
| T-FR-5 | FR-4 | IMP-2.3 | Coordinator `OnSelectedClipChanged(null)` → no play, no error, idle. |
| T-FR-6 | FR-5 | IMP-2.4 | Coordinator `OnSelectedClipChanged(missing)` → no play, message set, no throw. |
| T-FR-7 | FR-5 | IMP-2.4 | Coordinator `OnSelectedClipChanged(unavailable)` → no play, message set, no throw. |
| T-FR-8 | FR-6, FR-7 | IMP-3.4 | Coordinator `OnPageChanged(Shot)` / `OnPageChanged(Transfer)` → stop + clear. |
| T-FR-9 | FR-6, FR-7 | IMP-3.4 | Shot/Transfer pages never call play (assert play not invoked on page change). |
| T-FR-10 | FR-8 | IMP-3.6 | Page switch does not close the window; window state persists; `IsPlayerOpen` unchanged. |
| T-FR-11 | FR-9 | IMP-2.1 | Window is created as an independent `Window` (modeless `Show`, not `ShowDialog`). (Manual/structural.) |
| T-FR-12 | FR-10, FR-11 | IMP-2.2 | Manual: Play/Pause/Stop/scrubber/volume drive `MediaPlayer`; supported containers play. |
| T-FR-13 | FR-12, NFR-6 | IMP-5.1 | After close→reopen, `LibVLC` reused, `MediaPlayer`/`Media` disposed; no leak. |
| T-NFR-1 | NFR-1 | IMP-1.1 | Build gate: `Shotlink.Core` assembly has no LibVLCSharp/Avalonia symbol references. |
| T-NFR-2 | NFR-2 | IMP-2.4 | Resolver uses a fresh short-lived `ProductionContext` per call (fake/verify). |
| T-NFR-4 | NFR-4 | IMP-2.x | No new migration/schema; DB unchanged (schema diff check). |
| T-NFR-5 | NFR-5 | IMP-2.4 | Failure path logs (ILogger) and sets a message; does not throw. |
| T-NFR-7 | NFR-7 | IMP-3.x | Existing `MainWindowViewModelTests` still pass; Link/Shot/Transfer behaviour unchanged. |

## Example test shapes

### Coordinator — clip change → play / missing → message / deselected → idle

```csharp
[Fact]
public async Task OnSelectedClipChanged_PlaysValidClip()
{
    var coordinator = CreateCoordinator(resolver: FakeResolver.Valid("C:\\x.mp4"));
    await coordinator.OnSelectedClipChangedAsync(validFile, projectRoot);
    Assert.True(coordinator.PlayInvoked);
}

[Fact]
public async Task OnSelectedClipChanged_MissingFile_ShowsMessage_NoThrow()
{
    var coordinator = CreateCoordinator(resolver: FakeResolver.Missing());
    await coordinator.OnSelectedClipChangedAsync(missingFile, projectRoot);
    Assert.Equal(PlayerState.Idle, coordinator.State);
    Assert.Contains("missing", coordinator.LastMessage, StringComparison.OrdinalIgnoreCase);
}

[Fact]
public async Task OnSelectedClipChanged_Null_ShouldBeIdle()
{
    var coordinator = CreateCoordinator();
    await coordinator.OnSelectedClipChangedAsync(null, projectRoot);
    Assert.Equal(PlayerState.Idle, coordinator.State);
    Assert.False(coordinator.PlayInvoked);
}
```

### Coordinator — Shot/Transfer stop+clear, never play; page-independence

```csharp
[Fact]
public void OnPageChanged_Shot_StopsAndClears_KeepsWindowOpen()
{
    var coordinator = CreateCoordinator();
    coordinator.Open();
    Assert.True(coordinator.IsPlayerOpen);
    coordinator.OnPageChanged(AppPage.Shot);
    Assert.True(coordinator.StopInvoked);
    Assert.True(coordinator.IsPlayerOpen);          // window stays open (FR-8)
    Assert.False(coordinator.PlayInvoked);           // Shot never plays (FR-9)
}
```

### Reopen disposes, reuses LibVLC (resource safety)

```csharp
[Fact]
public void Close_Reopen_DisposesMediaPlayer_KeepsLibVlc()
{
    var coordinator = CreateCoordinator();
    coordinator.Open();
    coordinator.Close();
    Assert.True(coordinator.MediaPlayerDisposed);
    coordinator.Open();
    Assert.False(coordinator.LibVlcDisposed);        // reused across reopen (FR-12)
}
```

### Core VM — toggle + clip publish

```csharp
[Fact]
public void TogglePlayer_FlipsIsPlayerOpen_AndInvokesHandler()
{
    bool handlerInvoked = false;
    var vm = CreateViewModel(...);
    vm.TogglePlayerHandler = () => handlerInvoked = true;
    vm.TogglePlayerCommand.Execute(null);
    Assert.True(vm.IsPlayerOpen);
    Assert.True(handlerInvoked);
}
```

## Integration / build gates

| Test ID | Command | Asserts |
| --- | --- | --- |
| T-NFR-1 | `dotnet build Shotlink.slnx` | 0 warnings introduced; Core has no LibVLCSharp/Avalonia references. |
| T-NFR-4 | Inspect `src/Shotlink.Core/Migrations/` | No new migration added by this feature. |
| Suite | `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` | All new tests pass; existing suite unaffected. |

## Manual / UX tests (require display + native LibVLC)

| ID | Steps | Asserts |
| --- | --- | --- |
| M-FR-9 | Open player, drag/resize/minimize/close. | Independent window behaves normally. |
| M-FR-10 | Play, pause, stop, scrub, volume, mute. | Controls drive `MediaPlayer`; scrubber updates. |
| M-FR-11 | Play each supported container (`.mp4/.mov/.mxf/.avi/.mkv/.webm/.m4v`). | Each plays. |
| M-FR-2 | Toggle, close via button, Escape, re-toggle. | Checkmark always matches window state. |
| M-FR-3 | Select clip on Link (window open/closed). | Plays; switching clip replays. |
| M-FR-5 | Select a missing file. | Message shown, no crash, no playback. |
| M-FR-6/7 | Open player, switch to Shot then Transfer. | Playback stops+clears; window stays open. |
| M-FR-8 | Open player on Link, switch pages and back. | Window stays open/closed as-is; playback resumes on return. |
| M-Airspace | Open a menu/tooltip while player open. | No control rendered behind the video surface. |

## Coverage note

Every functional requirement (FR-1..FR-12) maps to ≥1 automated or manual test; every non-functional
requirement (NFR-1..NFR-7) maps to ≥1 build/integration/manual test. Gaps are closed in the matrix above.
