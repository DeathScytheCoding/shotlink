# Plan: Transfer Page Native File Drag and Drop

## Goal

Allow a user to drag one attached clip from the Transfer page's right pane into Windows File Explorer, DaVinci Resolve's Media Pool, or another application that accepts files. The drag must carry the original media file as a native file item, advertise Copy as its only effect, and do nothing if the media file is missing.

This is a Desktop interaction. Keep Avalonia types and pointer/drag handling out of `Shotlink.Core`.

## Current implementation facts

- `src/Shotlink.Desktop/Views/TransferClipsPane.axaml` renders `TransferPaneViewModel.Clips` in a `ListBox`.
- `src/Shotlink.Desktop/Views/TransferClipsPane.axaml.cs` currently only initializes the control.
- `src/Shotlink.Core/ViewModels/TransferPaneViewModel.cs` loads linked `FileEntry` rows but does not resolve their paths or expose missing-file state.
- `src/Shotlink.Core/ViewModels/TransferClipViewModel.cs` contains display metadata and `ClipId`, but no resolved path or missing state.
- `MainWindowViewModel` already obtains the active project's `ProjectRoot` and updates/reloads the transfer pane on project and selection changes. Ensure every reload receives the current root.
- `FileEntry.IsMissing(projectRoot)` and the singleton `PathResolver` already implement relative-hint then absolute-path fallback. Use `PathResolver`; do not duplicate path resolution rules.
- Target app uses Avalonia 12.1.3. Avalonia 12's `DragDrop.DoDragDropAsync` requires the original `PointerPressedEventArgs`.

## Implementation steps

### 1. Add resolved file information to transfer clip models

Edit `src/Shotlink.Core/ViewModels/TransferClipViewModel.cs`:

1. Keep the existing constructor behavior and metadata properties.
2. Add read-only `ResolvedFilePath` (`string`) and `IsMissing` (`bool`) properties.
3. Extend the constructor to accept a `PathResolution` (or the resolved path and `Exists` result) and copy those values to the properties. Keep this Core type independent of Avalonia.

Edit `src/Shotlink.Core/ViewModels/TransferPaneViewModel.cs`:

1. Inject the existing `PathResolver` into the constructor. Find its existing DI registration in `ServiceCollectionExtensions`; update the call site/registration as needed so DI supplies it. Avoid creating a second path-resolution implementation.
2. Change `LoadForSelectedShotAsync` to accept `string? projectRoot` in addition to the shot.
3. For each loaded `FileEntry`, call `_pathResolver.Resolve(fe, projectRoot)` and construct the transfer clip model with that resolution.
4. Preserve current query ordering, null-shot behavior, error logging/clearing, and short-lived `ProductionContext` pattern.

Edit `src/Shotlink.Core/ViewModels/MainWindowViewModel.cs`:

1. Pass the active `ProjectRoot` whenever calling `TransferPane.LoadForSelectedShotAsync`, both after a project change and when the selected shot changes.
2. On project changes, make sure the new root is used for the reload after `ProjectRoot` is assigned and after the pane's `DbOptions` is updated.
3. For a closed/unsaved project, pass null; `PathResolver` then falls back to `FileEntry.FilePath`.

Update `tests/Shotlink.Tests/TransferPaneViewModelTests.cs` and any affected `MainWindowViewModelTests.cs` call sites:

- Add a case where the relative hint resolves under a supplied project root and assert `ResolvedFilePath` and `IsMissing == false`.
- Add a case where neither the relative hint nor absolute path exists and assert `IsMissing == true`.
- Keep existing clip-order and metadata expectations intact.

### 2. Add a per-row drag gesture in the Transfer pane

Edit `src/Shotlink.Desktop/Views/TransferClipsPane.axaml`:

1. Put the clip row content inside a suitable root element in its `DataTemplate` (for example, a `Border` with transparent background so the whole row receives pointer input).
2. Wire that row's `PointerPressed`, `PointerMoved`, and `PointerReleased` events to handlers in `TransferClipsPane.axaml.cs`.
3. Preserve current visible layout, list selection, and metadata. The gesture must start only after movement exceeds a small threshold (use 5 device-independent pixels); a click or tiny movement only selects the row.

Edit `src/Shotlink.Desktop/Views/TransferClipsPane.axaml.cs`:

1. On a primary-button press over a row, store the row's `TransferClipViewModel`, the original `PointerPressedEventArgs`, and the press position. Do not start the drag on press.
2. On pointer movement for that same pointer, compare current position with the saved press position. Once Euclidean distance reaches 5 device-independent pixels, mark the gesture as started so it cannot start twice, then invoke the async drag routine using the saved press event args. Pass the visual that received the press as the position visual when measuring movement.
3. Clear saved gesture state on pointer release, capture loss, or after the drag completes. Do not hold a pointer capture that prevents the OS drag operation.
4. Ensure row selection still behaves normally. If the ListBox's normal row selection does not occur because the row handler handles the press, explicitly select the clicked item through the ListBox before returning; otherwise leave the event unhandled.
5. Catch expected storage-provider/drag exceptions at this Desktop boundary so a failed drag does not crash the UI. Do not show a modal dialog for a routine failed drag.

### 3. Package the original file as a native Copy drag

In the pane code-behind drag routine:

1. Return immediately if the clip is null or `clip.IsMissing` is true.
2. Recheck `File.Exists(clip.ResolvedFilePath)` immediately before constructing the drag payload. Return if it no longer exists. This handles files deleted after list loading.
3. Get the containing top-level/window with `TopLevel.GetTopLevel(this)`. Return if it or its `StorageProvider` is unavailable.
4. Call `StorageProvider.TryGetFileFromPathAsync(clip.ResolvedFilePath)`. Return if it returns null.
5. Construct Avalonia 12 drag data with a `DataTransferItem` whose `DataFormat.File` value is the returned `IStorageFile`, add it to a `DataTransfer`, and pass that data to `DragDrop.DoDragDropAsync` along with the saved `PointerPressedEventArgs`.
6. Pass **only `DragDropEffects.Copy`** as allowed effects. Do not offer Move or Link. Do not copy media bytes or create temporary files; the payload points to the original media file.
7. Do not dispose the `DataTransfer` yourself; Avalonia owns its disposal for the drag operation.

Use the Avalonia 12 API, not legacy `IDataObject`/`DataObject`/`DataFormats` examples. Reference the official [drag-and-drop guide](https://docs.avaloniaui.net/docs/input-interaction/drag-and-drop), [Avalonia 12 drag-and-drop how-to](https://docs.avaloniaui.net/docs/how-to/drag-and-drop-how-to), and [storage provider guide](https://docs.avaloniaui.net/docs/services/storage/storage-provider) if API signatures need checking.

## Acceptance checks

1. Build: `dotnet build Shotlink.slnx`.
2. Test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.
3. Manual Explorer check: open a project, select a shot with a present clip, drag its row into a folder in File Explorer. Explorer must receive the original file and show a Copy operation; ShotLink must not move or alter the source file.
4. Manual DaVinci Resolve check: drag a present clip into Resolve's Media Pool. Resolve should receive/import the original media file. A drop onto an unrelated Resolve area may be rejected by Resolve; that does not indicate failure if the Media Pool check passes.
5. Gesture check: clicking selects the row without starting a drag; movement below 5 px does not start a drag; movement beyond threshold starts exactly one drag.
6. Missing-file check: a clip whose resolved file is missing stays visible, but dragging it starts no drag. Also verify a file removed after the list was loaded is skipped by the immediate existence recheck.
7. Project portability check: for a clip found through `RelativePathHint` under the active project root, drag uses the resolved existing path.

## Done criteria

- All acceptance checks pass.
- No database/schema changes and no Avalonia dependency added to Core.
- Drag payload uses `DataFormat.File`, and allowed effect is exactly Copy.
