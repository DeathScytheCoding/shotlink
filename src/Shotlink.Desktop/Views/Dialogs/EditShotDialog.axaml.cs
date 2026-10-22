using System;
using System.Threading.Tasks;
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
        var notes = NotesBox.Text?.Trim();

        if (!ShotFormHelper.TryParseMinimum(MinimumClipsBox.Text, ErrorMessage, out var minimumClipsWanted))
            return;

        if (!ShotFormHelper.Validate(name, minimumClipsWanted, ErrorMessage))
            return;

        var result = await _shotListVm.UpdateShotAsync(_shotId, name, string.IsNullOrWhiteSpace(notes) ? null : notes, minimumClipsWanted);
        ShotFormHelper.HandleResult(result, ErrorMessage, this);
    }

    private void OnCancelClicked(object? sender, EventArgs e)
    {
        Close(null);
    }
}
