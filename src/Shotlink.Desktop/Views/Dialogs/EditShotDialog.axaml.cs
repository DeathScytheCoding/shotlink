using System;
using Avalonia.Controls;
using Shotlink.Core.ViewModels;

namespace Shotlink.Desktop.Views.Dialogs;

public partial class EditShotDialog : Window
{
    private readonly ShotListViewModel? _shotListVm;
    private readonly Guid _shotId;

    // Parameterless constructor so the XAML resource stays reachable via Avalonia's runtime loader (AVLN3001).
    public EditShotDialog()
    {
        InitializeComponent();
    }

    public EditShotDialog(ShotListViewModel shotList, ShotItemViewModel shot) : this()
    {
        _shotListVm = shotList;
        _shotId = shot.ShotId;

        // Pre-fill from the current shot.
        NameBox.Text = shot.Name;
        NotesBox.Text = string.IsNullOrWhiteSpace(shot.Notes) ? "" : shot.Notes;
        MinimumClipsBox.Text = shot.MinimumClipsWanted?.ToString() ?? "";

        SaveBtn.Click += OnSaveClicked;
        CancelBtn.Click += OnCancelClicked;
    }

    private async void OnSaveClicked(object? sender, EventArgs e)
    {
        if (_shotListVm is null) return;

        var name = NameBox.Text?.Trim() ?? "";
        if (string.IsNullOrEmpty(name))
        {
            ErrorMessage.Text = "Shot name is required";
            ErrorMessage.IsVisible = true;
            return;
        }

        ErrorMessage.IsVisible = false;

        // Parse the optional minimum clips field. Empty/whitespace means no minimum.
        var minText = MinimumClipsBox.Text?.Trim() ?? "";
        int? minimumClipsWanted;
        if (string.IsNullOrWhiteSpace(minText))
        {
            minimumClipsWanted = null;
        }
        else if (!int.TryParse(minText, out var parsed) || parsed < 0)
        {
            ErrorMessage.Text = "Minimum clips wanted must be a non-negative whole number.";
            ErrorMessage.IsVisible = true;
            return;
        }
        else
        {
            minimumClipsWanted = parsed;
        }

        var notes = NotesBox.Text?.Trim();

        var result = await _shotListVm.UpdateShotAsync(_shotId, name, string.IsNullOrWhiteSpace(notes) ? null : notes, minimumClipsWanted);
        if (result.Success)
        {
            Close(true);
        }
        else
        {
            ErrorMessage.Text = result.Message;
            ErrorMessage.IsVisible = true;
        }
    }

    private void OnCancelClicked(object? sender, EventArgs e)
    {
        Close(null);
    }
}
