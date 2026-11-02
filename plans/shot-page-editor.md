# Plan: Shot Page — Add / Import buttons + selection-driven shot editor (FINAL)

Scope: **UI-only composition in `Shotlink.Desktop`.** No new Core view models, no database schema, no migrations, no persistence changes. The editor reads/writes the *existing* shot fields (`Name`, `Notes`, `MinimumClipsWanted`) through the existing `ShotListViewModel.UpdateShotAsync`.

## Resolved decisions

| # | Decision | Answer |
|---|----------|--------|
| D1 | Right-pane editing model | **Edit-only** — a shot must be selected to populate the editor; creation happens only via the Add button/dialog. |
| D4 | Import button state | **Rendered but disabled**, tooltip "Coming soon". |
| D5 | Editor fields | Exactly **Name, Notes, Minimum Clips**; reuse `UpdateShotAsync`. |
| D6 | Empty-state (no shot selected) | Centered placeholder: "Select a shot to edit its details." |
| D7 | Selection behavior | **Populated once on selection**; Save commits a batch update (NOT live-bound). |
| D8 | Save button | Enabled **only when a shot is selected**; **Cancel** button included. |
| D9 | `CanSaveEditor` state location | On **`ShotListViewModel`** (testable, UI-agnostic). |
| D10 | Tests | **None** — purely UI composition, no new Core contract. |

## Files to change / create

| File | Action |
|------|--------|
| `src/Shotlink.Core/ViewModels/ShotListViewModel.cs` | Edit — add `CanSaveEditor` + attribute. |
| `src/Shotlink.Desktop/Views/ShotEditorPane.axaml` | **Create** — the editor user control. |
| `src/Shotlink.Desktop/Views/ShotEditorPane.axaml.cs` | **Create** — selection population, Save, Cancel, error validation. |
| `src/Shotlink.Desktop/MainWindow.axaml` | Edit — restructure the Shot `<TabItem>` (title + Add/Import, replace placeholder editor with `ShotEditorPane`). |

---

## 1. `ShotListViewModel` — add `CanSaveEditor`

In `src/Shotlink.Core/ViewModels/ShotListViewModel.cs`:

1. Add `[NotifyPropertyChangedFor(nameof(CanSaveEditor))]` directly above the existing `_selectedShot` `[ObservableProperty]` (line ~64). This makes the source generator also raise `CanSaveEditor` whenever `SelectedShot` changes.
2. Add the computed property near `SelectedShot`:

```csharp
/// <summary>
/// Whether a shot is currently selected so the shot editor's Save button may be used.
/// Derived from <see cref="SelectedShot"/> so it updates automatically on selection change.
/// </summary>
public bool CanSaveEditor => SelectedShot is not null;
```

(Note: no tests per D10.)

---

## 2. `ShotEditorPane.axaml` — create

`src/Shotlink.Desktop/Views/ShotEditorPane.axaml` — a `UserControl` whose `DataContext` is the `ShotListViewModel` (bound the same way `ShotListPane` is, via `ElementName=RootWindow`).

```xml
<UserControl xmlns="https://github.com/avaloniaui"
             xmlns:x="http://schemas.microsoft.com/winfx/2006/xaml"
             xmlns:vm="using:Shotlink.Core.ViewModels"
             xmlns:helpers="using:Shotlink.Desktop.Helpers"
             x:Class="Shotlink.Desktop.Views.ShotEditorPane"
             x:DataType="vm:ShotListViewModel">
    <UserControl.Resources>
        <helpers:InverseBooleanConverter x:Key="InverseBoolToVis"/>
    </UserControl.Resources>

    <Grid Margin="8">
        <Grid.RowDefinitions>
            <RowDefinition Height="*"/>
            <RowDefinition Height="Auto"/>
        </Grid.RowDefinitions>

        <!-- Editor fields, shown only when a shot is selected. NOT live-bound:
             the code-behind populates these on selection change. -->
        <StackPanel Grid.Row="0" Spacing="12" IsVisible="{Binding CanSaveEditor}">
            <TextBlock Text="Name" FontWeight="SemiBold"/>
            <TextBox x:Name="NameBox" PlaceholderText="Shot name"/>
            <TextBlock Text="Notes" FontWeight="SemiBold"/>
            <TextBox x:Name="NotesBox" PlaceholderText="Optional notes" AcceptsReturn="True" Height="96"/>
            <TextBlock Text="Minimum Clips Wanted" FontWeight="SemiBold"/>
            <TextBox x:Name="MinimumClipsBox" PlaceholderText="Optional (e.g. 3)"/>
            <TextBlock x:Name="ErrorMessage"
                       Foreground="{DynamicResource SystemControlErrorTextColorPrimaryBrush}"
                       IsVisible="False"
                       TextWrapping="Wrap"/>
        </StackPanel>

        <!-- Empty state: shown when no shot is selected. -->
        <TextBlock Grid.Row="0"
                   Text="Select a shot to edit its details."
                   IsVisible="{Binding CanSaveEditor, Converter={StaticResource InverseBoolToVis}}"
                   HorizontalAlignment="Center"
                   VerticalAlignment="Center"
                   Opacity="0.6"
                   TextAlignment="Center"/>

        <!-- Save / Cancel row pinned to the bottom. -->
        <Grid Grid.Row="1" ColumnDefinitions="*,Auto">
            <Grid Grid.Column="1">
                <StackPanel Orientation="Horizontal" Spacing="8" HorizontalAlignment="Right" Margin="0,0,0,8">
                    <Button x:Name="CancelBtn" Content="Cancel" Padding="12,4"/>
                    <Button x:Name="SaveBtn" Content="Save" Padding="12,4" IsEnabled="{Binding CanSaveEditor}"/>
                </StackPanel>
            </Grid>
        </Grid>
    </Grid>
</UserControl>
```

Notes:
- The three `TextBox`es have **no** `Text` binding (D7 — populated once on selection, not live). The code-behind sets `NameBox.Text` etc.
- `SaveBtn` `IsEnabled` binds to `CanSaveEditor` (the new `ShotListViewModel` property).
- `CancelBtn` clears the fields.
- `ErrorMessage` is reused by `ShotFormHelper` validation (hidden by default).

---

## 3. `ShotEditorPane.axaml.cs` — create

`src/Shotlink.Desktop/Views/ShotEditorPane.axaml.cs`:

```csharp
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Shotlink.Core.ViewModels;
using Shotlink.Desktop.Views.Dialogs;

namespace Shotlink.Desktop.Views;

/// <summary>
/// The selection-driven shot editor shown on the right of the Shot page. The shot list is the
/// single source of truth: selecting a shot populates the fields once (no live binding), Save
/// commits a batch update via <see cref="ShotListViewModel.UpdateShotAsync"/>, and Cancel clears
/// the fields. Its DataContext is the shared <see cref="ShotListViewModel"/> (same as ShotListPane).
/// </summary>
public partial class ShotEditorPane : UserControl
{
    public ShotEditorPane()
    {
        InitializeComponent();
        // Observe the DataContext (set via ElementName binding) so we can react to selection changes.
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (DataContext is ShotListViewModel vm)
        {
            vm.PropertyChanged += OnViewModelPropertyChanged;
            PopulateFromShot(vm.SelectedShot);
        }
    }

    // Re-populate the fields whenever the selected shot changes (not on every PropertyChanged).
    private void OnViewModelPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(ShotListViewModel.SelectedShot))
            return;

        var vm = DataContext as ShotListViewModel;
        if (vm is not null)
            PopulateFromShot(vm.SelectedShot);
    }

    // Fill the fields from the selected shot (or clear them when nothing is selected).
    private void PopulateFromShot(ShotItemViewModel? shot)
    {
        NameBox.Text = shot?.Name ?? "";
        NotesBox.Text = string.IsNullOrWhiteSpace(shot?.Notes) ? "" : shot!.Notes;
        MinimumClipsBox.Text = shot?.MinimumClipsWanted?.ToString() ?? "";
        ErrorMessage.IsVisible = false;
    }

    private async void OnSaveClicked(object? sender, RoutedEventArgs e)
    {
        var vm = DataContext as ShotListViewModel;
        if (vm is null || vm.SelectedShot is null)
            return;

        var name = NameBox.Text?.Trim() ?? "";
        var notes = NotesBox.Text?.Trim();

        if (!ShotFormHelper.TryParseMinimum(MinimumClipsBox.Text, ErrorMessage, out var minimumClipsWanted))
            return;

        if (!ShotFormHelper.Validate(name, minimumClipsWanted, ErrorMessage))
            return;

        var result = await vm.UpdateShotAsync(vm.SelectedShot.ShotId, name,
            string.IsNullOrWhiteSpace(notes) ? null : notes, minimumClipsWanted);

        if (result.Success)
        {
            // Surface success on the shared status bar via the owning MainWindow.
            if (MainWindowHelper.StatusSender(out var statusSetter))
                statusSetter("Shot updated.");

            // Clear the editor after a successful save so it does not retain stale edits.
            PopulateFromShot(null);
        }
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e) => PopulateFromShot(null);
}
```

A tiny helper in Desktop to avoid a visual-tree walk in every pane (put it in `src/Shotlink.Desktop/Helpers/`, e.g. next to `DisplayConverters.cs`):

```csharp
using Avalonia.Controls;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop.Helpers;

/// <summary>
/// Finds the owning <see cref="MainWindow"/> and returns an action that sets its transient
/// status-bar message. Used by Desktop-only panes (e.g. ShotEditorPane) to report success
/// without introducing a Core dependency.
/// </summary>
public static class MainWindowHelper
{
    public static bool StatusSender(out System.Action<string?> setter)
    {
        setter = null!;
        var element = typeof(MainWindow).GetVisualParentOrNull();
        while (element is Control control)
        {
            if (control is MainWindow win)
            {
                setter = win.DataContext is MainWindowViewModel vm
                    ? msg => vm.ShowTransientStatus(msg)
                    : null!;
                return setter is not null;
            }
            element = control.GetVisualParent();
        }
        return false;
    }
}
```

> NOTE to implementer: the exact visual-tree walk helper depends on the Avalonia version available. `Avalonia` provides `Visual.GetVisualParent()` (already used in `ShotListPane.axaml.cs` and `MainWindow.axaml.cs`). Use that (`control.GetVisualParent()`) rather than any version-specific extension. If a simpler route exists (e.g. the pane already has a reference to `MainWindowViewModel`), prefer it. The purpose is only to set the transient status message; if it is not worth the code, skip the status message and rely on the returned `(Success, Message)` alone.

---

## 4. `MainWindow.axaml` — restructure the Shot `<TabItem>`

Replace the current Shot `<TabItem>` body (lines ~244–289) with the new layout. Remove:
- the `+ Add Shot` / `Edit Shot` toolbar (lines ~259–266);
- the placeholder "Shot editor" `TextBlock` (lines ~280–287).

Add:
- a **"Shots"** title (left) + **Add** / **Import** buttons (right) header row;
- the shared `ShotListPane` below it (unchanged binding);
- the `ShotEditorPane` in the right column (replacing the placeholder).

```xml
<TabItem x:Name="ShotNavItem"
         Header="Shot"
         Margin="0,0,2,0"
         IsSelected="{Binding SelectedPage, Converter={StaticResource PageToIsSelectedConverter}, ConverterParameter=Shot}">
    <Grid ColumnDefinitions="*,Auto,*">
        <!-- LEFT: shot list with header -->
        <Grid Grid.Column="0">
            <Grid.RowDefinitions>
                <RowDefinition Height="Auto"/>
                <RowDefinition Height="*"/>
            </Grid.RowDefinitions>

            <!-- Header: "Shots" title (left) + Add / Import buttons (right). -->
            <Grid Grid.Row="0" ColumnDefinitions="*,Auto">
                <TextBlock Grid.Column="0"
                           Text="Shots"
                           FontSize="16"
                           FontWeight="SemiBold"
                           Margin="8,8,0,0"/>
                <StackPanel Grid.Column="1"
                            Orientation="Horizontal"
                            HorizontalAlignment="Right"
                            Spacing="8"
                            Margin="0,8,8,0">
                    <Button x:Name="AddShotButton"
                            Content="Add"
                            Padding="12,4"
                            Click="OnAddShotClicked"
                            IsEnabled="{Binding ProjectBar.IsProjectOpen}"
                            ToolTip.Tip="Create a new shot."/>
                    <Button Content="Import"
                            Padding="12,4"
                            IsEnabled="False"
                            ToolTip.Tip="Import clips into the selected shot. Coming soon."/>
                </StackPanel>
            </Grid>

            <!-- Shared shot list (bound to the same ShotList view model). -->
            <views:ShotListPane Grid.Row="1"
                                DataContext="{Binding DataContext.ShotList, ElementName=RootWindow}"/>
        </Grid>

        <!-- Divider. -->
        <Border Grid.Column="1"
                Width="1"
                VerticalAlignment="Stretch"
                Background="{DynamicResource SystemControlBorderBrush}"/>

        <!-- RIGHT: selection-driven shot editor. -->
        <views:ShotEditorPane Grid.Column="2"
                              DataContext="{Binding DataContext.ShotList, ElementName=RootWindow}"/>
    </Grid>
</TabItem>
```

Notes:
- `Add` keeps the existing `OnAddShotClicked` code-behind handler (unchanged).
- The `views` namespace (`using:Shotlink.Desktop.Views`) is already declared in `MainWindow.axaml`.
- The **Link page** keeps its existing `+ Add Shot` / `Edit Shot` toolbar and `OnEditShotClicked` handler — unchanged.

No other files change. The `ShotListPane` (left) is reused as-is; its empty-state handles the "no shots" case.

---

## 5. Verification

- Build: `dotnet build Shotlink.slnx` (expect 0 warnings introduced).
- Test: `dotnet test tests/Shotlink.Tests/Shotlink.Tests.csproj` (expect existing suite still green; no new tests added per D10).
- Manual:
  - [ ] Shot page shows a "Shots" title above the shot list, with **Add** (opens the Add dialog) and a disabled **Import** (tooltip "Coming soon") to its right.
  - [ ] No **Edit** button on the Shot page.
  - [ ] Selecting a shot populates the right-pane editor (Name / Notes / Minimum Clips) from that shot; **Save** enables.
  - [ ] **Save** persists via `UpdateShotAsync` and shows a status message; **Cancel** clears the fields.
  - [ ] With no shot selected, the right pane shows the centered placeholder and Save is disabled.
  - [ ] Switching pages preserves shot selection (Shot page content stays in the visual tree, per the page-navigation plan).
