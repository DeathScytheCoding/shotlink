# Plan: Transfer Page (final, actionable)

Scope: UI-only page composition. The Transfer tab becomes a mirror of the Link page's geometry
(`<Grid ColumnDefinitions="*, Auto, *">`) **without** the center button: a left shot list, a
1px divider, and a right clips pane. The right pane lists the clips linked to the currently
selected shot with richer per-clip metadata (duration, resolution, codec, file size), and carries
two disabled placeholder buttons above it ("Export as EDL", "Copy to Folders"). No database schema
changes, no new services, no persistence changes. Core stays UI-independent; composition lives in
Desktop.

## Decisions confirmed with the user
- **Richer per-clip info** (duration, resolution, codec, file size from `FileEntry`) → a dedicated
  right-pane view model that queries `FileEntry`.
- **Buttons**: "Export as EDL" and "Copy to Folders" on one toolbar line above the clips list, both
  `IsEnabled="False"` placeholders, nothing wired up.
- **Empty state**: "Select a shot to view its clips." when no shot is selected; a second hint
  ("No clips linked to this shot.") when a shot is selected but has no clips.

## Files already read (current structure, for the coder)

### `src/Shotlink.Desktop/MainWindow.axaml` (546 lines)
- Root `<Grid RowDefinitions="40,*,32">`: custom title bar (Row 0), `TabControl` (Row 1), status
  footer (Row 2). The `TabControl` (`TabStripPlacement="Bottom"`) has three `TabItem`s: **Shot**
  (`ColumnDefinitions="*,120,*"`), **Link** (`ColumnDefinitions="*, Auto, *"`, Media Files | Link
  Clip button | Shots), **Transfer** (current placeholder — to be replaced).
- Each tab's `IsSelected` binds via `PageToIsSelectedConverter` to the Core `SelectedPage` enum
  (`MainWindow.axaml` lines 245-248 for Shot, 317-318 for Link, 489-490 for Transfer).
- **Transfer page currently** (`MainWindow.axaml` lines 489-524): `<Grid ColumnDefinitions="*,Auto,*">`
  with left `ShotListPane` (bound to `DataContext.ShotList`), a 1px divider, and a placeholder
  `TextBlock`. Replace the right column.

### The Link page (the layout to mirror) — `MainWindow.axaml` lines 317-486
`<Grid ColumnDefinitions="*, Auto, *">`:
- `Grid.Column="1"` (center) — `Link Clip` `Button` (`Command="{Binding LinkClipCommand}"`,
  `IsEnabled="{Binding CanLinkClip}"`), `VerticalAlignment="Center"`, `Margin="4,0"`. **Omit this.**
- `Grid.Column="0"` (left) — Media Files pane: `<Grid ColumnDefinitions="*" RowDefinitions="Auto,Auto,*">`
  with title (16, SemiBold, `Margin="0,0,0,4"`), right-aligned toolbar, bordered `ListBox` with
  empty state. Pane `Margin="8"`.
- `Grid.Column="2"` (right) — Shots pane: same `RowDefinitions="Auto,Auto,*"` pattern, bordered
  `ListBox` with a rich `DataTemplate` (`x:DataType="vm:ShotItemViewModel"`): Name, Notes, status
  badge, clip count, minimum, and an `ItemsControl` of `LinkedClip`s with per-clip unlink.

### `src/Shotlink.Core/ViewModels/MainWindowViewModel.cs` (407 lines)
- Composes `ShotList`, `FolderBrowser`, `ProjectBar` in the constructor (lines 145-183).
- `OnProjectChanged` (line 256) re-points `ShotList` at the active project's store on project
  change.
- `OnPanelSelectionChanged` (line 298) reacts to `ShotList.SelectedShot` / `FolderBrowser.SelectedFile`.
- `SetProjectSessionAsync` (line 191) sets `ShotList.DbOptions = session.Options`.

### `src/Shotlink.Core/ViewModels/ShotListViewModel.cs` (578 lines)
- `SelectedShot` is `[ObservableProperty] ShotItemViewModel?` bound two-way to the shared list.
- `DbOptions` setter clears the collection when it changes (lines 34-47).
- `LoadShotsAsync` resolves linked clip file names in one query (lines 137-141). Uses a
  short-lived `ProductionContext` per op (`await using var context = new ProductionContext(_dbOptions)`).

### `src/Shotlink.Core/ViewModels/ShotItemViewModel.cs`
- Exposes `ShotId` (Guid), `Name`, `ClipCount`, `LinkedClips` (`ObservableCollection<LinkedClip>`).

### `src/Shotlink.Core/ViewModels/LinkedClip.cs`
- `record LinkedClip(Guid ClipId, string FileName)` — only name today.

### `src/Shotlink.Core/Entities/ShotClip.cs`
- Composite key `ShotId` + `ClipId`, plus `Order` (display order) and `Note`. Navigation
  `FileEntry? FileEntry` and `Shot? Shot`.

### `src/Shotlink.Core/Entities/FileEntry.cs`
- `Id` (Guid), `FileName`, `Duration` (TimeSpan?), `Width`/`Height` (int?), `Codec` (string?),
  `FileSize` (long).

### `src/Shotlink.Desktop/Helpers/MainWindowHelper.cs`
- `StatusSender(Control, out Action<string?>)` — visual-tree walk to the owning `MainWindow` for
  transient status reporting (used by Desktop panes).

### `src/Shotlink.Desktop/Helpers/DisplayConverters.cs`
- `DurationToTextConverter`, `ResolutionToTextConverter` (takes `FileEntry`),
  `FileSizeToTextConverter`, `InverseBooleanConverter`. These live in **Desktop** and cannot be
  referenced from Core.

### `src/Shotlink.Desktop/Views/ShotListPane.axaml` + `.cs`
- The shared shot-list user control (bound to `ShotListViewModel`). Reused verbatim on the
  Transfer left pane.

### `tests/Shotlink.Tests/Helpers/TestDatabase.cs`
- Temp-file SQLite, applies schema via `Migrate()` (carries migration history). Exposes
  `DbContextOptions<ProductionContext> Options`.

## 1. Core changes (new files only — no existing Core file edits beyond composition)

### 1a. NEW `src/Shotlink.Core/ViewModels/TransferClipViewModel.cs`
A per-clip display model (Desktop metadata pre-formatted into strings here, since the
`DisplayConverters` live in Desktop and Core must not reference them).

```csharp
public partial class TransferClipViewModel : BaseViewModel
{
    public Guid ClipId { get; }
    [ObservableProperty] private string _fileName;
    [ObservableProperty] private string _durationText;   // "mm:ss" / "h:mm:ss" / "Unknown"
    [ObservableProperty] private string _resolutionText; // "1920x1080" / "Unknown"
    [ObservableProperty] private string _codecText;      // codec ?? "Unknown"
    [ObservableProperty] private string _fileSizeText;   // human-readable bytes

    public TransferClipViewModel(FileEntry entry) { ... }
}
```
- Constructor reads the `FileEntry` and computes the four display strings using formatting that
  mirrors `DurationToTextConverter` / `FileSizeToTextConverter` (same thresholds/format).
- `ClipId` is stored so a future "copy to folders"/"export EDL" can map back to the DB row.

### 1b. NEW `src/Shotlink.Core/ViewModels/TransferPaneViewModel.cs`
Read-only right-pane view model. Constructor:
`(DbContextOptions<ProductionContext> dbOptions, ILogger<TransferPaneViewModel> logger)`.

Properties:
- `DbOptions` (get/set) — the current active store's options (re-pointed by MainWindowViewModel on
  project change, mirroring `ShotList.DbOptions`).
- `ObservableCollection<TransferClipViewModel> Clips { get; } = new();`
- `[ObservableProperty] bool _isLoading;`
- `[ObservableProperty] bool _hasShot;` — a shot is selected.
- `[ObservableProperty] bool _hasClips;` — clips loaded for the selected shot.
- Derived `ShowNoClipsHint => HasShot && !HasClips` (for the "no clips linked" hint).

Method:
```csharp
public async Task LoadForSelectedShotAsync(ShotItemViewModel? shot)
```
- If `shot is null`: `Clips.Clear(); HasShot = HasClips = false;` (empty state → "Select a shot…").
- Else: set `SelectedShotName = shot.Name; IsLoading = true;` then:
  ```csharp
  await using var context = new ProductionContext(_dbOptions);
  var links = await context.ShotClips
      .Where(sc => sc.ShotId == shot.ShotId)
      .OrderBy(sc => sc.Order)
      .Include(sc => sc.FileEntry)
      .ToListAsync();
  Clips.Clear();
  foreach (var link in links)
      if (link.FileEntry is { } fe) Clips.Add(new TransferClipViewModel(fe));
  HasClips = Clips.Count > 0;
  ```
  Wrap in try/catch: log via `_logger`, and on failure clear clips + set `HasClips=false`
  (do NOT throw — matches `ShotListViewModel`'s no-throw pattern so a DB hiccup can't crash the UI).

### 1c. EDIT `src/Shotlink.Core/ViewModels/MainWindowViewModel.cs`
- Add a read-only composed property: `public TransferPaneViewModel TransferPane { get; }`.
- In the constructor, after composing `ShotList`, add
  `TransferPane = new TransferPaneViewModel(dbOptions, <logger>)` (add an
  `ILogger<TransferPaneViewModel>` ctor param, matching the ShotList/FolderBrowser logger pattern).
- In `OnProjectChanged`, re-point `TransferPane.DbOptions = session?.Options ?? dbOptions` (same
  line that re-points `ShotList`), and call `await TransferPane.LoadForSelectedShotAsync(SelectedShot)`
  so the pane reflects the active store when a project opens/closes.
- Add an `async void` handler subscribed to `ShotList.PropertyChanged` for `SelectedShot`
  (alongside `OnPanelSelectionChanged`): `TransferPane.LoadForSelectedShotAsync(SelectedShot)`.
  Fire-and-forget the async work (the existing `OnProjectChanged` uses `async void` for the same
  reason). Keep it cheap: the query is filtered to one shot and untracked.

## 2. Desktop changes

### 2a. NEW `src/Shotlink.Desktop/Views/TransferClipsPane.axaml` + `.cs`
A `UserControl` bound to `TransferPaneViewModel` (same pattern as `ShotListPane`). Layout:
```
<Border BorderBrush="{DynamicResource SystemControlBorderBrush}" BorderThickness="1" CornerRadius="4" Margin="8">
  <Panel>
    <ListBox ItemsSource="{Binding Clips}" IsVisible="{Binding HasClips}">
      <ListBox.Styles><Style Selector="ListBoxItem"><Setter Property="Padding" Value="8,6"/></Style></ListBox.Styles>
      <ListBox.ItemTemplate>
        <DataTemplate x:DataType="vm:TransferClipViewModel">
          <StackPanel Spacing="4">
            <TextBlock Text="{Binding FileName}" FontWeight="SemiBold" TextWrapping="Wrap" TextTrimming="CharacterEllipsis"/>
            <StackPanel Orientation="Horizontal" Spacing="12" Opacity="0.75">
              <TextBlock Text="{Binding DurationText}"/>
              <TextBlock Text="{Binding ResolutionText}"/>
              <TextBlock Text="{Binding CodecText}"/>
              <TextBlock Text="{Binding FileSizeText}"/>
            </StackPanel>
          </StackPanel>
        </DataTemplate>
      </ListBox.ItemTemplate>
    </ListBox>
    <!-- Empty states -->
    <TextBlock Text="Select a shot to view its clips."
               IsVisible="{Binding HasShot, Converter={StaticResource InverseBoolToVis}}"
               HorizontalAlignment="Center" VerticalAlignment="Center" Opacity="0.6" TextAlignment="Wrap" TextWrapping="Wrap"/>
    <TextBlock Text="No clips linked to this shot."
               IsVisible="{Binding ShowNoClipsHint}"
               HorizontalAlignment="Center" VerticalAlignment="Center" Opacity="0.6"/>
  </Panel>
</Border>
```
- The control declares `InverseBoolToVis` in its `<UserControl.Resources>` (mirrors
  `ShotListPane` which exposes it locally; `ShotListPane` already did this so the shared item
  template resolves it).
- The `.cs` code-behind is a trivial partial of `ShotListPane`'s — just `public TransferClipsPane()`
  with `InitializeComponent()`. No logic needed.

### 2b. EDIT `src/Shotlink.Desktop/MainWindow.axaml` — replace the Transfer `<TabItem>` (lines 489-524)
```xml
<TabItem Header="Transfer"
         IsSelected="{Binding SelectedPage, Converter={StaticResource PageToIsSelectedConverter}, ConverterParameter=Transfer}">
    <Grid ColumnDefinitions="*,Auto,*">
        <!-- LEFT: shared shot list (identical to the Shot page's left pane). -->
        <Grid Grid.Column="0">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>
            <TextBlock Grid.Row="0" Text="Shots" FontSize="16" FontWeight="SemiBold" Margin="8,8,0,0"/>
            <views:ShotListPane Grid.Row="1"
                                DataContext="{Binding DataContext.ShotList, ElementName=RootWindow}"/>
        </Grid>

        <!-- Divider. -->
        <Border Grid.Column="1"
                Width="1"
                VerticalAlignment="Stretch"
                Background="{DynamicResource SystemControlBorderBrush}"/>

        <!-- RIGHT: clips for the selected shot. Mirrors the Link page's right-pane proportions. -->
        <Grid Grid.Column="2" ColumnDefinitions="*" RowDefinitions="Auto,*">
            <!-- Header row: "Clips" title (left) + the two disabled placeholder buttons (right). -->
            <Grid Grid.Row="0" Margin="8">
                <Grid.ColumnDefinitions>
                    <ColumnDefinition Width="*"/>
                    <ColumnDefinition Width="Auto"/>
                </Grid.ColumnDefinitions>
                <TextBlock Grid.Column="0" Text="Clips" FontSize="16" FontWeight="SemiBold"/>
                <StackPanel Grid.Column="1" Orientation="Horizontal" Spacing="8">
                    <Button Content="Export as EDL" Padding="12,4" IsEnabled="False"
                            ToolTip.Tip="Export the linked clips as an Edit Decision List (EDL). Coming soon."/>
                    <Button Content="Copy to Folders" Padding="12,4" IsEnabled="False"
                            ToolTip.Tip="Copy linked clips into folders. Coming soon."/>
                </StackPanel>
            </Grid>
            <!-- Clips list. -->
            <views:TransferClipsPane Grid.Row="1"
                                    DataContext="{Binding DataContext.TransferPane, ElementName=RootWindow}"/>
        </Grid>
    </Grid>
</TabItem>
```
- The left pane is exactly the current Transfer left pane (already works). The right pane is a
  2-row grid: toolbar (title + buttons) above the clips pane. Proportions match the Link page's
  `*, Auto, *` split; the divider sits in the same middle track.
- No new code-behind handlers are required. The buttons are disabled placeholders; if you later wire
  them, add `Click` handlers in `MainWindow.axaml.cs` — but do **not** for this task.

## 3. Tests
NEW `tests/Shotlink.Tests/TransferPaneViewModelTests.cs` (mirror `ShotListViewModelTests` style;
uses `TestDatabase`, `NullLogger`, real `ProductionContext`):
- `LoadForSelectedShotAsync_PopulatesClipsWithMetadata`: seed a shot + two `FileEntry`s with
  distinct `Duration`/`Width`/`Height`/`Codec`/`FileSize`, link both (order 0 and 1), build a
  `ShotItemViewModel` for the shot, call `LoadForSelectedShotAsync`, assert `Clips.Count == 2`,
  order by `Order`, and each `TransferClipViewModel` carries the correct `FileName`, `DurationText`,
  `ResolutionText`, `CodecText`, `FileSizeText`.
- `LoadForSelectedShotAsync_NoClips`: link nothing → `HasClips == false`, `Clips` empty.
- `LoadForSelectedShotAsync_NullShot`: passes null → `HasShot == false`, `Clips` empty.
- `LoadForSelectedShotAsync_Ordered`: verify `Order` ordering (order 1 before order 0).

## 4. Build & verify
- Build: `dotnet build Shotlink.slnx` (expect 0 warnings / 0 errors).
- Test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (expect all pass, incl. new ones).
- Manual: `dotnet run --project src/Shotlink.Desktop`, open a project, link a couple clips to a
  shot, navigate to the Transfer tab, select the shot, confirm the right pane shows the clips with
  duration/resolution/codec/file size, the two buttons are disabled, and the empty-state text
  appears when no shot is selected.

## 5. Media bin export (Transfer page dropdown)

The Transfer page's right-pane toolbar carries an **Export** action. This documents the export
dropdown that ships with the Transfer page.

### 5.1 UI control (`MainWindow.axaml` Transfer tab, lines 524–542)

A single [`DropDownButton`](src/Shotlink.Desktop/MainWindow.axaml:524) named `ExportBtn` in the
right-pane toolbar (Row 1, Grid.Column=1, right-aligned). `IsEnabled` is bound to
`ProjectBar.IsProjectOpen`, so the dropdown is disabled until a project is open:
```xml
<DropDownButton x:Name="ExportBtn" Content="Export" Padding="12,4" MinHeight="0"
   IsEnabled="{Binding ProjectBar.IsProjectOpen}" ToolTip.Tip="Export the project's shots.">
   <DropDownButton.Flyout>
       <MenuFlyout>
           <MenuItem Header="Export to Shotlink Bin Manifest (.json)"
                     Click="OnExportShotlinkBinClicked"/>
           <MenuItem Header="Export to Folder Tree"
                     Click="OnExportFolderTreeClicked"/>
           <Separator/>
           <MenuItem Header="Export to XML" IsEnabled="False"/>
           <MenuItem Header="Export to AAF" IsEnabled="False"/>
           <MenuItem Header="Export to EDL" IsEnabled="False"/>
       </MenuFlyout>
   </DropDownButton.Flyout>
</DropDownButton>
```
- `MenuFlyout` (not `ContextMenu`) per `PROJECT_CONTEXT.md` (AVLN3000).
- **Copy to Folders** remains a separate, standalone `Button` below the dropdown (`CopyToFoldersBtn`,
 `Command="{Binding CopyToFoldersCommand}"`); it is NOT part of the dropdown and is unaffected by
 this export work.

### 5.2 Available formats

| Menu item | Format | Status | Notes |
|-----------|--------|--------|-------|
| Export to Shotlink Bin Manifest (.json) | Custom Shotlink JSON bin manifest | **Implemented** | Recommended primary format. File format. |
| Export to Folder Tree | Per-shot folder tree (clips copied) | **Implemented** | Lowest-risk, Resolve-compatible via "Add Folder to Media Pool". Folder format. |
| Export to XML | — | Disabled placeholder | No XML exporter exists. |
| Export to AAF | AAF | Disabled placeholder | AAF cannot produce shot bins in Resolve without a timeline (see `plans/transfer-aaf-export.md`). |
| Export to EDL | EDL | Disabled placeholder | No EDL exporter exists. |
| (Resolve Bin (.drb)) | Native Resolve bin | Gated stub | Implemented as `ResolveBinExporter`, fails fast with `NotSupportedException`; not shown in the dropdown. See `plans/resolve-drb-export.md`. |

The implemented formats share the format-neutral `IProjectFormatExporter` interface; XML, AAF, and
EDL are never wired because no exporter produces them.

### 5.3 Shot → bin → clip model

Every format consumes the same format-neutral model (`src/Shotlink.Core/Projects/Export/`):
- `ExportableShot` — one shot, emitted as **one bin**. `Name` becomes the bin name; `Order` is the
 per-shot order; `Clips` is the ordered list of linked clips. A shot with zero clips is still
 emitted (empty `Clips`) so empty shots stay reportable.
- `ExportableClip` — one linked `FileEntry`, carrying the resolved absolute path, `IsMissing` flag,
 and metadata (duration, width/height, codec, file size).
- `ExportQuery.LoadShotsAsync` loads this model from the active store: a short-lived
 `ProductionContext`, `AsNoTracking()`, each shot's `ShotClips.OrderBy(Order).Include(FileEntry)`,
 paths resolved via `PathResolver`, shots in creation order, missing media flagged (never skipped).

**No timeline/sequence types exist in the Core model.** The model only describes named bins and the
external media references they point at, so no exporter can accidentally introduce a timeline. This
is the structural guarantee behind the "no timeline" requirement.

### 5.4 Data flow (Desktop drives, Core stays UI-independent)

```
User taps ExportBtn → selects a format (MenuItem.Click)
 → MainWindow.axaml.cs: ExportWithFormatAsync(vm, exporter)
     → save-file dialog (file formats) or folder picker (folder tree) via StorageProvider
     → Task.Run: vm.TransferPane.ExportAsync(exporter, destination, ct)
         → Core: ExportQuery.LoadShotsAsync(DbOptions, ProjectRoot, ct)  → List<ExportableShot>
         → Core: exporter.ExportAsync(shots, destination, ct, progress) → ProjectExportResult
 → MainWindowViewModel.ShowTransientStatus surfaces the summary
```
- `TransferPaneViewModel.AvailableFormats` is populated from `IEnumerable<IProjectFormatExporter>`
 resolved via the injected `IServiceProvider`; the code-behind selects the exporter by type
 (`ShotlinkBinManifestExporter` / `FolderTreeExporter`).
- `TransferPaneViewModel.ExportAsync` runs all DB work on a short-lived `ProductionContext`; missing
 media is reported (count + messages), never fatal; per-item failures logged via `ILogger`.

### 5.5 Manual validation steps
1. Build (`dotnet build Shotlink.slnx`, expect 0 warnings / 0 errors) and run
  (`dotnet run --project src/Shotlink.Desktop`).
2. Open a project; link clips to several shots, including an empty shot and a shot whose media is
  missing/moved.
3. Transfer tab → Export dropdown → **Shotlink Bin Manifest (.json)** → save the file.
4. Inspect the JSON: one bin per shot, correct clip names/paths, `missing` flags correct, **no
  timeline/sequence nodes**.
5. Repeat with **Folder Tree**; verify a per-shot folder tree is written.
6. Confirm the dropdown renders via `MenuFlyout` (no AVLN3000), the disabled items stay disabled,
  and drag-from-clip still works.

## Landmines (from `PROJECT_CONTEXT.md`)
- The right-pane `UserControl` must declare `InverseBoolToVis` in its own `<UserControl.Resources>`
  (the shared `ShotListPane` already does this; replicate it) so the empty-state `IsVisible`
  binding resolves.
- Keep the short-lived `DbContext` pattern: `await using var context = new ProductionContext(_dbOptions)`.
  Never share a context across calls/tasks.
- `TransferPaneViewModel` is a Core type — it must NOT reference anything from
  `Shotlink.Desktop` (no `DisplayConverters`, no `MainWindowHelper`). Pre-format strings in the
  ctor.
- No-throw on DB errors (log + clear), matching `ShotListViewModel`.
- `apply_diff` is unreliable when a file has been touched; prefer `git checkout -- <file>` then
  `write_to_file` the whole file if a targeted diff fails.
