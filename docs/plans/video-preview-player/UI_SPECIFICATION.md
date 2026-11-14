# UI Specification: Video Preview Player

Planning only. Describes the exact user-facing surface: the **View > Player** checkmark, the
`VideoPlayerWindow` layout, playback controls, and the binding contract. No XAML is modified by this
document.

## 1. View menu — `Player` checkmark

Mirror the existing checkable toggles (`Show Media Files`, `Show Shots`): `ToggleType="CheckBox"` +
`IsChecked` + `Command`.

### State table

| Action | Window state | `IsPlayerOpen` | `Player` check |
| --- | --- | --- | --- |
| App start | closed | false | unchecked |
| Click `Player` (closed) | open | true | checked |
| Click `Player` (open) | closed | false | unchecked |
| Close button / Escape | closed | false | unchecked |
| Select clip on Link while open | open, playing | true | checked |
| Deselect clip while open | open, idle | true | checked |
| Switch to Shot/Transfer while open | open, stopped/cleared | true | checked |

### The checkmark contract (FR-2 — the key requirement)

The checkmark must **always** equal the real window state. Achieved by **one-way source of truth**:

```xml
<!-- MainWindow.axaml, View menu -->
<MenuItem Header="_Player"
          ToggleType="CheckBox"
          IsChecked="{Binding IsPlayerOpen}"
          Command="{Binding TogglePlayerCommand}" />
```

- `IsChecked` is bound **to** `IsPlayerOpen` (the VM property). It is a read of the single source of
  truth — never written directly by a handler.
- **Every** code path that changes the window state updates `IsPlayerOpen`:
  - `TogglePlayerCommand` flips it after toggling.
  - The window's `Closed` event → coordinator sets `IsPlayerOpen = false`.
  - Opening path → coordinator sets `IsPlayerOpen = true`.
- Because `IsPlayerOpen` is an `[ObservableProperty]` on `MainWindowViewModel`, the binding re-renders
  the checkmark on every change. There is exactly **one** writer per state transition, so the checkmark
  and the window cannot diverge.

### Why this is robust

The existing toggles bind `IsChecked` to a boolean VM property and drive it through the command. The
player follows the same rule, plus the extra `Closed`-event writer so the close button and Escape also
re-sync. No path updates the checkmark without updating the window, and no path changes the window
without updating the checkmark.

## 2. VideoPlayerWindow layout

A standalone Avalonia `Window` (`VideoPlayerWindow`), `net10.0-windows`, with a dark theme matching the
liquid-glass aesthetic. `x:DataType="vm:VideoPlayerViewModel"`.

```
┌───────────────────────────────────────────────────────┐
│  Title bar: "Video Player"        [—] [□] [✕]          │
├───────────────────────────────────────────────────────┤
│                                                       │
│                    [ Video surface ]                  │
│              (VideoView — native LibVLC surface)      │
│                                                       │
│   ▶⏸⏹  ┌──────────┬──────────┐   🔊 [─────●───]      │
│   Play Pause Stop  [Clip name]          Volume        │
│                                                       │
│   [ 00:12 / 03:44 ]                                    │
└───────────────────────────────────────────────────────┘
```

### Structure

- **Root:** `<Window>` with `Title="Video Player"`, `CanResize=true`, `WindowStartupLocation=CenterOwner`.
- **Video area:** a `Grid` row (`*`) hosting the `vlc:VideoView` (stretch, no border).
- **Control bar:** a `Border`/`StackPanel` (`Auto` height) docked below the video:
  - **Transport:** `Button` Play (`ToggleCommand`), `Button` Pause, `Button` Stop. Glyphs via Segoe
    MDL2 Assets or the app's icon set.
  - **Scrubber:** `Slider` bound to `PlaybackPosition` (0–1), `IsSelectionRangeEnabled`, snap to clip.
  - **Time label:** `TextBlock` showing `Current / Total` (existing `DurationToTextConverter` pattern,
    or a new `PositionToTextConverter` in `Shotlink.Desktop.Helpers`).
  - **Clip name:** `TextBlock` showing the resolved file name (or an error message when idle/failed).
  - **Volume:** `Slider` bound to `Volume` (0–1) + a mute `Button`.
- **Idle/empty state:** when no media is loaded, the video area shows a centered, low-opacity
  `TextBlock` ("No clip selected" / "Select a clip on the Link page") instead of the `VideoView`.

### `x:DataType` and bindings

- `Window` `x:DataType="vm:VideoPlayerViewModel"`.
- `VideoView` `x:Name="VideoView"`; `Player` set in code-behind from the coordinator (not bound — the
  coordinator owns the `MediaPlayer`).
- Transport buttons `Command="{Binding PlayCommand}"` / `PauseCommand` / `StopCommand` (CommunityToolkit
  `[RelayCommand]` on `VideoPlayerViewModel`).
- Scrubber `Value="{Binding PlaybackPosition}"`, volume `Value="{Binding Volume}"`.
- Clip name `Text="{Binding ClipLabel}"`.
- Empty-state `IsVisible="{Binding HasMedia}"` (inverse) — only visible when no media is loaded.

## 3. Playback controls behaviour

| Control | Binding | Behaviour |
| --- | --- | --- |
| Play | `PlayCommand` | `MediaPlayer.Play()`; enables Pause, disables Play. |
| Pause | `PauseCommand` | `MediaPlayer.Pause()`; toggles to Play. |
| Stop | `StopCommand` | `MediaPlayer.Stop()`; scrubber resets to 0; no media cleared. |
| Scrubber | `PlaybackPosition` | Seek `MediaPlayer.Position`; updates via a timer/event (throttled). |
| Volume | `Volume` | `MediaPlayer.Volume`; 0 = mute. |
| Time label | derived | Formatted `Current / Total` via converter. |

Controls are **disabled** (except Play when idle) when no media is loaded, so the UI never invites
action that has nothing to drive it.

## 4. Accessibility & theming

- `VideoPlayerViewModel` exposes `IsOpen`/`IsPlaying` so the menu check can reflect state (already covered
  by `IsPlayerOpen` on `MainWindowViewModel`).
- Controls expose `AutomationProperties.Name` for screen readers.
- Follows the app's Fluent theme + Inter font; video surface is device-agnostic (native), so no theme
  tokens apply to the video itself.

## 5. What the checkmark must NOT do

- Not be toggled directly by a `Click` handler (that would race the window-close path and desync FR-2).
- Not be driven by a separate boolean; `IsPlayerOpen` is the single source of truth.
- Not be cleared when switching to Shot/Transfer (FR-8: window stays open, check stays on).
