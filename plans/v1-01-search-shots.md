# V1-01 Search shots by name and notes (+ search-box + button relocation)

> Backlog: [`PROJECT-PLANNING-KEEP/shotlink-kanban.md`](../../PROJECT-PLANNING-KEEP/shotlink-kanban.md:11) · [`PROJECT-PLANNING-KEEP/shotlink-roadmap.md`](../../PROJECT-PLANNING-KEEP/shotlink-roadmap.md:37)
> Status: **Planned for 1.0** (bundled with a UX redesign: all page action buttons move to a bottom toolbar below the panes; the search box moves to the top-right above the shot pane; the Link page's inline shot list is unified onto the shared `ShotListPane`).

## Acceptance criteria

1. Typing a query filters the shot list in place **without changing stored order**; clearing the query restores the full list. Matching is **case-insensitive** and matches against **both the shot name and the notes**.
2. The search box appears on **every page that shows a shot list** (Shot, Link, Transfer), **right-aligned above the shot pane**. All three pages use the shared `ShotListPane`, so search is added once and applies everywhere.
3. When shots exist but none match the query, the pane shows **"No shots found."** (distinct from the initial "No shots yet." empty state).
4. **Every page's main action buttons sit in a bottom toolbar right below the panes** (right-aligned). The search box sits at the top-right above the shot pane.

No new entities, migrations, or DB changes. Search is a pure client-side filter over already-loaded rows.

> **Key layout principle:** each page grid gains a bottom row (`RowDefinitions="*,Auto"`) whose `Auto` row is the shared bottom toolbar. The panes occupy the star row above it. Column widths and the Link-page seam column are unchanged — only a new bottom row is added. The Link page's inline shot list is replaced by the shared `ShotListPane`, so there is now exactly **one** shot-list item template.

---

## Implementation order (follow this sequence)

1. **Unify the Link page on the shared `ShotListPane`** (Part 0) — replace the Link page's inline ListBox with `<views:ShotListPane>`, dropping the duplicate template.
2. **VERIFY the unified pane** — navigate to the Shot, Link, and Transfer pages; confirm linked clips show only on the Link page, selection is shared across pages, and nothing regressed. Do NOT continue until this passes.
3. **Relocate all page buttons to the bottom toolbar** (Part 3) — move every page's action buttons below the panes.
4. **VERIFY the relocated buttons** — click Add, Import, Add Video Files, Refresh, Add Shot, Edit Shot, Export, Copy to Folders. Do NOT continue until each still fires.
5. **ViewModel search** (Part 1) — build Core.
6. **Tests** (Part 4) — run tests.
7. **Search box UI** (Part 2) — edit the shared `ShotListPane` only; all three pages pick it up.
8. **Full build + test + UI pass** (Part 4 verification).
---

## Part 0 — Unify the Link page on the shared pane (DO THIS FIRST)

The Link page currently has an inline `<ListBox>` copy of the shot list (an older pre-extraction duplicate). Replacing it with the shared `ShotListPane` removes template drift and is the single structural change that makes all three pages share one template. The one behavioral difference — linked-clip visibility — is already reconciled by the `ShowLinkedClips` flag (`MainWindowViewModel.ShowLinkedClips` is `true` only on the Link page), so the shared pane behaves correctly on the Link page without any flag change.

### 0a. Replace the Link page shot-list block (`MainWindow.axaml:500-584`)

Find the entire `<Grid Grid.Column="2" ...>...</Grid>` block (lines 500-584) — the Shot list Grid with its `RowDefinitions="Auto,Auto,*"`, the Add/Edit Shot toolbar, and the inline `GlassCard`/`ListBox` — and replace it with:

```xml
<Grid Grid.Column="2" ColumnDefinitions="*" RowDefinitions="Auto,*" Margin="8">
    <TextBlock Grid.Row="0" Text="Shots" FontSize="16" FontWeight="SemiBold" Margin="8,0,8,4"/>

    <!-- Shot list: SHARED pane (Part 0). Carries its own search box (Part 2), its linked-clip
         visibility (gated by ShotList.ShowLinkedClips, true only on the Link page), its empty
         states, and its per-clip unlink handler. Replaces the previous inline ListBox copy, so
         there is now exactly one shot-list item template. The pane declares its own StatusBadge
         and InverseBoolToVis locally, so it needs no window-level resource. -->
    <views:ShotListPane Grid.Row="1"
        DataContext="{Binding DataContext.ShotList, ElementName=RootWindow}"/>
</Grid>
```

After this replacement the Link page's `<Grid ColumnDefinitions="*,Auto,*">` (line 417) is unchanged; only the right-pane inner Grid changes from `Auto,Auto,*` to `Auto,*` (title + list).

### 0b. Verify (do NOT skip)

Run the app (or, if building the whole app is slow, just the Desktop project) and:

- Navigate to **Shot**, **Link**, **Transfer** pages.
- On the **Link page**, linked clips appear under each shot row (as they do today).
- On the **Shot** and **Transfer** pages, linked clips are hidden.
- Selecting a shot on any page updates the selection on the others (they share the pane / `ShotList.SelectedShot`).
- Confirm the per-clip unlink still works on the Link page (the shared pane's `OnUnlinkClipClicked` in `ShotListPane.axaml.cs` handles it — the handler walks the visual tree, so it works regardless of which page hosts the pane).

If any of these regress, fix before proceeding.

---

## Part 1 — ViewModel (`src/Shotlink.Core/ViewModels/ShotListViewModel.cs`)

Core invariant: **Core must not reference Avalonia.** All search logic lives here. No DB query changes — filtering is over the in-memory `Shots`.

### 1a. Add fields and properties

Add these members to the `ShotListViewModel` partial class (place near the existing `Shots` property at line 60):

```csharp
/// <summary>
/// Live text of the shot-list search box. Bound two-way from the UI. When null or empty the
/// shot list shows all shots; otherwise <see cref="FilteredShots"/> is a case-insensitive
/// filter over <see cref="Shots"/> matching Name or Notes. Stored order (CreatedAt) is preserved.
/// </summary>
[ObservableProperty]
[NotifyPropertyChangedFor(nameof(HasFilteredShots))]
private string _searchQuery = string.Empty;

/// <summary>
/// The shots currently displayed after applying <see cref="SearchQuery"/>. This is the
/// collection the UI ListBox binds to (not <see cref="Shots"/>), so filtering never mutates
/// the loaded collection or its order.
/// </summary>
public ObservableCollection<ShotItemViewModel> FilteredShots { get; } = new();

/// <summary>
/// True when at least one shot survives the current search filter. Drives the
/// "No shots found." empty state. Derived from <see cref="FilteredShots"/>.
/// </summary>
public bool HasFilteredShots => FilteredShots.Count > 0;

/// <summary>
/// True when shots exist but none match the current search. Drives the "No shots found." state.
/// </summary>
public bool HasShotsAndNoMatches => HasShots && FilteredShots.Count == 0;
```

### 1b. Add the search-rebuild relay command

```csharp
/// <summary>
/// Rebuilds <see cref="FilteredShots"/> from <see cref="Shots"/> using <see cref="SearchQuery"/>.
/// Case-insensitive match on Name or Notes; null/empty query keeps every shot. Stored order
/// (CreatedAt) is preserved. Called on every SearchQuery change and after every load.
/// </summary>
[RelayCommand]
private void SearchShots()
{
    var query = (SearchQuery ?? string.Empty).Trim();
    FilteredShots.Clear();
    if (query.Length == 0)
    {
        foreach (var shot in Shots)
            FilteredShots.Add(shot);
        return;
    }

    foreach (var shot in Shots)
    {
        if ((shot.Name ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase) ||
            (shot.Notes ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase))
        {
            FilteredShots.Add(shot);
        }
    }
}
```

> `ObservableCollection<T>.Clear()` raises `CollectionChanged`, which raises `PropertyChanged` for `FilteredShots`, so `HasFilteredShots` re-evaluates automatically. No manual `OnPropertyChanged` needed.

### 1c. Trigger the search when the query changes

```csharp
partial void OnSearchQueryChanged(string? oldValue, string? newValue) => SearchShots();
```

### 1d. Call the search after load and on clear

- In `LoadShotsAsync`, right after the `foreach` that adds shots to `Shots` (lines 188-195) and before `HasShots = ...` (line 197), add:
  ```csharp
  SearchShots();
  ```
- In `DisposeRows()` (line ~254), after `Shots.Clear();` add:
  ```csharp
  FilteredShots.Clear();
  ```

### 1e. Verify no other spots repopulate `Shots`

`CreateShotAsync` (~418), `ImportShotsFromCsvAsync` (~494), `LinkClipToShotAsync`/`UnlinkClipFromShotAsync`/`UpdateShotAsync`/`DeleteShotAsync` mutate the in-memory VM in place and do NOT rebuild the whole list, so they need no search call. Only `LoadShotsAsync` and the query-change event rebuild `FilteredShots`.

---

## Part 2 — Search box UI (shared pane only)

Because Part 0 unified all three pages onto the shared `ShotListPane`, **Part 2 edits exactly one file** and the search box + "No shots found." state appear on the Shot, Link, and Transfer pages at once. The search box is **right-aligned** at the top of the pane.

### 2a. Shared pane (`src/Shotlink.Desktop/Views/ShotListPane.axaml`)

Replace the entire `<controls:GlassCard>...</controls:GlassCard>` block (lines 31-107) with this. Key changes: search `TextBox` is **right-aligned** at the top, `ListBox` binds to `FilteredShots`, and a "No shots found." `TextBlock` is added.

```xml
<controls:GlassCard>
    <Border BorderThickness="0" CornerRadius="0">
        <Panel>
            <!-- Search box: right-aligned at the top of the shot list. -->
            <TextBox Margin="8,8,8,4"
                     HorizontalAlignment="Right"
                     PlaceholderText="Search shots…"
                     Text="{Binding SearchQuery, Mode=TwoWay}"/>

            <!-- Shot list: binds to FilteredShots, not Shots. -->
            <ListBox ItemsSource="{Binding FilteredShots}"
                     SelectedItem="{Binding SelectedShot, Mode=TwoWay}">
                <ListBox.Styles>
                    <Style Selector="ListBoxItem">
                        <Setter Property="Padding" Value="8,6"/>
                    </Style>
                </ListBox.Styles>
                <ListBox.ItemTemplate>
                    <DataTemplate x:DataType="vm:ShotItemViewModel">
                        <StackPanel Spacing="4">
                            <TextBlock Text="{Binding Name}" FontWeight="SemiBold"/>
                            <TextBlock Text="{Binding Notes}"
                                       FontSize="12"
                                       Opacity="0.75"
                                       TextWrapping="Wrap"
                                       IsVisible="{Binding HasNotes}"/>
                            <StackPanel Orientation="Horizontal" Spacing="8">
                                <Border CornerRadius="9" Padding="6,2"
                                        Background="{Binding Status, Converter={StaticResource StatusBadge}}"
                                        VerticalAlignment="Center">
                                    <TextBlock Text="{Binding Status}" FontSize="10" Foreground="White" HorizontalAlignment="Center"/>
                                </Border>
                                <TextBlock Text="{Binding ClipCount, StringFormat='{}{0} clip(s)'}" Opacity="0.7" VerticalAlignment="Center"/>
                                <TextBlock Text="{Binding MinimumClipsWanted, StringFormat='Min {}{0}'}"
                                           FontSize="11" Opacity="0.75" VerticalAlignment="Center"
                                           IsVisible="{Binding HasMinimum}"/>
                            </StackPanel>

                            <!-- Linked clips with per-clip unlink. Hidden on the transfer and
                                 shot pages via the ShowLinkedClips flag; kept on the link page. -->
                            <ItemsControl ItemsSource="{Binding LinkedClips}"
                                           IsVisible="{Binding ShowLinkedClips}">
                                <ItemsControl.ItemTemplate>
                                    <DataTemplate x:DataType="vm:LinkedClip">
                                        <StackPanel Orientation="Horizontal" Spacing="8" Margin="0,2">
                                            <TextBlock Text="{Binding FileName}" Opacity="0.9" VerticalAlignment="Center"/>
                                            <Button Classes="Unlink" Padding="0" Width="24" Height="24"
                                                    VerticalAlignment="Center"
                                                    ToolTip.Tip="Unlink this clip from the shot"
                                                    Click="OnUnlinkClipClicked"
                                                    PointerEntered="OnUnlinkPointerEntered"
                                                    PointerExited="OnUnlinkPointerExited">
                                                <Button.Content>
                                                    <Path x:Name="UnlinkMark" Stretch="Uniform"
                                                          Width="12" Height="12"
                                                          Stroke="White"
                                                          StrokeThickness="1.5">
                                                        <Path.Data>
                                                            <GeometryGroup>
                                                                <LineGeometry StartPoint="2,2" EndPoint="10,10"/>
                                                                <LineGeometry StartPoint="10,2" EndPoint="2,10"/>
                                                            </GeometryGroup>
                                                        </Path.Data>
                                                    </Path>
                                                </Button.Content>
                                            </Button>
                                        </StackPanel>
                                    </DataTemplate>
                                </ItemsControl.ItemTemplate>
                            </ItemsControl>
                        </StackPanel>
                    </DataTemplate>
                </ListBox.ItemTemplate>
            </ListBox>

            <!-- Empty state: no shots loaded at all -->
            <TextBlock Text="No shots yet."
                       IsVisible="{Binding HasShots, Converter={StaticResource InverseBoolToVis}}"
                       HorizontalAlignment="Center"
                       VerticalAlignment="Center"
                       Opacity="0.6"/>

            <!-- Empty state: shots loaded but none match the search -->
            <TextBlock Text="No shots found."
                       IsVisible="{Binding HasShotsAndNoMatches}"
                       HorizontalAlignment="Center"
                       VerticalAlignment="Center"
                       Opacity="0.6"/>
        </Panel>
    </Border>
</controls:GlassCard>
```

> The shared pane declares `InverseBoolToVis` and `StatusBadge` locally in `<UserControl.Resources>` (lines 21-29), so both resolve here regardless of host page. No window-level resource is needed.

---

## Part 3 — Button relocation (all three pages)

Each page grid gains a bottom row (`RowDefinitions="*,Auto"`) whose `Auto` row is the shared bottom toolbar (buttons right-aligned). Panes stay in the star row. Column widths and the Link-page seam column are unchanged.

### 3a. Shot page (`MainWindow.axaml:340-403`)

Change the outer grid from `<Grid ColumnDefinitions="*,*">` (line 344) to `<Grid RowDefinitions="*,Auto" ColumnDefinitions="*,*">`.

The inner left pane changes `RowDefinitions` from `Auto,Auto,*` (lines 349-353) to `Auto,*` (title, list — toolbar removed). Move the Add/Import buttons into the new bottom toolbar.

```xml
<TabItem x:Name="ShotNavItem" ...>
    <Grid RowDefinitions="*,Auto" ColumnDefinitions="*,*">

        <!-- LEFT: shot list -->
        <Grid Grid.Column="0" Margin="8">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>
            <TextBlock Grid.Row="0" Text="Shots" FontSize="16" FontWeight="SemiBold" Margin="8,0,8,4"/>
            <!-- Shot list carries its own search box (ShotListPane, Part 2a) -->
            <views:ShotListPane Grid.Row="1" Margin="0,4,0,0"
                DataContext="{Binding DataContext.ShotList, ElementName=RootWindow}"/>
        </Grid>

        <!-- RIGHT: shot editor -->
        <views:ShotEditorPane Grid.Column="1" Margin="8"
            DataContext="{Binding DataContext.ShotList, ElementName=RootWindow}"/>

        <!-- Bottom toolbar: moved Add/Import buttons (right-aligned) -->
        <StackPanel Grid.Row="1" Orientation="Horizontal" HorizontalAlignment="Right" Spacing="8" Margin="8">
            <Button x:Name="AddShotButton" Content="Add" Padding="12,4" Click="OnAddShotClicked"
                    IsEnabled="{Binding ProjectBar.IsProjectOpen}" ToolTip.Tip="Create a new shot."/>
            <DropDownButton x:Name="ImportButton" Content="Import" Padding="12,4" MinHeight="0"
                    IsEnabled="{Binding ProjectBar.IsProjectOpen}" ToolTip.Tip="Import shots from a file.">
                <DropDownButton.Flyout>
                    <MenuFlyout>
                        <MenuItem x:Name="ImportCsvMenuItem" Header="CSV…" Click="OnImportCsvClicked"/>
                    </MenuFlyout>
                </DropDownButton.Flyout>
            </DropDownButton>
        </StackPanel>
    </Grid>
</TabItem>
```

### 3b. Link page (`MainWindow.axaml:405-599`)

Change the outer grid from `<Grid ColumnDefinitions="*,Auto,*">` (line 417) to `<Grid RowDefinitions="*,Auto" ColumnDefinitions="*,Auto,*">`.

- **Media pane** (Grid.Column implicit 0): `RowDefinitions` from `Auto,Auto,*` (line 422) to `Auto,*` (title, list — toolbar removed).
- **Shot list pane** (Grid.Column="2"): `RowDefinitions` from `Auto,Auto,*` (line 500) to `Auto,*` (title, list — toolbar removed). The inline ListBox is gone; it is now the shared pane (Part 0).
- **Link Clip button** (Grid.Column="1"): stays in the star row (implicit Grid.Row="0). It is a contextual seam action, not a page action, so it stays where it is.
- **Bottom toolbar**: move ALL page action buttons here — the media buttons (Add Video Files/Refresh) AND the shot buttons (+ Add Shot/Edit Shot), right-aligned, grouped with a separator.

```xml
<TabItem Header="Link" ...>
    <Grid RowDefinitions="*,Auto" ColumnDefinitions="*,Auto,*">

        <!-- LEFT: media -->
        <Grid ColumnDefinitions="*" RowDefinitions="Auto,*" Margin="8">
            <TextBlock Grid.Row="0" Text="Media Files" FontSize="16" FontWeight="SemiBold" Margin="8,0,8,4"/>
            <desktopcontrols:GlassCard Grid.Row="1" Margin="0,4,0,0">
                ... (media list unchanged) ...
            </desktopcontrols:GlassCard>
        </Grid>

        <!-- MIDDLE: Link Clip button (stays in the star row) -->
        <Button Grid.Column="1" HorizontalAlignment="Center" VerticalAlignment="Center" Margin="8,0"
                Content="Link Clip" Padding="8,6" IsEnabled="{Binding CanLinkClip}"
                Command="{Binding LinkClipCommand}"
                ToolTip.Tip="Select a media file on the left and a shot on the right, then press this button to link them."/>

        <!-- RIGHT: shot list (shared pane, Part 0) -->
        <Grid Grid.Column="2" ColumnDefinitions="*" RowDefinitions="Auto,*" Margin="8">
            <TextBlock Grid.Row="0" Text="Shots" FontSize="16" FontWeight="SemiBold" Margin="8,0,8,4"/>
            <views:ShotListPane Grid.Row="1"
                DataContext="{Binding DataContext.ShotList, ElementName=RootWindow}"/>
        </Grid>

        <!-- Bottom toolbar: moved buttons (right-aligned) -->
        <StackPanel Grid.Row="1" Orientation="Horizontal" HorizontalAlignment="Right" Spacing="8" Margin="8">
            <Button Content="Add Video Files…" Padding="12,4" Click="OnAddVideoFilesClicked"
                    IsEnabled="{Binding ProjectBar.IsProjectOpen}"/>
            <Button Content="Refresh" Padding="12,4" ToolTip.Tip="Re-read media metadata for files already in this project."
                    Click="OnRefreshMetadataClicked" IsEnabled="{Binding ProjectBar.IsProjectOpen}"/>
            <Separator/>
            <Button Content="+ Add Shot" Padding="12,4" Click="OnAddShotClicked"
                    IsEnabled="{Binding ProjectBar.IsProjectOpen}"/>
            <Button Content="Edit Shot" Padding="12,4" IsEnabled="{Binding CanEditShot}" Click="OnEditShotClicked"/>
        </StackPanel>
    </Grid>
</TabItem>
```

### 3c. Transfer page (`MainWindow.axaml:602-669`)

Change the outer grid from `<Grid ColumnDefinitions="*,*">` (line 612) to `<Grid RowDefinitions="*,Auto" ColumnDefinitions="*,*">`.

- **Shot list** (Grid.Column="0"): unchanged structure (shared `ShotListPane` carries the search box).
- **Clips pane** (Grid.Column="1"): `RowDefinitions` from `Auto,Auto,*` (line 631) to `Auto,*` (title, list — Export/Copy-to-Folders toolbar removed).
- **Bottom toolbar**: move the Export/Copy-to-Folders buttons here, right-aligned.

```xml
<TabItem x:Name="TransferNavItem" ...>
    <Grid RowDefinitions="*,Auto" ColumnDefinitions="*,*">

        <!-- LEFT: shot list (shared pane carries the search box) -->
        <Grid ColumnDefinitions="*" RowDefinitions="Auto,*" Margin="8">
            <TextBlock Grid.Row="0" Text="Shots" FontSize="16" FontWeight="SemiBold" Margin="8,0,8,4"/>
            <views:ShotListPane Grid.Row="1"
                DataContext="{Binding DataContext.ShotList, ElementName=RootWindow}"/>
        </Grid>

        <!-- RIGHT: clips -->
        <Grid Grid.Column="1" ColumnDefinitions="*" RowDefinitions="Auto,*" Margin="8">
            <TextBlock Grid.Row="0" Text="Clips" FontSize="16" FontWeight="SemiBold"
                       HorizontalAlignment="Right" Margin="8,0,8,4"/>
            <views:TransferClipsPane x:Name="TransferClipsPane" Grid.Row="1"
                Opacity="0"
                DataContext="{Binding DataContext.TransferPane, ElementName=RootWindow}"/>
        </Grid>

        <!-- Bottom toolbar: moved Export/Copy-to-Folders buttons (right-aligned) -->
        <StackPanel Grid.Row="1" Orientation="Horizontal" HorizontalAlignment="Right" Spacing="8" Margin="8">
            <DropDownButton x:Name="ExportBtn" Content="Export" Padding="12,4" MinHeight="0"
                    IsEnabled="{Binding ProjectBar.IsProjectOpen}" ToolTip.Tip="Export the project's shots.">
                <DropDownButton.Flyout>
                    <MenuFlyout>
                        <MenuItem Header="Export to Shotlink Bin Manifest (.json)" Click="OnExportShotlinkBinClicked"/>
                        <Separator/>
                        <MenuItem Header="Export to XML" IsEnabled="False"/>
                        <MenuItem Header="Export to AAF" IsEnabled="False"/>
                        <MenuItem Header="Export to EDL" IsEnabled="False"/>
                        <MenuItem Header="Resolve Bins (.drb)" IsEnabled="False"/>
                    </MenuFlyout>
                </DropDownButton.Flyout>
            </DropDownButton>
            <Button x:Name="CopyToFoldersBtn" Content="Copy to Folders" Padding="12,4"
                    ToolTip.Tip="Copy linked clips into folders, one per shot."
                    Command="{Binding CopyToFoldersCommand}"/>
        </StackPanel>
    </Grid>
</TabItem>
```

> After Part 3: buttons sit below the panes; column widths, the Link Clip seam column, and pane rim alignment are intact.

---

## Part 4 — Tests

Add tests to [`tests/Shotlink.Tests/ShotListViewModelTests.cs`](tests/Shotlink.Tests/ShotListViewModelTests.cs), following the existing `Create()` helper pattern (creates `TestDatabase` + `ShotListViewModel`).

- **Search matches name case-insensitively.** Load two shots (e.g. "Aerial Intro", "Interior Dialogue"); set `vm.SearchQuery = "aerial"`; assert `vm.FilteredShots.Count == 1` and it is "Aerial Intro".
- **Search matches notes.** A shot with no name-but-notes match (or a shot whose only match is in Notes) is returned.
- **Search matches either name OR notes.** Query hits a shot whose Name doesn't contain it but Notes does.
- **Clearing restores full list.** After filtering, set `vm.SearchQuery = string.Empty`; assert `vm.FilteredShots.Count` equals the loaded count and order is unchanged.
- **Stored order preserved.** Shots loaded out of query order (by `CreatedAt`); filtering keeps the `CreatedAt` order in `FilteredShots`.
- **No matches → `HasShotsAndNoMatches` true, `FilteredShots` empty.** Query that matches nothing: `vm.HasShotsAndNoMatches` is `true`, `vm.FilteredShots.Count == 0`, while `vm.HasShots` is still `true`.
- **Empty list → `HasShotsAndNoMatches` false.** With no shots loaded, querying returns `HasShotsAndNoMatches == false` (so "No shots yet." shows, not "No shots found.").

Run: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`.

---

## Verification

1. After Part 0: all three pages share one pane; linked clips only on Link page; selection shared.
2. After Part 3: every page's buttons are in the bottom toolbar and each still fires (click Add, Import, Add Video Files, Refresh, Add Shot, Edit Shot, Export, Copy to Folders).
3. After Part 2: search box on all three pages, right-aligned; filters in place; "No shots found." appears when nothing matches; "No shots yet." appears when the list is empty.
4. Full build: `dotnet build Shotlink.slnx`. Full test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (baseline 205/205). Manual UI pass across all three pages.
---

## Open concern (verify during implementation)

All three shot-list surfaces now use the shared `ShotListPane`, so Part 2 alone adds search to Shot + Transfer + Link. Confirm no other `{Binding Shots}` or `{Binding ShotList.Shots}` shot-list bindings exist elsewhere before declaring done (searches for `ItemsSource` over shot collections). The shared pane's local `StatusBadge`/`InverseBoolToVis` declarations make the Link page's previous window-level resource reliance moot.
