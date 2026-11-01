# Plan: Add Shot / Link / Transfer page navigation

Scope: UI-only. No database schema, no migrations, no persistence changes. Core stays
UI-independent; all composition lives in Desktop.

## Files already read (current structure, for the coder)

### `src/Shotlink.Desktop/MainWindow.axaml` (397 lines)
Root is a `<DockPanel>` holding:
1. **Title-bar border** (`DockPanel.Dock="Top"`, height 40, background `#6e0087`). Inside a
   3-column `<Grid>`: left = `<Menu>` (File/Edit/View/Help), center = project-name `<TextBlock>`,
   right = Minimize/Maximize/Close caption `<Button>`s (`x:Name` MinimizeButton/MaximizeButton/CloseButton,
   glyphs drawn in code-behind).
2. **Toolbar border** (`DockPanel.Dock="Top"`, margin `8,0,8,4`) containing a horizontal
   `<StackPanel Orientation="Horizontal" Spacing="4" Margin="4">` with:
   - `_New` button → `ProjectBar.NewProjectCommand`
   - `_Open` button → `ProjectBar.OpenProjectCommand`
   - `_Save` button → `ProjectBar.SaveCommand` (IsEnabled = `ProjectBar.IsDirty`)
   - `<Separator/>`
   This is the "project toolbar" that must be replaced by page nav tabs (2).
3. **Content Grid** (`<Grid IsEnabled="{Binding ProjectBar.IsProjectOpen}" RowDefinitions="*, Auto">`):
   - `Grid.Row="0"` — the Link page (the whole app screen). A `Grid` with `ColumnDefinitions="*, Auto, *"`:
     - `Grid.Column="1"` (center) — the **Link Clip** `Button` (`Command="{Binding LinkClipCommand}"`,
       IsEnabled `{Binding CanLinkClip}`).
     - `Grid.Column="0"` (left) — **Media Files** pane: title TextBlock, Add/Refresh button row,
       and a `ListBox` bound to `FolderBrowser.ScannedFiles` with `SelectedItem` →
       `FolderBrowser.SelectedFile` (TwoWay), `ItemTemplate` `x:DataType="entities:FileEntry"`,
       empty-state `TextBlock` (`IsVisible` = inverse of `FolderBrowser.HasFiles`).
     - `Grid.Column="2"` (right) — **Shots** pane: title, helper text, Add/Edit Shot toolbar
       (`+ Add Shot` → code-behind `OnAddShotClicked`, `Edit Shot` → `OnEditShotClicked`), a `ListBox`
       bound to `ShotList.Shots` with `SelectedItem` → `ShotList.SelectedShot` (TwoWay),
       `ItemTemplate` `x:DataType="vm:ShotItemViewModel"`, per-clip `ItemsControl` with
       `x:DataType="vm:LinkedClip"` unlink button (code-behind `OnUnlinkClipClicked`), empty-state
       `TextBlock` (`IsVisible` = inverse of `ShotList.HasShots`).
   - `Grid.Row="1"` — **Status bar** (`Border`): a `Grid` `ColumnDefinitions="Auto,*,Auto"`,
     left 4px severity color strip (`{Binding StatusBarSeverityValue, Converter=StatusBarSeverityToBrushConverter}`)
     and a centered `{Binding StatusBarMessage}` `TextBlock`.
   The DockPanel's last child must be the only one that stretches vertically — currently the content
   Grid is the Stretch child, the status bar is Auto (both required after this change).

### `src/Shotlink.Desktop/MainWindow.axaml.cs` (298 lines)
Code-behind. Key methods (no changes needed for this feature):
- `OnTitleBarPointerPressed` / `IsInsideCaptionChrome` — title-bar drag handling.
- `OnCaptionButtonClicked` — minimize/maximize/close.
- `WireProjectDialogs(IDesktopProjectDialogService)` — wires project commands to Desktop dialogs.
- `StartStatusBarAutoClear(MainWindowViewModel)` — 10s status auto-clear.
- `OnAddVideoFilesClicked`, `OnRefreshMetadataClicked` — media picker + refresh.
- `OnAddShotClicked`, `OnEditShotClicked` — modal dialogs.
- `OnUnlinkClipClicked` — walks the visual tree to find the enclosing `ShotItemViewModel`.
Caption button glyphs use Segoe MDL2 Assets; maximize glyph flips on `Window.PropertyChanged`.

### `src/Shotlink.Core/ViewModels/MainWindowViewModel.cs` (394 lines)
`partial class MainWindowViewModel : BaseViewModel`, composes `ShotList`, `FolderBrowser`,
`ProjectBar`. `[ObservableProperty]` fields present: `ActiveProjectName`, `Title`, `ProjectRoot`,
`IsProjectOpen`, `IsDirty`, `StatusBarMessage`, `StatusBarSeverityValue`, `CanLinkClip`, `CanEditShot`,
`Version`, `ShowMediaFiles`, `ShowShots`, `HasRecentProjects`.
- `ShotList`/`FolderBrowser`/`ProjectBar` are read-only auto-properties (constantly composed in the
  constructor).
- Commands (all `[RelayCommand]`): `LinkClipAsync`, `DeleteShotAsync`, `UnlinkClipAsync`, `SelectAll`
  (note: `SelectAll` is a *method*, not a command — the menu binds `Command="{Binding SelectAllCommand}"`,
  generated from `SelectAll()`), `ToggleShowMediaFiles`, `ToggleShowShots`, `ResetLayout`.
- Helpers: `ShowTransientStatus(...)` overloads, `SetProjectSessionAsync`, `InitializeAsync`,
  `AddVideoFilesAsync`, `RefreshMetadata`, `LoadRecentAsync`, `GetVersion`.
- `OnPanelSelectionChanged` updates `CanLinkClip`/`CanEditShot` on `SelectedShot`/`SelectedFile` changes.
- `OnProjectChanged` sets title/project-root and re-points the shot list.

### `src/Shotlink.Core/ViewModels/StatusBarSeverity.cs` (25 lines)
Enum: `Normal=0, Warning=1, Error=2`. Unchanged.

### `src/Shotlink.Core/ViewModels/BaseViewModel.cs` (55 lines)
`abstract class BaseViewModel : ObservableObject`. Exposes `StatusChanged` / `StatusSeverityChanged`
events and `RaiseStatus` / `RaiseStatusSeverity` helpers. Unchanged.

### `tests/Shotlink.Tests/MainWindowViewModelTests.cs` (234 lines)
`CreateViewModel(DbContextOptions<ProductionContext>)` helper builds a `MainWindowViewModel` with a
mocked `IProjectService` (`ActiveProject` returns null), a real `ServiceProvider` holding a mock
`IFileScannerService`, and null loggers. Existing tests cover `InitializeAsync`, `LinkClipCommand`,
`DeleteShotCommand`, funneling, `ToggleShowMediaFiles`, `ToggleShowShots`, `ResetLayout`. All are
non-visual.

### `PROJECT_CONTEXT.md` (74 lines) — current state & landmines
- Last updated 2026-10-31, branch `style/move-file-menu-to-title-bar`. Title-bar feature is **complete
  and green** (build 0/0; 121 tests passing).
- **Landmines:**
  - `AvaloniaPropertyChangedEventArgs` on this Avalonia build has **no `PropertyId`** — refresh the
    maximize glyph unconditionally (already done in code-behind).
  - **`ApplyDiff` is unreliable** — it silently fails and can leave partial edits. When a target file has
    been touched, prefer `git checkout -- <file>` then `write_to_file` the whole file.
  - Test assertion drift note about `ProjectBarViewModelTests.Constructor_RefreshesTitle...` (unrelated).
- Resume: feature complete; optional polish listed (nothing about page nav).

---

## 1. Selected-page representation (Core VM)

**Recommendation: enum + `SelectedPage` `[ObservableProperty]`** (NOT a selected-index approach).

Rationale: an enum is UI-agnostic and self-describing, and `SelectedIndex` would be a brittle magic-number
bridge into the XAML `TabControl`. Add the enum and the property to `MainWindowViewModel.cs` in Core:

```csharp
public enum AppPage { Shot = 0, Link = 1, Transfer = 2 }
```

Place this enum just above `MainWindowViewModel` (or in the same file's namespace). Then add in
`MainWindowViewModel`:

```csharp
/// <summary>
/// The active application page. Bound by the bottom-left navigation in the Desktop layer. Defaults
/// to Link, which is the existing media/shot linking screen.
/// </summary>
[ObservableProperty]
private AppPage _selectedPage = AppPage.Link;
```

- `SelectedPage` defaults to `AppPage.Link` so the app opens on the existing screen with no XAML
  `SelectedIndex` needed.
- The enum lives in Core (UI-independent), consumed only by Desktop XAML. No new ViewModel commands are
  required — the Desktop layer can bind `TabItem` `IsSelected` directly to `SelectedPage`, so no
  `SelectPageCommand` is needed. (If the coder prefers explicit commands, that is an optional extra; the
  plan below does not require them.)

## 2. Navigation control replacing the toolbar

**Recommendation: a `<TabControl TabStripPlacement="Bottom">` with 3 static `<TabItem>`s**, placed in the
toolbar row (where the New/Open/Save toolbar currently is), bottom-left.

- Replace the toolbar `<Border>` (lines ~194–205) content. Keep the border as the row's container but swap
  the inner `<StackPanel>` (New/Open/Save) for the `TabControl`.
- To satisfy "bottom LEFT of that toolbar row": put the `TabControl` in the left of a horizontal
  `<StackPanel>` (e.g. `StackPanel Orientation="Horizontal"` holding the `TabControl` and nothing else,
  or simply dock the `TabControl` left within the border). The tab strip sits at the bottom so the labels
  read like a nav ribbon under the title bar.
- `TabStripPlacement="Bottom"` stacks the tab headers below their content zone — this is the documented,
  supported Avalonia value (`Top`/`Bottom`/`Left`/`Right`).
- The `TabControl` binds its selected tab to the Core property:
  ```xml
  <TabControl TabStripPlacement="Bottom" SelectedItem="{Binding SelectedPage}">
  ```
  Using `SelectedItem` + an enum-typed `SelectedPage` avoids a magic `SelectedIndex`. (If a coder prefers
  `SelectedIndex`, they must bind `{Binding SelectedPage}` where `SelectedPage` is an `int`; the enum form
  above is the preferred path.)
- The 3 `<TabItem>`s in order: `Shot` (index 0), `Link` (index 1), `Transfer` (index 2). Because
  `SelectedPage` defaults to `Link` (index 1), the Link tab is selected on first load.

## 3. Status-bar placement (visible on every page)

The status bar currently lives as `Grid.Row="1"` inside the **content** `<Grid IsEnabled=... RowDefinitions="*, Auto">`.
That grid is the DockPanel's Stretch child. The status bar stays **exactly where it is** — no move needed.
It is already outside (below) the Link content because it is `Grid.Row="1"` while Link content is
`Grid.Row="0"`.

The change required: the `TabControl` (nav) must go **outside** this content grid, in the toolbar row above
it. Concretely, the DockPanel child order becomes:

1. Title-bar border (`DockPanel.Dock="Top"`) — unchanged.
2. **Nav toolbar border** (`DockPanel.Dock="Top"`) — the NEW `TabControl` (was the New/Open/Save toolbar).
3. **Content grid** (`Grid.RowDefinitions="*, Auto"`): `Grid.Row="0"` = the Link page content (see §4);
   `Grid.Row="1"` = the status bar (unchanged).
4. DockPanel end — nothing else stretches.

Because the nav `TabControl` is in its own `DockPanel.Dock="Top"` border (Auto height) and the content grid
is the single Stretch child, the status bar (row 1, Auto) stays pinned to the bottom on every page. The
content row (`*`) absorbs the flexible space between nav and status bar. **Important:** the content grid must
remain the *only* DockPanel child with implicit vertical stretch, otherwise the status bar will not stay at
the bottom.

## 4. Link page preservation + content-state concerns

Move the **entire existing `Grid.Row="0"` body** (lines ~209–374: the Link Clip button + left Media Files
pane + right Shots pane) into the **`Link` `TabItem`'s** content. Nothing inside that body changes — same
bindings, same `x:DataType`, same code-behind handlers (`OnAddVideoFilesClicked`, `OnRefreshMetadataClicked`,
`OnAddShotClicked`, `OnEditShotClicked`, `OnUnlinkClipClicked`), same `SelectedItem` TwoWay bindings.

**Content-state concern (resolved):** The key requirement is that switching away from and back to Link must
not discard `ShotList.SelectedShot` / `FolderBrowser.SelectedFile` or the `ScannedFiles`/`Shots` lists.
Avalonia's `TabControl` **creates all `TabItem` content eagerly on first load and keeps every tab in the
visual tree** (only toggling visibility per tab) — *unless* a `ContentTemplate` is supplied, in which case a
new instance is built on each selection. The docs: *"Because the ContentTemplate creates a new instance of the
view each time a tab is selected, only the currently visible tab's content exists in the visual tree."*

Therefore:
- **Do NOT use a `ContentTemplate` / `DataTemplate` on the `TabControl`** — that would rebuild the Link page
  on every switch and drop selection state.
- **Do NOT use a `ContentControl` + `DataTemplate` switch** — same risk, plus it introduces a view-model
  indirection for page content that this small feature does not need.
- **Use 3 static `<TabItem>`s with inline content** (the `TabControl` form from §2). This keeps the Link page
  fully intact and preserves selection state across switches. No `x:DataType` is needed on the `TabControl`
  itself (no template); the existing `x:DataType` values on the inner `ListBox` `ItemTemplate`s
  (`entities:FileEntry`, `vm:ShotItemViewModel`, `vm:LinkedClip`) stay as-is inside the `TabItem`.

If a coder insists on the ContentControl/DataTemplate approach, they must set `x:DataType="vm:MainWindowViewModel"`
on the `ContentControl` and provide a separate `DataTemplate x:DataType="vm:..."` per page (which means
page content would need to be separate ViewModels/views in Core — out of scope and heavier). The static
`TabControl` is the simplest, safest option and is the recommended path.

## 5. Menu / command scoping

**Recommendation: leave the Link-bound accelerators always enabled — do NOT scope them.**

Reasons:
- Menu items in the custom title-bar `<Menu>` are **global** (the DockPanel title bar has no per-page
  container), so there is no natural place to hide "Delete Shot / Unlink Clip / Select All" only on the Link
  page.
- The underlying commands are already **safe no-ops off the Link page**:
  - `DeleteShotAsync` — `if (shot is null) return;` (no shot selected on Shot/Transfer → no-op).
  - `UnlinkClipAsync` — `if (shot is null || shot.LinkedClips.Count == 0) return;` (no-op off Link).
  - `SelectAll()` — shows "Focus a list to select all." when nothing is selectible; otherwise it is
    forwarded by Desktop code-behind to whichever pane has keyboard focus.
- Project lifecycle (New/Open/Save) live in the **File menu** and are unaffected by page selection, so they
  keep working everywhere (§4 requirement).

Concrete consequence: no XAML `Visibility`/`IsEnabled` toggling of menu items per page is required. The
only nuance is that `Select All` via `Ctrl+A` forwards to the focused pane regardless of page — acceptable
and matches existing behavior.

## 6. Shot / Transfer placeholder XAML

Minimal centered placeholder in each of the two new `TabItem`s:

```xml
<TabItem Header="Shot">
    <Grid>
        <TextBlock Text="Shot page coming soon."
                   HorizontalAlignment="Center"
                   VerticalAlignment="Center"
                   Opacity="0.6"/>
    </Grid>
</TabItem>
<TabItem Header="Transfer">
    <Grid>
        <TextBlock Text="Transfer page coming soon."
                   HorizontalAlignment="Center"
                   VerticalAlignment="Center"
                   Opacity="0.6"/>
    </Grid>
</TabItem>
```

The wrapping `Grid` gives the `TextBlock` room to center within the content zone (Avalonia `TabItem` content
needs an explicit layout root).

## 7. ViewModel tests (add to `MainWindowViewModelTests.cs`)

Two focused, non-visual tests using the existing `CreateViewModel` helper:

```csharp
[Fact]
public void SelectedPage_DefaultsToLink()
{
    var vm = CreateViewModel(new TestDatabase().Options);
    Assert.Equal(AppPage.Link, vm.SelectedPage);
}

[Fact]
public void SelectingPage_SetsSelectedPage()
{
    var vm = CreateViewModel(new TestDatabase().Options);
    vm.SelectedPage = AppPage.Transfer;
    Assert.Equal(AppPage.Transfer, vm.SelectedPage);
}
```

Optional third (only if enum is referenced from a command — not required by this plan): skip unless a
`SelectPageCommand` is added. These tests assert the Core contract that the Desktop nav binds to.

## 8. Ordered, per-file change list

### `src/Shotlink.Core/ViewModels/MainWindowViewModel.cs`
1. Add `public enum AppPage { Shot = 0, Link = 1, Transfer = 2 }` above `MainWindowViewModel`.
2. After the `HasRecentProjects` property (around line 127), add the `SelectedPage` `[ObservableProperty]`
   with the doc comment from §1.

### `src/Shotlink.Desktop/MainWindow.axaml`
1. **Replace the toolbar border** (lines ~194–205): keep the outer `Border` (id the nav row) but replace the
   inner `<StackPanel Orientation="Horizontal" Spacing="4" Margin="4">` (New/Open/Save/Separator) with the
   `TabControl` from §2 — 3 static `TabItem`s (Shot, Link, Transfer), `TabStripPlacement="Bottom"`,
   `SelectedItem="{Binding SelectedPage}"`. Place it left-aligned in the row (bottom-left). This is the only
   functional removal — the New/Open/Save buttons move to the File menu (already there; §5).
2. **Move the Link page into the Link TabItem**: take the existing `Grid.Row="0"` body (lines ~209–374, the
   Link Clip button + Media Files pane + Shots pane) and paste it as the content of the `Link` `TabItem`.
   Keep all bindings, `x:DataType`s, and code-behind `x:Name`/handlers untouched.
3. Add the two placeholder `TabItem`s (Shot, Transfer) from §6.
4. Ensure the content grid remains the single DockPanel Stretch child with the status bar as
   `Grid.Row="1"` (unchanged). The nav border is a separate `DockPanel.Dock="Top"` child above it.

### `src/Shotlink.Desktop/MainWindow.axaml.cs`
- **No changes required.** No new code-behind handlers; no new bindings. (If a coder adds `SelectPageCommand`
  instead of binding `SelectedItem`, wire it here — not required by this plan.)

### `tests/Shotlink.Tests/MainWindowViewModelTests.cs`
1. Add the two tests from §7 (`SelectedPage_DefaultsToLink`, `SelectingPage_SetsSelectedPage`) before the
   closing `}` of the class.

### `PROJECT_CONTEXT.md` (optional housekeeping)
- Add a dated entry noting the new page-navigation feature and that Core now exposes `AppPage` /
  `MainWindowViewModel.SelectedPage`.

### Post-change build/test
- Build: `dotnet build Shotlink.slnx` (expect 0 warnings introduced).
- Test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (expect 123 passing; the 2 new tests added).

---

## Verification checklist (for the implementer)
- [ ] Nav tabs appear bottom-left under the title bar; no second nav area at window bottom.
- [ ] Status bar stays pinned to the bottom and shows on Shot, Link, and Transfer.
- [ ] Link page: media pane, Link Clip button, shot pane, Add/Edit/Unlink all still work.
- [ ] Switching away from Link and back preserves the selected clip/shot and scanned-file list.
- [ ] File menu New/Open/Save/Save-As/Close/Exit all still work on every page.
- [ ] Edit-menu Delete Shot / Unlink Clip / Select All accelerators still function on Link (no-ops off Link).
- [ ] Build clean; tests pass.
