using System;
using System.ComponentModel;
using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.VisualTree;
using Shotlink.Core.ViewModels;
using Shotlink.Desktop.Helpers;
using Shotlink.Desktop.Views.Dialogs;

namespace Shotlink.Desktop.Views;

/// <summary>
/// The selection-driven shot editor shown on the right of the Shot page. The shot list is the
/// single source of truth: selecting a shot populates the fields once (no live binding), Save
/// commits a batch update via <see cref="ShotListViewModel.UpdateShotAsync"/>, and Cancel clears
/// the fields. Its DataContext is the shared <see cref="ShotListViewModel"/> (same as
/// <see cref="ShotListPane"/>).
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
            if (MainWindowHelper.StatusSender(this, out var statusSetter))
                statusSetter("Shot updated.");

            // Clear the editor after a successful save so it does not retain stale edits.
            PopulateFromShot(null);
        }
    }

    private void OnCancelClicked(object? sender, RoutedEventArgs e) => PopulateFromShot(null);
}
