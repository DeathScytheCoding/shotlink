# V1-03 Filter shots by status (multi-select dropdown)

A status filter dropdown to the right of the search box offers **Missing**, **Incomplete**, and **Complete** checkboxes. Any combination is active at once (for example, Missing + Incomplete), and the selection ANDs with the name/notes search. Each option shows its per-filter count (for example, "3 missing · 2 incomplete"). Selecting no option shows all shots.

This replaces the original single-boolean "empty shots only" definition (V1-03 in the earlier roadmap) with an extensible, status-based multi-select. It is a pure client-side filter over the already-loaded `Shots` collection — **no database changes, no migrations, no new services.**

## Acceptance criteria

1. A status filter dropdown sits to the right of the shot-list search box on every page (Shot, Link, Transfer).
2. The dropdown offers three checkboxes: **Missing**, **Incomplete**, **Complete**. Each is a real, independently-toggled checkbox.
3. Any combination of checkboxes is active at once. Selecting Missing and Incomplete shows shots that are Missing OR Incomplete (union of the selected statuses).
4. The status filter ANDs with the name/notes search: a shot is shown only when it matches the search (if a search query is present) **and** its status is among the selected statuses (or no status is selected).
5. Each option shows its per-filter count (for example, "3 missing · 2 incomplete"). Selecting no status shows all shots.
6. Toggling a checkbox immediately re-applies the filter. Linking or unlinking a clip refreshes the filter in place so a shot crossing a status boundary is added/removed from the visible list correctly.
7. The dropdown is consistent across all three pages because the shot list is a single shared pane bound to one `ShotListViewModel`.

## Implementation order (follow this sequence)

1. ViewModel: add the multi-select status filter model and per-filter counts; compose it into `SearchShots()`.
2. ViewModel: re-run the filter after link/unlink in-memory updates (correctness fix).
3. UI: add the dropdown to all three pages' search toolbar row.
4. Tests: filter composition, multi-select, per-filter counts, clear-all, and link/unlink refresh.

## Part 1 — ViewModel (`src/Shotlink.Core/ViewModels/ShotListViewModel.cs`)

### 1a. Add the multi-select status filter model

Add the model to the class, after the existing `SearchQuery` / `FilteredShots` / `HasFilteredShots` / `HasShotsAndNoMatches` block (around lines 68–89). Do not move or delete the search code — compose the status filter alongside it.

Use a `[ObservableProperty]` `ObservableCollection<ShotStatus>` to hold the selected statuses. Derive three boolean flags (one per status) so each dropdown checkbox binds two-way. Derive three per-filter counts.

Suggested shape (adapt names/summaries to taste, keep the existing XML-doc style):

```csharp
/// <summary>
/// Statuses currently selected in the shot-list status filter. Empty means "show all
/// statuses". Bound two-way from the dropdown checkboxes. ANDs with <see cref="SearchQuery"/>.
/// </summary>
[ObservableProperty]
[NotifyPropertyChangedFor(nameof(ShowMissing))]
[NotifyPropertyChangedFor(nameof(ShowIncomplete))]
[NotifyPropertyChangedFor(nameof(ShowComplete))]
[NotifyPropertyChangedFor(nameof(MissingShotCount))]
[NotifyPropertyChangedFor(nameof(IncompleteShotCount))]
[NotifyPropertyChangedFor(nameof(CompleteShotCount))]
private ObservableCollection<ShotStatus> _shotStatusFilters = new();

/// <summary>
/// True when the Missing status is selected in the filter. Bound two-way from the dropdown.
/// </summary>
public bool ShowMissing => _shotStatusFilters.Contains(ShotStatus.Missing);

/// <summary>
/// True when the Incomplete status is selected in the filter. Bound two-way from the dropdown.
/// </summary>
public bool ShowIncomplete => _shotStatusFilters.Contains(ShotStatus.Incomplete);

/// <summary>
/// True when the Complete status is selected in the filter. Bound two-way from the dropdown.
/// </summary>
public bool ShowComplete => _shotStatusFilters.Contains(ShotStatus.Complete);

/// <summary>
/// Number of shots with zero linked clips (Missing). Drives the dropdown's "missing" count.
/// Derived from <see cref="Shots"/>; no INotifyPropertyChanged needed on the setter.
/// </summary>
public int MissingShotCount => Shots.Count(s => s.ClipCount == 0);

/// <summary>
/// Number of shots that are Incomplete (a minimum is set and fewer than that many clips are
/// linked). Drives the dropdown's "incomplete" count.
/// </summary>
public int IncompleteShotCount => Shots.Count(s => s.ClipCount > 0 &&
    s.MinimumClipsWanted is int min && s.ClipCount < min);

/// <summary>
/// Number of shots that are Complete. Drives the dropdown's "complete" count.
/// </summary>
public int CompleteShotCount => Shots.Count(s => ShotStatusCalculator.Calculate(s.ClipCount, s.MinimumClipsWanted) == ShotStatus.Complete);
```

Notes on the status derivation:
- `ShotItemViewModel.ClipCount` is the live clip count. `ShotItemViewModel.MinimumClipsWanted` is the shot's minimum.
- `ShotStatusCalculator.Calculate(clipCount, minimum)` is the single source of truth for status (see `src/Shotlink.Core/Entities/ShotStatusCalculator.cs`). Use it for `CompleteShotCount` to stay consistent with `ShotStatus` semantics.
- `Missing` is `ClipCount == 0` (always). `Incomplete` is a minimum set and `ClipCount < minimum`. `Complete` is otherwise (no minimum with ≥1 clip, or minimum met).
- `ShotStatus` is `Shotlink.Core.Entities.ShotStatus` (imported already via `using Shotlink.Core.Entities;`).

### 1b. Compose the status filter into SearchShots()

Replace the body of `SearchShots()` (lines ~298–318) so it keeps the existing Name/Notes search logic and adds the status predicate. Keep the early-return for an empty search query, but apply the status filter in BOTH branches.

```csharp
[RelayCommand]
private void SearchShots()
{
    var query = (SearchQuery ?? string.Empty).Trim();
    var statusFilters = _shotStatusFilters; // snapshot for consistency during the loop
    FilteredShots.Clear();

    foreach (var shot in Shots)
    {
        // Status filter: keep the shot only if no status is selected, or its status is selected.
        bool statusOk = statusFilters.Count == 0
            || (ShotStatusCalculator.Calculate(shot.ClipCount, shot.MinimumClipsWanted) is ShotStatus st
                && statusFilters.Contains(st));
        if (!statusOk)
            continue;

        // Search filter: keep the shot only when there is no query, or it matches Name/Notes.
        if (query.Length > 0)
        {
            bool nameMatches = (shot.Name ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase);
            bool notesMatches = (shot.Notes ?? string.Empty).Contains(query, StringComparison.OrdinalIgnoreCase);
            if (!nameMatches && !notesMatches)
                continue;
        }

        FilteredShots.Add(shot);
    }
}
```

Key points:
- The status predicate runs first and short-circuits; when no status is selected, every shot passes the status check, so behavior is identical to V1-01 when the dropdown is empty.
- The two filters AND together. This is the composition the acceptance criteria require.

### 1c. Re-run the filter when the selection changes

Add a handler for the filter collection change. Because `ObservableCollection<T>` does not fire `INotifyPropertyChanged` on add/remove, use the collection's own `CollectionChanged` event (subscribed once in the constructor) instead of relying on `On<Prop>Changed`.

In the constructor (around lines 131–140), after the existing field assignments:

```csharp
_shotStatusFilters.CollectionChanged += OnShotStatusFiltersChanged;
```

Add the handler method:

```csharp
private void OnShotStatusFiltersChanged(object? sender, System.Collections.Specialized.NotifyCollectionChangedEventArgs e)
    => SearchShots();
```

This fires on every checkbox toggle (add/remove from the collection) and immediately re-applies the filter.

> Do NOT rely on `partial void OnShotStatusFiltersChanged(...)` for add/remove — the CommunityToolkit source generator fires that only when the property reference itself changes, not when an `ObservableCollection` it wraps mutates. Use the collection-level `CollectionChanged` event.

### 1d. Re-run the filter after link/unlink (correctness fix)

`LinkClipToShotAsync` (around line 377) and `UnlinkClipFromShotAsync` (around line 428) update the in-memory `ShotItemViewModel` (`ClipCount`, `Status`, `LinkedClips`) directly but do NOT re-run `SearchShots()`. Right now, if a status filter is active and you link/unlink a clip that moves a shot across a status boundary, that shot stays stuck in or out of the visible list.

At the end of the in-memory update in each method (after `shotVm.ClipCount = newCount; shotVm.Status = ...`), add:

```csharp
SearchShots();
```

Place it inside the `if (shotVm is not null)` block, right after the in-place mutation, so the visible list refreshes only when the shot actually exists in the collection. This keeps the filter consistent without touching the database.

## Part 2 — UI dropdown (all three pages)

### 2a. Add a DropDownButton to the right of the search box

The search TextBox is duplicated verbatim in each page's toolbar row (`Grid.Row="1"`). Add a `DropDownButton` immediately to the right of each TextBox. All three pages must get the same control so the dropdown is consistent everywhere (the shot list is one shared pane bound to one ViewModel).

Reuse the exact `DropDownButton` + `MenuFlyout` + checkbox pattern already used in the title bar (`_Show Media Files`, `Show _Shots` at `src/Shotlink.Desktop/MainWindow.axaml:172-185`). The dropdown content is three checkboxes bound two-way to the derived flags:

```xml
<DropDownButton Margin="0,0,8,0"
                Padding="8,4"
                MinHeight="0"
                ToolTip.Tip="Filter shots by status. Multiple selections are combined.">
    <DropDownButton.Content>
        <TextBlock>
            <TextBlock.Text>
                <MultiBinding StringFormat="{}{0} missing · {1} incomplete · {2} complete">
                    <Binding Path="ShotList.MissingShotCount"/>
                    <Binding Path="ShotList.IncompleteShotCount"/>
                    <Binding Path="ShotList.CompleteShotCount"/>
                </MultiBinding>
            </TextBlock.Text>
        </TextBlock>
    </DropDownButton.Content>
    <DropDownButton.Flyout>
        <MenuFlyout>
            <MenuItem Header="Missing"
                      ToggleType="CheckBox"
                      IsChecked="{Binding ShotList.ShowMissing, Mode=TwoWay}"/>
            <MenuItem Header="Incomplete"
                      ToggleType="CheckBox"
                      IsChecked="{Binding ShotList.ShowIncomplete, Mode=TwoWay}"/>
            <MenuItem Header="Complete"
                      ToggleType="CheckBox"
                      IsChecked="{Binding ShotList.ShowComplete, Mode=TwoWay}"/>
        </MenuFlyout>
    </DropDownButton.Flyout>
</DropDownButton>
```

Binding target: the search TextBox on each page binds to `{Binding DataContext.ShotList.SearchQuery, ElementName=RootWindow}` (or its simplified form). Bind the dropdown to the same `ShotList` scope so the `Path="ShotList.MissingShotCount"` style resolves. Use whichever binding form the adjacent TextBox already uses on that page — the dropdown must resolve to the same `ShotListViewModel`.

Placement: a `StackPanel Orientation="Horizontal"` that wraps the existing TextBox and the new `DropDownButton`, or add the `DropDownButton` as a sibling in the same toolbar row. Keep the search TextBox's existing `Margin="8,0,8,6"` and add a small right margin to the dropdown so it does not touch the window edge.

### 2b. Edit all three page layouts

1. **Shot page** (`src/Shotlink.Desktop/MainWindow.axaml:348-374`): the left pane `Grid.RowDefinitions="Auto,Auto,*"`, search TextBox at `Grid.Row="1"`. Add the dropdown in the same toolbar row.
2. **Link page** (`src/Shotlink.Desktop/MainWindow.axaml:486-503`): the right pane `ColumnDefinitions="*" RowDefinitions="Auto,Auto,*"`, search TextBox at `Grid.Row="1"`. Add the dropdown in the same toolbar row.
3. **Transfer page** (`src/Shotlink.Desktop/MainWindow.axaml:570-583`): the left pane `ColumnDefinitions="*" RowDefinitions="Auto,Auto,*"`, search TextBox at `Grid.Row="1"`. Add the dropdown in the same toolbar row.

The three edits are otherwise identical in intent; the surrounding grids differ slightly, so match each page's existing structure rather than copying one block verbatim.

## Part 3 — Tests

Add tests to `tests/Shotlink.Tests/ShotListViewModelSearchTests.cs` (a partial class `ShotListViewModelTests`; use the `Create()` helper in `ShotListViewModelTests.cs`). Follow the existing conventions: build shots in a `ProductionContext` via `db.Options`, call `vm.LoadShotsAsync()`, then assert on `vm.FilteredShots`.

1. **Status filter matches single status.** Three shots (Missing, Incomplete, Complete). Set `_shotStatusFilters` = [Missing]. Assert `FilteredShots` contains only the Missing shot.
2. **Multi-select union.** Set `_shotStatusFilters` = [Missing, Incomplete]. Assert `FilteredShots` contains exactly those two (not Complete).
3. **ANDs with search.** Three shots; one Missing shot named "Alpha", one Complete shot named "Beta". Set search query "beta" and status filter [Complete]. Assert only "Beta" shows. Then set status filter [Missing] (no Missing match for "beta") and assert the list is empty — the AND rejects it.
4. **Empty filter shows all.** With three shots and an empty `_shotStatusFilters`, assert `FilteredShots` has all three in stored order.
5. **Per-filter counts.** Assert `MissingShotCount`, `IncompleteShotCount`, `CompleteShotCount` match the expected counts for the arranged shots.
6. **Toggle re-applies filter.** Arrange two Missing and one Complete. Activate Complete, assert only Complete shows. Then clear the filter (empty collection), assert all three show again.
7. **Link refreshes active filter.** Arrange one Missing shot. Activate the Missing filter (only it shows). Link a clip to it so it becomes Complete. Assert the Missing filter now excludes the shot (the shot leaves the visible list) and `CompleteShotCount` reflects the change. This is the correctness fix from Part 1d.

Use the same helper shape as the existing search tests (see `ClearingQuery_RestoresFullListAndOrder` for the arrange/act/assert pattern).

## Verification

1. Build: `dotnet build Shotlink.slnx`. Expect 0 errors. Watch for the 2 pre-existing AVLN3001 warnings (unrelated to this change) — do not add new warnings.
2. Test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj`. Expect 233/233 tests passing (baseline). The 7 new tests bring the suite to 240/240.
3. Manual check on Windows: open a project with shots in each status, open the dropdown on all three pages, toggle combinations, type a search query alongside a status filter, link/unlink a clip while a status filter is active, and confirm the visible list updates.

## Open concerns (verify during implementation)

- **Binding form:** confirm the exact `ShotList` binding form each page's search TextBox already uses (the codebase shows two variants — `{Binding DataContext.ShotList.SearchQuery, ElementName=RootWindow}` and a simplified `{Binding SearchQuery}` after a `DataContext` is set on the control). Bind the dropdown to whatever the adjacent TextBox resolves to on that page.
- **`ShotStatus` import:** `ShotStatus` lives in `Shotlink.Core.Entities`, already imported in `ShotListViewModel.cs`. Confirm the test project can reference it (it references `Shotlink.Core`, so it can).
- **Count formatting:** the `MultiBinding StringFormat` uses "·" (middle dot). Verify it renders on the target Windows font (Inter/WorkSans). If the glyph is unavailable, fall back to a plain "-" or "x".
- **No DB impact:** this is purely client-side. Do not touch migrations, `ProductionContext`, or the DB init strategy. If anything in the pull looks like it needs a schema change, stop — that is out of scope.
